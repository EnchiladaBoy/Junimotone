using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;

namespace StardewAssist.Testing;

/// <summary>
/// The test area: a copy of the Secret Woods map (a pond on one side, open meadow on the other) that
/// exists only while a test save is loaded. It's added to the world after loading and taken out again
/// while the game saves, so it's never written to any save file.
/// </summary>
internal sealed class TestRange
{
    public const string LocationName = "StardewAssist_TestRange";
    private const string MapPath = "Maps\\Woods";

    /// <summary>Further than this many tiles from any water, you're in the meadow (where the monsters are).</summary>
    public const float MeadowEdge = 9f;

    /// <summary>Closer than this many tiles to water, you're back at the pond.</summary>
    public const float PondEdge = 7f;

    private GameLocation? location;
    private readonly List<Point> water = new();

    /// <summary>Where to stand to fish, and which way to face (0 up, 1 right, 2 down, 3 left).</summary>
    public Point PondSpot { get; private set; }
    public int PondFacing { get; private set; }

    /// <summary>The middle of the most open ground, for fighting.</summary>
    public Point ArenaCenter { get; private set; }

    /// <summary>The test area, if it's been set up this session.</summary>
    public GameLocation? Location => location;

    /// <summary>Make sure the test area is in the world (call after a test save loads, or after saving).</summary>
    public GameLocation Attach()
    {
        if (location is null)
        {
            location = new GameLocation(MapPath, LocationName);
            FindSpots(location);
        }
        if (!Game1.locations.Contains(location))
        {
            Game1.locations.Add(location);
            Game1.flushLocationLookup(); // in case an older copy (from a previous load) is cached by name
        }
        return location;
    }

    /// <summary>Take the test area out of the world (before the game saves).</summary>
    public void Detach()
    {
        if (location is not null && Game1.locations.Remove(location))
            Game1.flushLocationLookup();
    }

    /// <summary>Forget the test area (when returning to the title screen).</summary>
    public void Reset() => location = null;

    /// <summary>How many tiles a tile is from the nearest water (a huge number if the map has none).</summary>
    public float DistanceToWater(Vector2 tile)
    {
        float best = float.MaxValue;
        foreach (Point p in water)
        {
            float dx = p.X - tile.X, dy = p.Y - tile.Y;
            best = Math.Min(best, dx * dx + dy * dy);
        }
        return best == float.MaxValue ? best : MathF.Sqrt(best);
    }

    /// <summary>Clear out leftover monsters (each morning).</summary>
    public void ClearMonsters()
    {
        location?.characters.RemoveWhere(npc => npc is StardewValley.Monsters.Monster);
    }

    private void FindSpots(GameLocation loc)
    {
        int w = loc.Map.Layers[0].LayerWidth;
        int h = loc.Map.Layers[0].LayerHeight;
        bool Water(int x, int y) => x >= 0 && y >= 0 && x < w && y < h && loc.isWaterTile(x, y);
        bool Open(int x, int y) => x > 0 && y > 0 && x < w - 1 && y < h - 1 && !Water(x, y) && loc.CanSpawnCharacterHere(new Vector2(x, y));

        water.Clear();
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                if (Water(x, y))
                    water.Add(new Point(x, y));
            }
        }

        // Fishing spot: open ground next to the most water straight ahead (room to cast far).
        int bestWater = -1;
        var dirs = new (int Dx, int Dy, int Facing)[] { (0, -1, 0), (1, 0, 1), (0, 1, 2), (-1, 0, 3) };
        for (int y = 1; y < h - 1; y++)
        {
            for (int x = 1; x < w - 1; x++)
            {
                if (!Open(x, y))
                    continue;
                foreach (var (dx, dy, facing) in dirs)
                {
                    int run = 0;
                    while (run < 8 && Water(x + dx * (run + 1), y + dy * (run + 1)))
                        run++;
                    if (run > bestWater)
                    {
                        bestWater = run;
                        PondSpot = new Point(x, y);
                        PondFacing = facing;
                    }
                }
            }
        }

        // Arena: the open tile with the most open ground around it, well inside the meadow (so arriving
        // there counts as being in it). If the map has no such tile, anywhere clear of the water will do.
        int bestOpen = -1;
        foreach (float clearance in new[] { MeadowEdge + 3f, 6f })
        {
            for (int y = 1; y < h - 1; y++)
            {
                for (int x = 1; x < w - 1; x++)
                {
                    if (!Open(x, y) || DistanceToWater(new Vector2(x, y)) < clearance)
                        continue;
                    int open = 0;
                    for (int dy = -5; dy <= 5; dy++)
                    {
                        for (int dx = -5; dx <= 5; dx++)
                        {
                            if (Open(x + dx, y + dy))
                                open++;
                        }
                    }
                    if (open > bestOpen)
                    {
                        bestOpen = open;
                        ArenaCenter = new Point(x, y);
                    }
                }
            }
            if (bestOpen >= 0)
                break;
        }

        if (bestWater < 0)
            PondSpot = new Point(w / 2, h / 2);
        if (bestOpen < 0)
            ArenaCenter = new Point(w / 2, h / 2);
    }
}
