using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Junimotone.Core;
using Junimotone.Mining;
using StardewValley;
using StardewValley.Extensions;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;
using xTile.Layers;

namespace Junimotone.Walking;

/// <summary>
/// Reads a place above ground into a grid of what can be walked on: not through the things that stand on
/// tiles (chests, fences, rocks, trees, stumps, bushes; a shut gate at a price), and not through walls,
/// water, buildings or furniture, which are asked of the game's own collision test once per tile and
/// remembered. The farm chores and the walk to a person both go by it.
/// </summary>
internal sealed class GroundScanner
{
    public readonly MineGrid Grid = new();

    /// <summary>Tiles with something standing or growing on them, walkable or not.</summary>
    public readonly HashSet<Point> Taken = new();

    /// <summary>Shut gates: the way can go through one, once <see cref="GateKeeper"/> has opened it.</summary>
    public readonly HashSet<Point> Gates = new();

    private GameLocation? place;
    private sbyte[] ground = Array.Empty<sbyte>();   // 0 = not asked yet, 1 = open, -1 = closed
    private int width, height;
    private readonly Dictionary<Point, int> avoid = new();
    private readonly List<Point> expired = new();

    /// <summary>Forget what's known about the place.</summary>
    public void Reset()
    {
        place = null;
        avoid.Clear();
    }

    /// <summary>Treat a tile as closed until a later tick (the farmer got stuck trying to walk there).</summary>
    public void Avoid(Point tile, int untilTick) => avoid[tile] = untilTick;

    /// <summary>Whether a tile is being kept off for now.</summary>
    public bool IsAvoided(Point tile) => avoid.ContainsKey(tile);

    /// <summary>Read the place as it is now. (The tiles to keep off for now are a separate step: <see cref="KeepOff"/>.)</summary>
    public void Read(GameLocation location, Farmer player)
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
        Taken.Clear();
        Gates.Clear();

        // What stands on the tiles.
        foreach (KeyValuePair<Vector2, StardewValley.Object> pair in location.objects.Pairs)
        {
            var tile = new Point((int)pair.Key.X, (int)pair.Key.Y);
            if (!Grid.Inside(tile.X, tile.Y))
                continue;
            Taken.Add(tile);
            if (GateKeeper.IsShut(pair.Value))
            {
                Gates.Add(tile);
                Grid[tile.X, tile.Y] = GateKeeper.Work;
            }
            else if (!pair.Value.isPassable())
                Grid[tile.X, tile.Y] = MineGrid.Closed;
        }
        foreach (KeyValuePair<Vector2, TerrainFeature> pair in location.terrainFeatures.Pairs)
        {
            var tile = new Point((int)pair.Key.X, (int)pair.Key.Y);
            if (!Grid.Inside(tile.X, tile.Y))
                continue;
            Taken.Add(tile);
            if (!pair.Value.isPassable(player))
                Grid[tile.X, tile.Y] = MineGrid.Closed;
        }

        // Stumps, logs and boulders: several tiles each.
        foreach (ResourceClump clump in location.resourceClumps)
        {
            int cornerX = (int)clump.Tile.X, cornerY = (int)clump.Tile.Y;
            for (int x = 0; x < clump.width.Value; x++)
            {
                for (int y = 0; y < clump.height.Value; y++)
                    Close(cornerX + x, cornerY + y);
            }
        }

        // Bushes.
        foreach (LargeTerrainFeature large in location.largeTerrainFeatures)
        {
            Rectangle box = large.getBoundingBox();
            for (int x = box.Left / 64; x <= (box.Right - 1) / 64; x++)
            {
                for (int y = box.Top / 64; y <= (box.Bottom - 1) / 64; y++)
                    Close(x, y);
            }
        }

        // The stairs down to the cellar take whoever steps on them: they're walked into on purpose or not at all.
        foreach (Warp stairs in PlaceMap.StairsDown(location))
            Close(stairs.X, stairs.Y);

        // Beds: the tile one is slept on asks whether to go to sleep.
        foreach (Furniture furniture in location.furniture)
        {
            if (furniture is not BedFurniture bed)
                continue;
            int left = (int)bed.TileLocation.X, row = (int)bed.TileLocation.Y + 1;
            for (int x = left; x < left + bed.getTilesWide(); x++)
            {
                if (Grid.Inside(x, row) && location.doesTileHaveProperty(x, row, "TouchAction", "Back") == "Sleep")
                    Grid[x, row] = MineGrid.Closed;
            }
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
                {
                    bool open = MineScanner.IsOpenGround(location, player, x, y);
                    if (!open && AnimalOn(location, x, y))
                    {
                        // (Shut only while it stands there: ask again next time.)
                        Grid[x, y] = MineGrid.Closed;
                        continue;
                    }
                    ground[index] = open ? (sbyte)1 : (sbyte)-1;
                }
                if (ground[index] < 0)
                    Grid[x, y] = MineGrid.Closed;
            }
        }
    }

    private static bool AnimalOn(GameLocation location, int x, int y)
    {
        if (location.animals.Length == 0)
            return false;
        var tile = new Rectangle(x * 64, y * 64, 64, 64);
        foreach (FarmAnimal animal in location.animals.Values)
        {
            if (animal.GetBoundingBox().Intersects(tile))
                return true;
        }
        return false;
    }

    /// <summary>Close the tiles that are to be kept off for now, and let go of the ones whose time is up.</summary>
    public void KeepOff(int tick)
    {
        if (avoid.Count == 0)
            return;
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

    /// <summary>Ask the game again about a tile's walls the next time the place is read (a door on it has opened).</summary>
    public void Forget(int x, int y)
    {
        if (Grid.Inside(x, y) && y * width + x < ground.Length)
            ground[y * width + x] = 0;
    }

    private void Close(int x, int y)
    {
        Grid[x, y] = MineGrid.Closed;
        Taken.Add(new Point(x, y));
    }
}
