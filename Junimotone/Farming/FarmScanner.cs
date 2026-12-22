using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Junimotone.Core;
using Junimotone.Mining;
using Junimotone.Walking;
using StardewValley;
using StardewValley.Extensions;
using StardewValley.GameData.Crops;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;
using StardewValley.Tools;
using xTile.Layers;

namespace Junimotone.Farming;

/// <summary>The tools farm work is done with.</summary>
internal enum FarmTool
{
    None,
    Scythe,
    Pickaxe,
    Axe,
    Hoe,
    Can,
}

/// <summary>A tile of tilled soil (or a garden pot), and what's growing in it.</summary>
internal sealed class Plot
{
    public Point Tile;
    public HoeDirt Dirt = null!;

    /// <summary>The soil is in a garden pot.</summary>
    public bool InPot;

    public bool HasCrop, Ripe, Dead, NeedsWater, ByScythe, Raised, Flower, Regrows;

    /// <summary>What picking it gives (an item ID), for checking there's room in the backpack.</summary>
    public string Yields = "";
}

/// <summary>Something natural standing in the way of a field: a weed, a rock, a tree, a stump.</summary>
internal sealed class Obstacle
{
    /// <summary>The tile to aim the tool at.</summary>
    public Point Tile;

    /// <summary>What it is, for messages ("tree", "large stump").</summary>
    public string Name = "";

    /// <summary>The tool that removes it.</summary>
    public FarmTool Tool;

    /// <summary>The least upgrade of that tool that does anything to it (0 = any; 1 = copper...).</summary>
    public int NeedLevel;

    /// <summary>How much of it is left, where the game keeps count (trees, stumps, boulders): a swing that lowers this got somewhere.</summary>
    public Func<float>? Health;

    /// <summary>A tree on its way down: nothing to do but wait.</summary>
    public bool Falling;

    /// <summary>The thing itself, to tell whether the same one is still there.</summary>
    public object Thing = null!;

    /// <summary>Whether any tool at all cuts it (weeds): <see cref="Tool"/> is then only the one to reach for first.</summary>
    public bool AnyTool;

    /// <summary>How many tiles it covers, across and down from <see cref="Tile"/> (a stump or a boulder covers four).</summary>
    public int Width = 1, Height = 1;

    /// <summary>Whether any of it stands inside a field.</summary>
    public bool Overlaps(TileRect field) =>
        Tile.X < field.Right && Tile.X + Width > field.X && Tile.Y < field.Bottom && Tile.Y + Height > field.Y;
}

/// <summary>What a <see cref="Find"/> is. (Flags: a scan is told which are wanted.)</summary>
[Flags]
internal enum FindKind
{
    None = 0,

    /// <summary>Lying on the ground to be picked up: forage, a truffle, an egg.</summary>
    Lying = 1,

    /// <summary>A spot with something buried: an artifact spot, a seed spot.</summary>
    Buried = 2,

    /// <summary>A machine (a tapper, a bee house, a crab pot) with something finished in it.</summary>
    Machine = 4,

    /// <summary>A fruit tree with fruit on it.</summary>
    Fruit = 8,

    /// <summary>A tea bush with leaves to pick.</summary>
    Tea = 16,

    /// <summary>An empty place in the trough.</summary>
    Trough = 32,

    /// <summary>The hopper that hay comes out of.</summary>
    Hopper = 64,
}

/// <summary>Something to collect, or a trough to fill.</summary>
internal sealed class Find
{
    public Point Tile;
    public FindKind Kind;
    public string Name = "";

    /// <summary>What it gives, for checking there's room in the backpack (null = it falls on the ground).</summary>
    public Item? Yields;

    /// <summary>The thing itself, to tell whether the same one is still there.</summary>
    public object Thing = null!;
}

/// <summary>
/// Reads a farm (or the greenhouse, or any place with soil) into a walkable grid and lists of what farm
/// work is about: the tilled soil and what grows in it, what stands in the way inside the marked fields,
/// the bare ground there that could be dug, and where sprinklers reach. Walls and water are asked of the
/// game's own collision test once per tile and remembered.
/// </summary>
internal sealed class FarmScanner
{
    /// <summary>What marks soil as the hole a buried thing came out of.</summary>
    private const string HoleKey = "EnchiladaBoy.Junimotone/Hole";

    /// <summary>What can be walked on (read by <see cref="GroundScanner"/>, which the walk to a person uses too).</summary>
    private readonly GroundScanner ground = new();

    public MineGrid Grid => ground.Grid;
    public readonly Dictionary<Point, Plot> Plots = new();
    public readonly Dictionary<Point, Obstacle> Obstacles = new();

    /// <summary>Tiles inside the marked fields that are bare ground the hoe can dig.</summary>
    public readonly HashSet<Point> Bare = new();

    /// <summary>Tiles a sprinkler reaches.</summary>
    public readonly HashSet<Point> Sprinkled = new();

    /// <summary>Tiles inside the marked fields with nothing on them that can be walked on, diggable or not.</summary>
    public readonly HashSet<Point> Free = new();

    /// <summary>The scarecrows here, and how far each one guards.</summary>
    public readonly List<(Point Tile, int Radius)> Scarecrows = new();

    /// <summary>What there is to collect.</summary>
    public readonly Dictionary<Point, Find> Finds = new();

    /// <summary>What stands inside the marked fields that is never touched (things the player placed, fruit trees), by name.</summary>
    public readonly Dictionary<Point, string> Kept = new();

    /// <summary>Where things the backpack has room for are lying on the ground (in pixels): the point the game measures a farmer's reach from.</summary>
    public readonly List<Vector2> Drops = new();

    /// <summary>Shut gates on the way (see <see cref="GateKeeper"/>).</summary>
    public HashSet<Point> Gates => ground.Gates;

    private GameLocation? place;
    private List<Point>? water;

    /// <summary>Tiles that do something to a farmer who steps on them: lead out of the place, or (a bed) ask about going to sleep.</summary>
    private readonly List<Point> steps = new();

    /// <summary>Forget what's known about the place.</summary>
    public void Reset()
    {
        place = null;
        water = null;
        ground.Reset();
        Plots.Clear();
        Obstacles.Clear();
        Bare.Clear();
        Sprinkled.Clear();
        Kept.Clear();
        Free.Clear();
        Scarecrows.Clear();
        Finds.Clear();
    }

    /// <summary>Treat a tile as closed until a later tick (the farmer got stuck trying to walk there).</summary>
    public void Avoid(Point tile, int untilTick) => ground.Avoid(tile, untilTick);

    /// <summary>
    /// Let the way go through things that are going to be cleared anyway: each single-tile thing gets the
    /// cost <paramref name="cost"/> gives it (the work of clearing it, in tiles of walking) instead of being
    /// a wall, and is cleared when the walk reaches it. Infinity keeps it a wall. Stumps, logs, boulders and
    /// bushes, which cover several tiles, stay walls: they're walked round.
    /// </summary>
    public void OpenForClearing(Func<Obstacle, float> cost)
    {
        foreach (Obstacle obstacle in Obstacles.Values)
        {
            Point tile = obstacle.Tile;
            if (obstacle.Width != 1 || obstacle.Height != 1 || !Grid.IsClosed(tile.X, tile.Y) || ground.IsAvoided(tile))
                continue;
            float work = cost(obstacle);
            if (work > 0f && float.IsFinite(work))
                Grid[tile.X, tile.Y] = work;
        }
    }

    /// <summary>Read the place as it is now.</summary>
    /// <param name="fields">The fields marked here: obstacles, bare ground and kept things are only listed inside them.</param>
    /// <param name="wanted">Which kinds of <see cref="Find"/> to list.</param>
    public void Scan(GameLocation location, Farmer player, IReadOnlyList<TileRect> fields, int tick, FindKind wanted = FindKind.None)
    {
        if (!ReferenceEquals(location, place))
        {
            Reset();
            place = location;
            FindSteps(location);
        }

        // What can be walked on. (The tiles to keep off for now are added at the very end: bare ground is
        // bare whether or not the farmer got stuck beside it.)
        ground.Read(location, player);
        foreach (Point step in steps)
        {
            if (Grid.Inside(step.X, step.Y))
                Grid[step.X, step.Y] = MineGrid.Closed;
        }
        int width = Grid.Width, height = Grid.Height;
        HashSet<Point> taken = ground.Taken;
        Plots.Clear();
        Obstacles.Clear();
        Bare.Clear();
        Sprinkled.Clear();
        Kept.Clear();
        Free.Clear();
        Scarecrows.Clear();
        Finds.Clear();

        bool InField(Point tile)
        {
            foreach (TileRect field in fields)
            {
                if (field.Contains(tile.X, tile.Y))
                    return true;
            }
            return false;
        }

        // What stands on the tiles.
        foreach (KeyValuePair<Vector2, StardewValley.Object> pair in location.objects.Pairs)
        {
            StardewValley.Object obj = pair.Value;
            var tile = new Point((int)pair.Key.X, (int)pair.Key.Y);
            if (!Grid.Inside(tile.X, tile.Y))
                continue;

            if (obj is IndoorPot pot)
            {
                if (pot.hoeDirt.Value is HoeDirt potDirt)
                    Plots[tile] = Read(potDirt, tile, inPot: true);
                if ((wanted & FindKind.Tea) != 0 && pot.bush.Value is { } potBush && IsRipeTea(potBush))
                    Finds[tile] = new Find { Tile = tile, Kind = FindKind.Tea, Name = "tea bush", Thing = potBush };
            }
            else if (obj.IsWeeds())
                Obstacles[tile] = new Obstacle { Tile = tile, Name = "weeds", Tool = FarmTool.Scythe, AnyTool = true, Thing = obj };
            else if (obj.IsTwig())
                Obstacles[tile] = new Obstacle { Tile = tile, Name = "twig", Tool = FarmTool.Axe, Thing = obj };
            else if (obj.IsBreakableStone())
                Obstacles[tile] = new Obstacle { Tile = tile, Name = "stone", Tool = FarmTool.Pickaxe, Thing = obj };
            else
            {
                if (obj.IsSprinkler())
                {
                    foreach (Vector2 reached in obj.GetSprinklerTiles())
                        Sprinkled.Add(new Point((int)reached.X, (int)reached.Y));
                }
                if (obj.IsScarecrow())
                    Scarecrows.Add((tile, obj.GetRadiusForScarecrow()));
                Find? find = ToCollect(obj, tile, wanted);
                if (find is not null)
                    Finds[tile] = find;
                if (InField(tile) && (find is null || find.Kind == FindKind.Machine))
                    Kept[tile] = obj.DisplayName;
            }
        }

        foreach (KeyValuePair<Vector2, TerrainFeature> pair in location.terrainFeatures.Pairs)
        {
            TerrainFeature feature = pair.Value;
            var tile = new Point((int)pair.Key.X, (int)pair.Key.Y);
            if (!Grid.Inside(tile.X, tile.Y))
                continue;

            switch (feature)
            {
                case HoeDirt dirt:
                    // (Soil with a sprinkler or a stone standing on it takes no seed.)
                    if (dirt.crop is null && location.objects.ContainsKey(pair.Key))
                        break;
                    // The hole a buried thing came out of isn't soil to plant, unless it's in a field or the player has planted there since.
                    if (dirt.modData.ContainsKey(HoleKey))
                    {
                        if (dirt.crop is not null)
                            dirt.modData.Remove(HoleKey);
                        else if (!InField(tile))
                            break;
                    }
                    Plots[tile] = Read(dirt, tile, inPot: false);
                    break;

                case Grass:
                    Obstacles[tile] = new Obstacle { Tile = tile, Name = "grass", Tool = FarmTool.Scythe, Thing = feature };
                    break;

                case Tree tree:
                    // (A tree with a tapper on it is the player's.)
                    if (tree.tapped.Value)
                    {
                        if (InField(tile))
                            Kept[tile] = "tapped tree";
                        break;
                    }
                    Obstacles[tile] = new Obstacle
                    {
                        Tile = tile,
                        Name = tree.stump.Value ? "tree stump" : tree.growthStage.Value < Tree.treeStage ? "sapling" : "tree",
                        Tool = FarmTool.Axe,
                        Health = () => tree.health.Value,
                        Falling = tree.falling.Value,
                        Thing = tree,
                    };
                    break;

                case FruitTree fruitTree:
                    if ((wanted & FindKind.Fruit) != 0 && fruitTree.fruit.Count > 0 && !fruitTree.stump.Value)
                        Finds[tile] = new Find { Tile = tile, Kind = FindKind.Fruit, Name = "fruit tree", Thing = fruitTree };
                    if (InField(tile))
                        Kept[tile] = "fruit tree";
                    break;

                default:
                    if ((wanted & FindKind.Tea) != 0 && feature is Bush tea && IsRipeTea(tea))
                        Finds[tile] = new Find { Tile = tile, Kind = FindKind.Tea, Name = "tea bush", Thing = tea };
                    // Paths and the like: the player's.
                    if (InField(tile))
                        Kept[tile] = feature is Flooring ? "path" : feature is Bush ? "tea bush" : feature.GetType().Name;
                    break;
            }
        }

        // Stumps, logs and boulders: several tiles each, aimed at by their top-left one.
        foreach (ResourceClump clump in location.resourceClumps)
        {
            var corner = new Point((int)clump.Tile.X, (int)clump.Tile.Y);
            if (clump is GiantCrop)
            {
                if (InField(corner))
                    Kept[corner] = "giant crop";
                continue;
            }
            (string name, FarmTool tool, int level) = Clump(clump.parentSheetIndex.Value);
            Obstacles[corner] = new Obstacle
            {
                Tile = corner,
                Name = name,
                Tool = tool,
                NeedLevel = level,
                Health = () => clump.health.Value,
                Thing = clump,
                Width = clump.width.Value,
                Height = clump.height.Value,
            };
        }

        // Bushes: the few the game lets an axe take out, and the rest that nothing does.
        foreach (LargeTerrainFeature large in location.largeTerrainFeatures)
        {
            Rectangle box = large.getBoundingBox();
            var corner = new Point(box.X / 64, box.Y / 64);
            if (large is Bush bush && bush.size.Value != Bush.greenTeaBush && bush.isDestroyable())
            {
                Obstacles[corner] = new Obstacle
                {
                    Tile = corner,
                    Name = "bush",
                    Tool = FarmTool.Axe,
                    Health = () => bush.health,
                    Thing = bush,
                    Width = Math.Max(1, box.Width / 64),
                    Height = Math.Max(1, box.Height / 64),
                };
            }
            else if (InField(corner))
                Kept[corner] = large is Bush { size.Value: Bush.greenTeaBush } ? "tea bush" : "bush";
        }

        // Bare ground in the fields that the hoe can dig: the map says the tile is diggable, and nothing is on it.
        foreach (TileRect field in fields)
        {
            for (int y = Math.Max(0, field.Y); y < Math.Min(height, field.Bottom); y++)
            {
                for (int x = Math.Max(0, field.X); x < Math.Min(width, field.Right); x++)
                {
                    var tile = new Point(x, y);
                    if (taken.Contains(tile) || Grid.IsClosed(x, y))
                        continue;
                    Free.Add(tile);
                    if (Diggable(location, x, y))
                        Bare.Add(tile);
                }
            }
        }

        // The trough: as many places with no hay as there are animals that live here still to be fed.
        if ((wanted & FindKind.Trough) != 0 && location is AnimalHouse house)
        {
            int hungry = house.animalsThatLiveHere.Count - house.numberOfObjectsWithName("Hay");
            for (int y = 0; y < height && hungry > 0; y++)
            {
                for (int x = 0; x < width && hungry > 0; x++)
                {
                    var tile = new Point(x, y);
                    if (location.objects.ContainsKey(new Vector2(x, y)) || location.doesTileHaveProperty(x, y, "Trough", "Back") is null)
                        continue;
                    Finds[tile] = new Find { Tile = tile, Kind = FindKind.Trough, Name = "trough", Thing = tile };
                    hungry--;
                }
            }
        }

        // Things lying on the ground that the backpack can take.
        Drops.Clear();
        foreach (Debris debris in location.debris)
        {
            if (debris.Chunks.Count == 0)
                continue;
            bool takes;
            if (debris.item is not null)
                takes = player.couldInventoryAcceptThisItem(debris.item);
            else if (debris.debrisType.Value is Debris.DebrisType.OBJECT or Debris.DebrisType.RESOURCE or Debris.DebrisType.ARCHAEOLOGY && !string.IsNullOrEmpty(debris.itemId.Value))
                takes = player.couldInventoryAcceptThisItem(debris.itemId.Value, 1);
            else
                continue;
            if (!takes)
                continue;
            // Where the game takes it to be: the middle of its pieces (a felled tree's wood is one pile of
            // several). It flies to a farmer within reach of that point, not of any one piece.
            Vector2 at = default;
            foreach (Chunk chunk in debris.Chunks)
                at += chunk.position.Value;
            at /= debris.Chunks.Count;
            Drops.Add(new Vector2(at.X + 32f, at.Y + 32f));
        }

        ground.KeepOff(tick);
    }

    /// <summary>List the tiles the work has to keep off: the ways out, and indoors whatever the map has happen underfoot.</summary>
    private void FindSteps(GameLocation location)
    {
        steps.Clear();
        foreach (Warp warp in location.warps)
            steps.Add(new Point(warp.X, warp.Y));
        if (location.IsOutdoors)
            return;
        xTile.Layers.Layer back = location.map.RequireLayer("Back");
        for (int y = 0; y < back.LayerHeight; y++)
        {
            for (int x = 0; x < back.LayerWidth; x++)
            {
                if (location.doesTileHaveProperty(x, y, "TouchAction", "Back") is not null)
                    steps.Add(new Point(x, y));
            }
        }
    }

    /// <summary>What's to be collected from an object standing on a tile, if anything.</summary>
    private static Find? ToCollect(StardewValley.Object obj, Point tile, FindKind wanted)
    {
        bool Wants(FindKind kind) => (wanted & kind) != 0;
        if (Wants(FindKind.Hopper) && obj.QualifiedItemId == "(BC)99")
            return new Find { Tile = tile, Kind = FindKind.Hopper, Name = "hay hopper", Thing = obj };
        if (Wants(FindKind.Buried) && obj.QualifiedItemId is "(O)590" or "(O)SeedSpot")
            return new Find { Tile = tile, Kind = FindKind.Buried, Name = "buried spot", Thing = obj };
        if (Wants(FindKind.Lying) && obj.isSpawnedObject.Value && !obj.bigCraftable.Value && !obj.questItem.Value)
            return new Find { Tile = tile, Kind = FindKind.Lying, Name = obj.DisplayName, Yields = obj, Thing = obj };
        // (An auto-grabber or a chest never counts as ready; an egg in an incubator isn't for taking.)
        if (Wants(FindKind.Machine) && obj.readyForHarvest.Value && obj.heldObject.Value is { } made && obj is not Chest && obj.GetMachineData() is not { IsIncubator: true })
            return new Find { Tile = tile, Kind = FindKind.Machine, Name = obj.DisplayName, Yields = made, Thing = obj };
        return null;
    }

    private static bool IsRipeTea(Bush bush) => bush.size.Value == Bush.greenTeaBush && bush.readyForHarvest();

    /// <summary>Whether the map lets this tile be dug (what the hoe itself checks).</summary>
    public static bool Diggable(GameLocation location, int x, int y) =>
        location.doesTileHaveProperty(x, y, "Diggable", "Back") is not null;

    /// <summary>Whether a tile could be farmed at all: soil already, or ground that can be dug. For the overlay.</summary>
    public static bool Farmable(GameLocation location, int x, int y) =>
        Diggable(location, x, y) || location.terrainFeatures.TryGetValue(new Vector2(x, y), out TerrainFeature? feature) && feature is HoeDirt;

    /// <summary>Tiles the watering can fills up on (the game's own test), found once per place.</summary>
    public IReadOnlyList<Point> Water(GameLocation location)
    {
        if (water is not null && ReferenceEquals(location, place))
            return water;
        var found = new List<Point>();
        Layer back = location.map.RequireLayer("Back");
        for (int y = 0; y < back.LayerHeight; y++)
        {
            for (int x = 0; x < back.LayerWidth; x++)
            {
                if (location.CanRefillWateringCanOnTile(x, y))
                    found.Add(new Point(x, y));
            }
        }
        if (ReferenceEquals(location, place))
            water = found;
        return found;
    }

    /// <summary>Remember that this soil is only the hole something buried was dug out of. (On the soil itself: it's saved with it, and gone when it is.)</summary>
    public static void MarkHole(GameLocation location, Point tile)
    {
        if (location.terrainFeatures.TryGetValue(new Vector2(tile.X, tile.Y), out TerrainFeature? feature) && feature is HoeDirt { crop: null } dirt)
            dirt.modData[HoleKey] = "1";
    }

    private static Plot Read(HoeDirt dirt, Point tile, bool inPot)
    {
        var plot = new Plot { Tile = tile, Dirt = dirt, InPot = inPot };
        Crop? crop = dirt.crop;
        if (crop is null)
            return plot;
        plot.HasCrop = true;
        plot.Dead = crop.dead.Value;
        plot.Raised = crop.raisedSeeds.Value;
        plot.Ripe = !plot.Dead && dirt.readyForHarvest();
        plot.NeedsWater = !plot.Dead && dirt.needsWatering() && !dirt.isWatered();
        plot.ByScythe = crop.GetHarvestMethod() == HarvestMethod.Scythe;
        plot.Regrows = crop.RegrowsAfterHarvest();
        plot.Yields = crop.indexOfHarvest.Value ?? "";
        plot.Flower = plot.Yields.Length > 0 && ItemRegistry.GetData(plot.Yields)?.Category == StardewValley.Object.flowersCategory;
        return plot;
    }

    /// <summary>What a stump, log or boulder is called, and what the game wants to break it.</summary>
    private static (string Name, FarmTool Tool, int Level) Clump(int index)
    {
        if (index == ResourceClump.stumpIndex)
            return ("large stump", FarmTool.Axe, 1);
        if (index == ResourceClump.hollowLogIndex)
            return ("large log", FarmTool.Axe, 2);
        if (index == ResourceClump.boulderIndex)
            return ("boulder", FarmTool.Pickaxe, 2);
        if (index == ResourceClump.meteoriteIndex)
            return ("meteorite", FarmTool.Pickaxe, 3);
        if (index == ResourceClump.greenRainBush1Index || index == ResourceClump.greenRainBush2Index)
            return ("overgrown bush", FarmTool.Axe, 0);
        return ("big rock", FarmTool.Pickaxe, 0);
    }

    /// <summary>The backpack slot of the best tool of a kind, or -1.</summary>
    public static int FindTool(Farmer player, FarmTool kind)
    {
        int pick = -1, best = -1;
        for (int i = 0; i < player.Items.Count; i++)
        {
            if (player.Items[i] is not Tool tool || !Is(tool, kind))
                continue;
            if (tool.UpgradeLevel > best)
            {
                best = tool.UpgradeLevel;
                pick = i;
            }
        }
        return pick;
    }

    /// <summary>Whether a tool is of a kind.</summary>
    public static bool Is(Tool tool, FarmTool kind) => kind switch
    {
        FarmTool.Scythe => tool is MeleeWeapon weapon && weapon.isScythe(),
        FarmTool.Pickaxe => tool is Pickaxe,
        FarmTool.Axe => tool is Axe,
        FarmTool.Hoe => tool is Hoe,
        FarmTool.Can => tool is WateringCan,
        _ => false,
    };
}
