using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Junimotone.Core;
using Junimotone.Mining;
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

/// <summary>
/// Reads a farm (or the greenhouse, or any place with soil) into a walkable grid and lists of what farm
/// work is about: the tilled soil and what grows in it, what stands in the way inside the marked fields,
/// the bare ground there that could be dug, and where sprinklers reach. Walls and water are asked of the
/// game's own collision test once per tile and remembered.
/// </summary>
internal sealed class FarmScanner
{
    public readonly MineGrid Grid = new();
    public readonly Dictionary<Point, Plot> Plots = new();
    public readonly Dictionary<Point, Obstacle> Obstacles = new();

    /// <summary>Tiles inside the marked fields that are bare ground the hoe can dig.</summary>
    public readonly HashSet<Point> Bare = new();

    /// <summary>Tiles a sprinkler reaches.</summary>
    public readonly HashSet<Point> Sprinkled = new();

    /// <summary>What stands inside the marked fields that is never touched (things the player placed, fruit trees), by name.</summary>
    public readonly Dictionary<Point, string> Kept = new();

    /// <summary>Where things the backpack has room for are lying on the ground (in pixels): the point the game measures a farmer's reach from.</summary>
    public readonly List<Vector2> Drops = new();

    private GameLocation? place;
    private sbyte[] ground = Array.Empty<sbyte>();   // 0 = not asked yet, 1 = open, -1 = closed
    private int width, height;
    private readonly HashSet<Point> taken = new();
    private readonly Dictionary<Point, int> avoid = new();
    private readonly List<Point> expired = new();
    private List<Point>? water;

    /// <summary>Forget what's known about the place.</summary>
    public void Reset()
    {
        place = null;
        water = null;
        avoid.Clear();
        Plots.Clear();
        Obstacles.Clear();
        Bare.Clear();
        Sprinkled.Clear();
        Kept.Clear();
    }

    /// <summary>Treat a tile as closed until a later tick (the farmer got stuck trying to walk there).</summary>
    public void Avoid(Point tile, int untilTick) => avoid[tile] = untilTick;

    /// <summary>Read the place as it is now.</summary>
    /// <param name="fields">The fields marked here: obstacles, bare ground and kept things are only listed inside them.</param>
    public void Scan(GameLocation location, Farmer player, IReadOnlyList<TileRect> fields, int tick)
    {
        Layer back = location.map.RequireLayer("Back");
        if (!ReferenceEquals(location, place) || back.LayerWidth != width || back.LayerHeight != height)
        {
            Reset();
            place = location;
            width = back.LayerWidth;
            height = back.LayerHeight;
            if (ground.Length < width * height)
                ground = new sbyte[width * height];
            Array.Clear(ground, 0, width * height);
        }

        Grid.Reset(width, height);
        Plots.Clear();
        Obstacles.Clear();
        Bare.Clear();
        Sprinkled.Clear();
        Kept.Clear();
        taken.Clear();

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
            taken.Add(tile);
            if (!obj.isPassable())
                Grid[tile.X, tile.Y] = MineGrid.Closed;

            if (obj is IndoorPot pot)
            {
                if (pot.hoeDirt.Value is HoeDirt potDirt)
                    Plots[tile] = Read(potDirt, tile, inPot: true);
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
                if (InField(tile))
                    Kept[tile] = obj.DisplayName;
            }
        }

        foreach (KeyValuePair<Vector2, TerrainFeature> pair in location.terrainFeatures.Pairs)
        {
            TerrainFeature feature = pair.Value;
            var tile = new Point((int)pair.Key.X, (int)pair.Key.Y);
            if (!Grid.Inside(tile.X, tile.Y))
                continue;
            taken.Add(tile);
            if (!feature.isPassable(player))
                Grid[tile.X, tile.Y] = MineGrid.Closed;

            switch (feature)
            {
                case HoeDirt dirt:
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

                case FruitTree:
                    if (InField(tile))
                        Kept[tile] = "fruit tree";
                    break;

                default:
                    // Paths and the like: the player's.
                    if (InField(tile))
                        Kept[tile] = feature is Flooring ? "path" : feature.GetType().Name;
                    break;
            }
        }

        // Stumps, logs and boulders: several tiles each, aimed at by their top-left one.
        foreach (ResourceClump clump in location.resourceClumps)
        {
            var corner = new Point((int)clump.Tile.X, (int)clump.Tile.Y);
            for (int x = 0; x < clump.width.Value; x++)
            {
                for (int y = 0; y < clump.height.Value; y++)
                {
                    var tile = new Point(corner.X + x, corner.Y + y);
                    Grid[tile.X, tile.Y] = MineGrid.Closed;
                    taken.Add(tile);
                }
            }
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
            for (int x = box.Left / 64; x <= (box.Right - 1) / 64; x++)
            {
                for (int y = box.Top / 64; y <= (box.Bottom - 1) / 64; y++)
                {
                    Grid[x, y] = MineGrid.Closed;
                    taken.Add(new Point(x, y));
                }
            }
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

        // Walls, water, buildings and furniture: the game's own collision test, once per tile.
        Layer buildings = location.map.RequireLayer("Buildings");
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (Grid[x, y] != 0f)
                    continue;   // something stands here; what's under it is asked once it's gone
                if (buildings.Tiles[x, y] is not null && !MineScanner.IsWalkableBuilding(location, x, y))
                {
                    Grid[x, y] = MineGrid.Closed;
                    continue;
                }
                int index = y * width + x;
                if (ground[index] == 0)
                    ground[index] = MineScanner.IsOpenGround(location, player, x, y) ? (sbyte)1 : (sbyte)-1;
                if (ground[index] < 0)
                    Grid[x, y] = MineGrid.Closed;
            }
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
                    if (Diggable(location, x, y))
                        Bare.Add(tile);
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
    }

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

    private static bool Is(Tool tool, FarmTool kind) => kind switch
    {
        FarmTool.Scythe => tool is MeleeWeapon weapon && weapon.isScythe(),
        FarmTool.Pickaxe => tool is Pickaxe,
        FarmTool.Axe => tool is Axe,
        FarmTool.Hoe => tool is Hoe,
        FarmTool.Can => tool is WateringCan,
        _ => false,
    };
}
