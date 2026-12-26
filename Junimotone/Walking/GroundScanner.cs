using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Junimotone.Core;
using Junimotone.Mining;
using StardewValley;
using StardewValley.Extensions;
using StardewValley.Locations;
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
    /// <summary>The place as it was at the last <see cref="Read"/>. (Reading ahead leaves it alone: others may be measuring on it.)</summary>
    public readonly MineGrid Grid = new();

    /// <summary>Tiles with something standing or growing on them, walkable or not.</summary>
    public readonly HashSet<Point> Taken = new();

    /// <summary>Shut gates: the way can go through one, once <see cref="GateKeeper"/> has opened it.</summary>
    public readonly HashSet<Point> Gates = new();

    /// <summary>
    /// Also walk over tiles that do something harmless to whoever steps on them (the water's edge in the bath
    /// house, where the farmer changes clothes), and onto the ones that lead home. Set for the way home, where
    /// a tile taken for a wall could mean a night in the open; everywhere else such tiles are kept off.
    /// </summary>
    public bool OverTouchTiles;

    /// <summary>
    /// The game here has never been told what this place has in the way of its own (see <see cref="HasOwnTest"/>):
    /// it's taken to be clear, and seen to on getting there.
    /// </summary>
    public bool Hearsay;

    private GameLocation? place;
    private sbyte[] ground = Array.Empty<sbyte>();   // 0 = not asked yet, 1 = open, -1 = closed
    private int width, height;
    private bool[] shutHere = Array.Empty<bool>();   // (see Prepare)
    private bool shutKnown;
    private int nextRow;
    private readonly MineGrid standing = new();   // what stands in the place, for Prepare
    private readonly HashSet<Point> unused = new();
    private readonly Dictionary<Point, int> avoid = new();
    private readonly List<Point> expired = new();

    /// <summary>Forget what's known about the place.</summary>
    public void Reset()
    {
        place = null;
        shutKnown = false;
        nextRow = 0;
        avoid.Clear();
    }

    /// <summary>Whether it's this place that it has been asking about.</summary>
    public bool Knows(GameLocation location) => ReferenceEquals(place, location);

    /// <summary>
    /// Take over what another one has already asked the game about a place's walls: that's what reading a place takes its time
    /// over. (Two that are at work at the same time share it this way, and not one scanner: each reads the place when it
    /// needs it, and has things of its own to open or keep off in the <see cref="Grid"/>.)
    /// </summary>
    public void Learn(GroundScanner other, GameLocation location)
    {
        int size = other.width * other.height;
        if (ReferenceEquals(other, this) || !ReferenceEquals(other.place, location) || other.OverTouchTiles != OverTouchTiles || size == 0)
            return;
        if (Knows(location) && width == other.width && height == other.height)
        {
            for (int i = 0; i < size; i++)
            {
                if (ground[i] == 0)
                    ground[i] = other.ground[i];
            }
            return;
        }
        Reset();
        place = location;
        width = other.width;
        height = other.height;
        if (ground.Length < size)
            ground = new sbyte[size];
        Array.Copy(other.ground, ground, size);
    }

    /// <summary>Treat a tile as closed until a later tick (the farmer got stuck trying to walk there).</summary>
    public void Avoid(Point tile, int untilTick) => avoid[tile] = untilTick;

    /// <summary>Whether a tile is being kept off for now.</summary>
    public bool IsAvoided(Point tile) => avoid.ContainsKey(tile);

    /// <summary>A pause for <see cref="Prepare"/>: once so many milliseconds have gone by from now.</summary>
    public static Func<bool> After(double ms)
    {
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        return () => (System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency >= ms;
    }

    /// <summary>
    /// Ask the game about a place's tiles ahead of <see cref="Read"/>, a row at a time and no more in one go
    /// than <paramref name="pause"/> lets it: a town has fourteen thousand of them, and asking about all in
    /// one tick would show. Called until it returns true.
    /// </summary>
    public bool Prepare(GameLocation location, Farmer player, Func<bool> pause)
    {
        if (nextRow == 0 || !ReferenceEquals(location, place))
        {
            ReadThings(location, player, standing, unused, unused);
            nextRow = 0;
            shutKnown = false;
        }
        bool ownTest = !Hearsay && HasOwnTest(location);
        if (ownTest && shutHere.Length < width * height)
            shutHere = new bool[width * height];
        Layer buildings = location.map.RequireLayer("Buildings");
        for (; nextRow < height; nextRow++)
        {
            if (nextRow > 0 && pause())
                return false;
            for (int x = 0; x < width; x++)
            {
                if (standing[x, nextRow] == 0f && Bare(location, player, buildings, x, nextRow) && ownTest)
                    shutHere[nextRow * width + x] = ShutByThePlace(location, player, x, nextRow);
            }
        }
        nextRow = 0;
        shutKnown = ownTest;
        return true;
    }

    /// <summary>Read the place as it is now. (The tiles to keep off for now are a separate step: <see cref="KeepOff"/>.)</summary>
    public void Read(GameLocation location, Farmer player)
    {
        ReadThings(location, player, Grid, Taken, Gates);

        // Walls, water, buildings and furniture: the game's own collision test, once per tile.
        Layer buildings = location.map.RequireLayer("Buildings");
        bool ownTest = !Hearsay && HasOwnTest(location);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (Grid[x, y] != 0f)
                    continue;   // something stands here; what's under it is asked once it's gone
                // (What the place itself shuts isn't kept: a landslide is cleared, a train goes by.)
                if (!Bare(location, player, buildings, x, y) || (ownTest && (shutKnown ? shutHere[y * width + x] : ShutByThePlace(location, player, x, y))))
                    Grid[x, y] = MineGrid.Closed;
            }
        }
    }

    /// <summary>Whether a tile with nothing standing on it can be walked on: asked of the game once and remembered.</summary>
    private bool Bare(GameLocation location, Farmer player, Layer buildings, int x, int y)
    {
        if (buildings.Tiles[x, y] is not null && !MineScanner.IsWalkableBuilding(location, x, y))
            return false;
        int index = y * width + x;
        if (ground[index] == 0)
        {
            bool open = MineScanner.IsOpenGround(location, player, x, y, OverTouchTiles ? PassingTouch : null);
            // (Shut only while an animal stands there: ask again next time.)
            if (!open && AnimalOn(location, x, y))
                return false;
            ground[index] = open ? (sbyte)1 : (sbyte)-1;
        }
        return ground[index] > 0;
    }

    /// <summary>What stands and grows in the place.</summary>
    private void ReadThings(GameLocation location, Farmer player, MineGrid grid, HashSet<Point> taken, HashSet<Point> gates)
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

        grid.Reset(width, height);
        taken.Clear();
        gates.Clear();

        void Close(int x, int y)
        {
            grid[x, y] = MineGrid.Closed;
            taken.Add(new Point(x, y));
        }

        // What stands on the tiles.
        foreach (KeyValuePair<Vector2, StardewValley.Object> pair in location.objects.Pairs)
        {
            var tile = new Point((int)pair.Key.X, (int)pair.Key.Y);
            if (!grid.Inside(tile.X, tile.Y))
                continue;
            taken.Add(tile);
            if (GateKeeper.IsShut(pair.Value))
            {
                gates.Add(tile);
                grid[tile.X, tile.Y] = GateKeeper.Work;
            }
            else if (!pair.Value.isPassable())
                grid[tile.X, tile.Y] = MineGrid.Closed;
        }
        foreach (KeyValuePair<Vector2, TerrainFeature> pair in location.terrainFeatures.Pairs)
        {
            var tile = new Point((int)pair.Key.X, (int)pair.Key.Y);
            if (!grid.Inside(tile.X, tile.Y))
                continue;
            taken.Add(tile);
            if (!pair.Value.isPassable(player))
                grid[tile.X, tile.Y] = MineGrid.Closed;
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
                if (grid.Inside(x, row) && location.doesTileHaveProperty(x, row, "TouchAction", "Back") == "Sleep")
                    grid[x, row] = MineGrid.Closed;
            }
        }
    }

    /// <summary>The kinds of place that have things of their own in the way, and whether they do.</summary>
    private static readonly Dictionary<Type, bool> OwnTests = new();

    /// <summary>
    /// Whether a kind of place has its own idea of what's in the way, on top of the map: the landslide by
    /// the mines, the turtle on the island's road, the desert's trader, a passing train. The game keeps
    /// those in a second form of its collision test, the one a farmer's own steps go through.
    /// </summary>
    private static bool HasOwnTest(GameLocation location)
    {
        Type type = location.GetType();
        if (!OwnTests.TryGetValue(type, out bool own))
        {
            own = type.GetMethod(nameof(GameLocation.isCollidingPosition), new[] { typeof(Rectangle), typeof(xTile.Dimensions.Rectangle), typeof(bool), typeof(int), typeof(bool), typeof(Character) })?.DeclaringType is Type where
                && where != typeof(GameLocation);
            OwnTests[type] = own;
        }
        return own;
    }

    /// <summary>In the mountains, the landslide before the mines and the rocks before the railroad, and the day they're gone from.</summary>
    private static readonly (Rectangle Tiles, int Days)[] Rocks = { (new Rectangle(50, 4, 3, 5), 5), (new Rectangle(8, 0, 4, 5), 31) };

    /// <summary>Whether it's the place itself that shuts a tile: its own test says no where the usual one (villagers and animals included) says yes.</summary>
    private static bool ShutByThePlace(GameLocation location, Farmer player, int x, int y)
    {
        // The game has the mountain's rocks lying there each time a save is loaded, whatever the year, and only looks at
        // how many days it has been once somebody walks in or sleeps. So from anywhere else, rocks whose days are over don't
        // count. (By the calendar too: a farmhand who joined late has played fewer days than the farm.)
        if (location is Mountain && !ReferenceEquals(location, Game1.currentLocation))
        {
            long played = Math.Max(Game1.stats.DaysPlayed, Game1.Date.TotalDays + 1);
            if (!Array.Exists(Rocks, rocks => rocks.Tiles.Contains(x, y) && played < rocks.Days))
                return false;
        }
        // (The farmer's own test rustles the grass it's asked about.)
        if (location.terrainFeatures.ContainsKey(new Vector2(x, y)))
            return false;
        var tile = new Rectangle(x * 64 + 1, y * 64 + 1, 62, 62);
        return location.isCollidingPosition(tile, Game1.viewport, true, 0, false, player)
            && !location.isCollidingPosition(tile, Game1.viewport, true, 0, false, player, pathfinding: false, skipCollisionEffects: true);
    }

    /// <summary>What a tile can do to whoever steps on it and still be walked over on the way home.</summary>
    private static readonly HashSet<string> PassingTouch = new()
    {
        "ChangeIntoSwimsuit", "ChangeOutOfSwimsuit", "PoolEntrance", "MensLocker", "WomensLocker", "FaceDirection", "Emote",
        "DesertBus", "LeaveIsland", "Theater_Exit", "DwarfSwitch", "MagicWarp",
    };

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
        if (x >= 0 && y >= 0 && x < width && y < height)
            ground[y * width + x] = 0;
    }
}
