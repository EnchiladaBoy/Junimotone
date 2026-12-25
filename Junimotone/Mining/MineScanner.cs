using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Junimotone.Core;
using StardewValley;
using StardewValley.Extensions;
using StardewValley.Locations;
using StardewValley.Monsters;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;
using StardewValley.Tools;
using xTile.Layers;
using xTile.Tiles;

namespace Junimotone.Mining;

/// <summary>What a thing standing on a mine tile is, for the descent.</summary>
internal enum ThingKind
{
    /// <summary>A rock or ore node: the pickaxe breaks it, and it counts toward the ladder.</summary>
    Rock,

    /// <summary>A barrel or crate: a few hits break it open.</summary>
    Barrel,

    /// <summary>Mine weeds: one hit clears them.</summary>
    Weed,

    /// <summary>Something lying there to pick up (quartz, a mushroom).</summary>
    Forage,

    /// <summary>
    /// A rock crab sitting still in its shell. It stands there like a rock, a weapon does nothing to it, and
    /// a pickaxe cracks the shell (and wakes it up).
    /// </summary>
    Crab,

    /// <summary>
    /// A boulder four tiles big, on each of them. It holds nothing but stone and is walked round, but now and
    /// then one shuts off a chest or a coal cart: any pickaxe breaks it.
    /// </summary>
    Boulder,
}

/// <summary>Something on a mine tile that can be cleared or collected.</summary>
internal sealed class Thing
{
    public Point Tile;
    public ThingKind Kind;
    public StardewValley.Object Object = null!;

    /// <summary>For a crab in its shell: the crab (and then <see cref="Object"/> is null).</summary>
    public RockCrab? Crab;

    /// <summary>What it is, for the trace.</summary>
    public string Name => Crab?.Name ?? Object?.ItemId ?? "";

    /// <summary>How many swings it takes.</summary>
    public int Hits = 1;

    /// <summary>One of the kinds the player asked to have collected, and there's room in the backpack for what it gives.</summary>
    public bool Wanted;

    /// <summary>For rocks: the day's ladder roll for this tile (see <see cref="LadderOdds"/>).</summary>
    public double Roll = 1.0;
}

/// <summary>Something on a floor to open: a reward chest, or a coal cart.</summary>
/// <param name="Tile">Where it stands. It stays there when it's empty, so it's used from beside it, like a ladder.</param>
/// <param name="Chest">A chest (and not a coal cart).</param>
/// <param name="Fits">Whether the backpack has room for what's in it.</param>
internal readonly record struct Loot(Point Tile, bool Chest, bool Fits);

/// <summary>
/// Reads a mine floor into a <see cref="MineGrid"/> and lists of what's on it: rocks and other things to
/// clear, ladders and holes, and items lying on the ground. Walls and water are asked of the game's own
/// collision test once per tile and remembered for the floor.
/// </summary>
internal sealed class MineScanner
{
    public readonly MineGrid Grid = new();
    public readonly List<Thing> Things = new();
    public readonly Dictionary<Point, Thing> ThingAt = new();
    public readonly List<Point> Ladders = new();
    public readonly List<Point> Holes = new();
    public readonly List<Vector2> Drops = new();

    /// <summary>Reward chests with something in them, and coal carts that haven't been emptied.</summary>
    public readonly List<Loot> Loot = new();

    /// <summary>The ladder back up, if the floor has one.</summary>
    public Point? LadderUp;

    /// <summary>How many rocks are standing (the scanner's own count, not the game's).</summary>
    public int RockCount;

    private MineShaft? floor;
    private sbyte[] ground = Array.Empty<sbyte>();   // 0 = not asked yet, 1 = open, -1 = closed
    private readonly Dictionary<Point, double> rolls = new();
    private int width;
    private int height;

    /// <summary>Tiles to treat as closed for a while (the farmer got stuck trying to walk there), with the tick it ends.</summary>
    private readonly Dictionary<Point, int> avoid = new();

    /// <summary>Forget what's known about the floor (the player changed floors).</summary>
    public void Reset()
    {
        floor = null;
        rolls.Clear();
        avoid.Clear();
        Things.Clear();
        ThingAt.Clear();
        Ladders.Clear();
        Holes.Clear();
        Drops.Clear();
        Loot.Clear();
        LadderUp = null;
    }

    /// <summary>Treat a tile as closed until a later tick.</summary>
    public void Avoid(Point tile, int untilTick) => avoid[tile] = untilTick;

    /// <summary>Read the floor as it is now.</summary>
    /// <param name="swingCost">What one pickaxe swing costs, in tiles of walking.</param>
    /// <param name="order">What the descent was sent for, if anything: then that's what is wanted, and nothing else is.</param>
    public void Scan(MineShaft mine, Farmer player, MiningSettings settings, MineOrder? order, Pickaxe? pickaxe, float swingCost, int tick)
    {
        Layer back = mine.map.RequireLayer("Back");
        if (!ReferenceEquals(mine, floor) || back.LayerWidth != width || back.LayerHeight != height)
        {
            Reset();
            floor = mine;
            width = back.LayerWidth;
            height = back.LayerHeight;
            if (ground.Length < width * height)
                ground = new sbyte[width * height];
            Array.Clear(ground, 0, width * height);
        }

        Grid.Reset(width, height);
        Things.Clear();
        ThingAt.Clear();
        Ladders.Clear();
        Holes.Clear();
        Drops.Clear();
        Loot.Clear();
        boulders.Clear();
        LadderUp = null;
        RockCount = 0;

        // The reward chests (each player's game has its own).
        foreach (KeyValuePair<Vector2, StardewValley.Object> pair in mine.overlayObjects)
        {
            if (pair.Value is Chest { playerChest.Value: false } chest && chest.Items.Count > 0)
                Loot.Add(new Loot(new Point((int)pair.Key.X, (int)pair.Key.Y), Chest: true, Fits(chest, player)));
        }

        // What stands on the tiles.
        full = player.isInventoryFull();
        fits.Clear();
        int power = pickaxe is null ? 0 : Math.Max(1, pickaxe.UpgradeLevel + 1) + pickaxe.additionalPower.Value;
        bool armed = MineActions.FindWeapon(player) >= 0;
        foreach (KeyValuePair<Vector2, StardewValley.Object> pair in mine.objects.Pairs)
        {
            StardewValley.Object obj = pair.Value;
            var tile = new Point((int)pair.Key.X, (int)pair.Key.Y);
            if (!Grid.Inside(tile.X, tile.Y) || obj.isPassable())
                continue;

            Thing? thing = Classify(obj, tile, player, settings, order, power, armed);
            if (thing is null || (thing.Kind != ThingKind.Forage && power <= 0 && !(armed && thing.Kind is ThingKind.Barrel or ThingKind.Weed)))
            {
                Grid[tile.X, tile.Y] = MineGrid.Closed;
                continue;
            }
            if (thing.Kind == ThingKind.Rock)
            {
                thing.Roll = RollFor(mine, tile);
                RockCount++;
            }
            Things.Add(thing);
            ThingAt[tile] = thing;
            Grid[tile.X, tile.Y] = thing.Kind == ThingKind.Forage ? 0.5f : thing.Hits * swingCost;
        }

        // Rock crabs sitting in their shells: as good as rocks until a pickaxe wakes them.
        foreach (NPC npc in mine.characters)
        {
            if (npc is not RockCrab crab || !IsTucked(crab))
                continue;
            Point tile = crab.TilePoint;
            if (!Grid.Inside(tile.X, tile.Y) || Grid[tile.X, tile.Y] != 0f)
                continue;
            if (!CanCrack(crab) || power <= 0)
            {
                Grid[tile.X, tile.Y] = MineGrid.Closed;
                continue;
            }
            var thing = new Thing { Tile = tile, Kind = ThingKind.Crab, Crab = crab, Hits = crab.shellHealth.Value };
            Things.Add(thing);
            ThingAt[tile] = thing;
            // (Dearer than its shell: it comes out fighting.)
            Grid[tile.X, tile.Y] = (thing.Hits + CrabFightSwings) * swingCost;
        }

        // Boulders too big for one tile: walls, unless the pilot asks for them (see OpenBoulders). The big stumps
        // of the deepest floors take an axe: always walls.
        foreach (ResourceClump clump in mine.resourceClumps)
        {
            bool breaks = clump.parentSheetIndex.Value is 752 or 754 or 756 or 758 && pickaxe is not null;
            int hits = breaks ? Math.Max(1, (int)Math.Ceiling(clump.health.Value / Math.Max(1f, (pickaxe!.UpgradeLevel + 1) * 0.75f))) : 0;
            for (int x = 0; x < clump.width.Value; x++)
            {
                for (int y = 0; y < clump.height.Value; y++)
                {
                    var tile = new Point((int)clump.Tile.X + x, (int)clump.Tile.Y + y);
                    if (!Grid.Inside(tile.X, tile.Y))
                        continue;
                    Grid[tile.X, tile.Y] = MineGrid.Closed;
                    if (breaks)
                        boulders.Add((new Thing { Tile = tile, Kind = ThingKind.Boulder, Hits = hits }, hits * swingCost));
                }
            }
        }
        foreach (KeyValuePair<Vector2, TerrainFeature> pair in mine.terrainFeatures.Pairs)
        {
            if (!pair.Value.isPassable(player))
                Grid[(int)pair.Key.X, (int)pair.Key.Y] = MineGrid.Closed;
        }

        // Walls, water and the like, and the ladders (which are wall tiles as far as walking goes).
        Layer buildings = mine.map.RequireLayer("Buildings");
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                Tile? built = buildings.Tiles[x, y];
                if (built is not null && built.TileSheet.Id == "mine")
                {
                    switch (built.TileIndex)
                    {
                        case 173:
                            Ladders.Add(new Point(x, y));
                            break;
                        case 174:
                            Holes.Add(new Point(x, y));
                            break;
                        case 115:
                            LadderUp = new Point(x, y);
                            break;
                        case CoalCart:
                            // (It spills the coal on the ground.)
                            Loot.Add(new Loot(new Point(x, y), Chest: false, player.HasRoomFor("(O)382", 1)));
                            break;
                    }
                }
                if (built is not null)
                {
                    // Whatever the game's collision test said before something was built here no longer holds.
                    if (!IsWalkableBuilding(mine, x, y))
                        Grid[x, y] = MineGrid.Closed;
                    continue;
                }
                if (Grid[x, y] != 0f)
                    continue;   // something stands here; what's under it is asked once it's gone

                int index = y * width + x;
                if (ground[index] == 0)
                    ground[index] = IsOpenGround(mine, player, x, y) ? (sbyte)1 : (sbyte)-1;
                if (ground[index] < 0)
                    Grid[x, y] = MineGrid.Closed;
            }
        }

        // Crabs are only gone for when the floor (or the player) wants every monster dead.
        bool hunting = settings.HuntMonsters || (mine.mustKillAllMonstersToAdvance() && Ladders.Count == 0);
        foreach (Thing thing in Things)
        {
            if (thing.Kind == ThingKind.Crab)
                thing.Wanted = hunting && (order?.Prey is not { } prey || mine.mustKillAllMonstersToAdvance() || prey(thing.Name));
        }

        if (avoid.Count > 0)
        {
            expired.Clear();
            foreach (KeyValuePair<Point, int> pair in avoid)
            {
                if (tick >= pair.Value)
                    expired.Add(pair.Key);
                else
                    Grid[pair.Key.X, pair.Key.Y] = MineGrid.Closed;
            }
            foreach (Point tile in expired)
                avoid.Remove(tile);
        }

        // Things lying on the ground that the backpack can take.
        foreach (Debris debris in mine.debris)
        {
            if (debris.Chunks.Count == 0)
                continue;
            bool takes;
            if (debris.item is not null)
                takes = player.HasRoomFor(debris.item);
            else if (debris.debrisType.Value is Debris.DebrisType.OBJECT or Debris.DebrisType.RESOURCE or Debris.DebrisType.ARCHAEOLOGY && !string.IsNullOrEmpty(debris.itemId.Value))
                takes = player.HasRoomFor(debris.itemId.Value, 1);
            else
                continue;
            if (!takes)
                continue;
            Vector2 at = debris.Chunks[0].position.Value;
            Drops.Add(new Vector2(at.X + 32f, at.Y + 32f));
        }
    }

    private readonly List<Point> expired = new();

    /// <summary>The large boulders' tiles, and the work to break each.</summary>
    private readonly List<(Thing Thing, float Work)> boulders = new();

    /// <summary>
    /// Make the large boulders something to break through, until the next scan. Only for when there's no other
    /// way to something: open all the time, the rocks behind them would count as within reach, and a boulder's
    /// tiles as rocks broken on the way, when the descent works out which rock to go for.
    /// </summary>
    /// <returns>Whether there are any.</returns>
    public bool OpenBoulders()
    {
        bool any = false;
        foreach ((Thing thing, float work) in boulders)
        {
            if (avoid.ContainsKey(thing.Tile))
                continue;
            ThingAt[thing.Tile] = thing;
            Grid[thing.Tile.X, thing.Tile.Y] = work;
            any = true;
        }
        return any;
    }

    /// <summary>The map tile of a cart with coal in it. (Emptied, the game shows the next one.)</summary>
    private const int CoalCart = 194;

    /// <summary>Whether a floor has a reward chest that hasn't been opened.</summary>
    public static bool HasChest(MineShaft mine)
    {
        foreach (StardewValley.Object thing in mine.overlayObjects.Values)
        {
            if (thing is Chest { playerChest.Value: false, Items.Count: > 0 })
                return true;
        }
        return false;
    }

    /// <summary>Whether all of a chest fits in the backpack. (A stardrop is eaten on the spot, and the Skull Key isn't kept in the backpack.)</summary>
    private static bool Fits(Chest chest, Farmer player)
    {
        foreach (Item? item in chest.Items)
        {
            if (item is not null and not SpecialItem && item.QualifiedItemId != "(O)434" && !player.HasRoomFor(item))
                return false;
        }
        return true;
    }

    /// <summary>What the fight that follows a cracked shell costs, in pickaxe swings (for choosing a way round).</summary>
    private const int CrabFightSwings = 4;

    /// <summary>A rock crab sitting still with its shell shut: no weapon can hurt it.</summary>
    public static bool IsTucked(RockCrab crab) =>
        crab.Health > 0 && !crab.IsInvisible && Junimotone.Combat.CombatAssist.InShell(crab) && !crab.isMoving();

    /// <summary>Whether a pickaxe does anything to its shell (it doesn't to the stick bugs of the hard mines).</summary>
    public static bool CanCrack(RockCrab crab) => !crab.isStickBug.Value && !crab.shellGone.Value && crab.shellHealth.Value > 0;

    /// <summary>What an object is to the descent, or null if it's just in the way.</summary>
    private Thing? Classify(StardewValley.Object obj, Point tile, Farmer player, MiningSettings settings, MineOrder? order, int power, bool armed)
    {
        if (obj.IsBreakableStone())
        {
            int health = Math.Max(1, obj.MinutesUntilReady);
            return new Thing
            {
                Tile = tile,
                Kind = ThingKind.Rock,
                Object = obj,
                Hits = power > 0 ? (health + power - 1) / power : 1,
                Wanted = order is not null ? order.WantsRock(obj.ItemId) && player.HasRoomFor(order.Sample) : IsWantedRock(obj.ItemId, settings) && FitsFrom(obj.ItemId, player),
            };
        }
        if (obj is BreakableContainer)
        {
            // The game keeps a barrel's health to itself: three hits at most. A weapon lands several in one swing.
            // (With no empty slot it's left: there's no telling what's in it.)
            return new Thing { Tile = tile, Kind = ThingKind.Barrel, Object = obj, Hits = armed ? 1 : 3, Wanted = order is null && settings.MineBarrels && !full };
        }
        if (obj.IsWeeds())
            return new Thing { Tile = tile, Kind = ThingKind.Weed, Object = obj, Hits = 1 };
        if (obj.IsSpawnedObject && !obj.questItem.Value)
        {
            // Only worth walking to if the backpack can take it; otherwise it's a wall.
            if (!player.HasRoomFor(obj))
                return null;
            return new Thing { Tile = tile, Kind = ThingKind.Forage, Object = obj, Hits = 1, Wanted = order is null ? settings.PickUpItems : obj.QualifiedItemId == order.Item };
        }
        return null;
    }

    /// <summary>Whether a rock is one of the kinds the player asked for: ore, gems or geodes.</summary>
    public static bool IsWantedRock(string itemId, MiningSettings settings) => IsWanted(MineRocks.Holds(itemId), settings);

    public static bool IsWanted(RockHolds what, MiningSettings settings) => what switch
    {
        RockHolds.Ore => settings.MineOre,
        RockHolds.Gem => settings.MineGems,
        RockHolds.Geode => settings.MineGeodes,
        _ => false,
    };

    /// <summary>No empty slot in the backpack, as of this scan.</summary>
    private bool full;

    /// <summary>What of the rocks' contents still goes on a stack, for this scan.</summary>
    private readonly Dictionary<string, bool> fits = new();

    /// <summary>Whether the backpack has room for what comes out of a rock.</summary>
    private bool FitsFrom(string rock, Farmer player)
    {
        if (!full)
            return true;
        foreach (string item in MineRocks.Gives(rock))
        {
            if (!fits.TryGetValue(item, out bool room))
                fits[item] = room = player.HasRoomFor(item);
            if (room)
                return true;
        }
        return false;
    }

    /// <summary>The roll the game will make for a rock on this tile today (<c>MineShaft.checkStoneForItems</c>).</summary>
    private double RollFor(MineShaft mine, Point tile)
    {
        if (rolls.TryGetValue(tile, out double roll))
            return roll;
        Random random = Utility.CreateDaySaveRandom(tile.X * 1000, tile.Y, mine.mineLevel);
        random.NextDouble();
        roll = random.NextDouble();
        rolls[tile] = roll;
        return roll;
    }

    /// <summary>
    /// What the game lays across the backwoods, between the farm and the mountain, for anyone who hasn't seen
    /// something that very rarely shows itself there. It does nothing to who steps on it: it's no reason to stay off
    /// the road.
    /// </summary>
    private const string Harmless = "asdlfkjg";

    /// <summary>Whether the farmer can stand on a bare tile, by the game's own collision test (other characters aside).</summary>
    /// <param name="touch">Things a tile may do to whoever steps on it (the map's TouchAction) and still count as open, or null for none.</param>
    internal static bool IsOpenGround(GameLocation location, Farmer player, int x, int y, HashSet<string>? touch = null)
    {
        var tile = new Rectangle(x * 64 + 1, y * 64 + 1, 62, 62);
        return !location.isCollidingPosition(tile, Game1.viewport, isFarmer: true, 0, glider: false, player, pathfinding: true, projectile: false, ignoreCharacterRequirement: false, skipCollisionEffects: true)
            && location.isCollidingWithWarpOrDoor(tile, player) is null
            && (location.doesTileHaveProperty(x, y, "TouchAction", "Back") is not string does || does == Harmless || touch?.Contains(does.Split(' ')[0]) == true);
    }

    /// <summary>A tile on the Buildings layer blocks the way unless the map marks it as passable.</summary>
    internal static bool IsWalkableBuilding(GameLocation location, int x, int y) =>
        location.doesTileHaveProperty(x, y, "Passable", "Buildings") is not null;
}
