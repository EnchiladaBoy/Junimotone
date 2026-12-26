using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Monsters;
using StardewValley.Objects;

namespace JunimotoneLab;

/// <summary>Things the lab stands on a mine floor for a test: rock crabs, barrels.</summary>
internal static class MineProps
{
    /// <summary>Open floor tiles between two distances (in tiles) of the player, nearest first within a shuffle.</summary>
    private static List<Vector2> OpenTiles(MineShaft mine, Farmer player, int nearest, int farthest, Random random)
    {
        var tiles = new List<Vector2>();
        Point at = player.TilePoint;
        for (int x = at.X - farthest; x <= at.X + farthest; x++)
        {
            for (int y = at.Y - farthest; y <= at.Y + farthest; y++)
            {
                int far = Math.Max(Math.Abs(x - at.X), Math.Abs(y - at.Y));
                if (far < nearest || far > farthest)
                    continue;
                var tile = new Vector2(x, y);
                if (!mine.isTileOnMap(tile) || !mine.isTileClearForMineObjects(tile))
                    continue;
                // Not one beside the ladder up, or in a one-tile gap: the walk to it has to exist.
                if (mine.getTileIndexAt(x, y - 1, "Buildings") == 115)
                    continue;
                tiles.Add(tile);
            }
        }
        for (int i = tiles.Count - 1; i > 0; i--)
        {
            int j = random.Next(i + 1);
            (tiles[i], tiles[j]) = (tiles[j], tiles[i]);
        }
        return tiles;
    }

    /// <summary>Take every monster off the floor and put rock crabs of the floor's own kind on it.</summary>
    public static int SwapMonstersForCrabs(MineShaft mine, Farmer player, int count, bool wait, Random random)
    {
        for (int i = mine.characters.Count - 1; i >= 0; i--)
        {
            if (mine.characters[i] is Monster)
                mine.characters.RemoveAt(i);
        }
        string name = mine.mineLevel > 120 ? "Iridium Crab" : mine.mineLevel >= 80 ? "Lava Crab" : "Rock Crab";
        int placed = 0;
        foreach (Vector2 tile in OpenTiles(mine, player, 5, 11, random))
        {
            if (placed >= count)
                break;
            var crab = new RockCrab(tile * 64f, name) { waiter = wait };
            if (!wait)
                crab.moveTowardPlayerThreshold.Value = 3;
            mine.characters.Add(crab);
            placed++;
        }
        return placed;
    }

    /// <summary>
    /// Clear the floor of nodes and gems, and stand the listed rocks ("id*count,id*count") on open tiles near the
    /// player. Returns where each is, with its ID.
    /// </summary>
    public static Dictionary<Vector2, string> PlaceRocks(MineShaft mine, Farmer player, string list, Random random)
    {
        var own = new HashSet<string> { "751", "849", "290", "850", "764", "765", "95", "2", "4", "6", "8", "10", "12", "14", "44", "46" };
        foreach (Vector2 tile in new List<Vector2>(mine.objects.Keys))
        {
            if (own.Contains(mine.objects[tile].ItemId))
                mine.objects.Remove(tile);
        }
        var placed = new Dictionary<Vector2, string>();
        List<Vector2> open = OpenTiles(mine, player, 2, 8, random);
        foreach (string entry in list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] parts = entry.Split('*');
            for (int n = parts.Length > 1 ? int.Parse(parts[1]) : 1; n > 0; n--)
            {
                int at = open.FindIndex(tile => !mine.objects.ContainsKey(tile));
                if (at < 0)
                    throw new InvalidOperationException("The lab found no room for the rocks");
                mine.objects.Add(open[at], new StardewValley.Object(parts[0], 1) { MinutesUntilReady = 3 });
                placed[open[at]] = parts[0];
                open.RemoveAt(at);
            }
        }
        return placed;
    }

    /// <summary>How far the floor's tiles are from one of them, in tiles of walking: what stands on the way (rocks) isn't counted.</summary>
    public static Dictionary<Point, int> WalkFrom(MineShaft mine, Point from)
    {
        var away = new Dictionary<Point, int> { [from] = 0 };
        var next = new Queue<Point>();
        next.Enqueue(from);
        while (next.TryDequeue(out Point at))
        {
            foreach (Point to in new[] { new Point(at.X + 1, at.Y), new Point(at.X - 1, at.Y), new Point(at.X, at.Y + 1), new Point(at.X, at.Y - 1) })
            {
                if (away.ContainsKey(to) || !mine.isTileOnMap(to.X, to.Y) || !mine.isTilePassable(new Vector2(to.X, to.Y)))
                    continue;
                away[to] = away[at] + 1;
                next.Enqueue(to);
            }
        }
        return away;
    }

    /// <summary>The floor's ladder up.</summary>
    public static Point LadderUp(MineShaft mine)
    {
        for (int x = 0; x < mine.map.Layers[0].LayerWidth; x++)
        {
            for (int y = 0; y < mine.map.Layers[0].LayerHeight; y++)
            {
                if (mine.getTileIndexAt(x, y, "Buildings") == 115)
                    return new Point(x, y);
            }
        }
        throw new InvalidOperationException("The lab found no ladder up");
    }

    /// <summary>
    /// Stand the farmer some tiles of walking from the ladder up, with the floor's own ladders down gone and, if asked for,
    /// one put down some tiles of walking from there. Returns how far each really is (-1 for none).
    /// </summary>
    public static (int Up, int Down) SetForLeaving(MineShaft mine, Farmer player, int up, int down)
    {
        for (int x = 0; x < mine.map.Layers[0].LayerWidth; x++)
        {
            for (int y = 0; y < mine.map.Layers[0].LayerHeight; y++)
            {
                if (mine.getTileIndexAt(x, y, "Buildings") is 173 or 174)
                    mine.removeTile(x, y, "Buildings");
            }
        }
        Point ladder = LadderUp(mine);
        Dictionary<Point, int> fromUp = WalkFrom(mine, new Point(ladder.X, ladder.Y + 1));
        // (Ordered by place as well, so that a floor made again gives the same tiles.)
        Point stand = fromUp.Where(pair => mine.isTileClearForMineObjects(new Vector2(pair.Key.X, pair.Key.Y)) && pair.Value <= up)
            .OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key.X).ThenBy(pair => pair.Key.Y).First().Key;
        player.Position = new Vector2(stand.X * 64f, stand.Y * 64f);
        if (down <= 0)
            return (fromUp[stand], -1);

        Dictionary<Point, int> fromHere = WalkFrom(mine, stand);
        Point hole = fromHere.Where(pair => mine.isTileClearForMineObjects(new Vector2(pair.Key.X, pair.Key.Y)) && pair.Value >= down && pair.Value <= down + 6 && fromUp.ContainsKey(pair.Key))
            .OrderBy(pair => pair.Value).ThenByDescending(pair => fromUp[pair.Key]).ThenBy(pair => pair.Key.X).ThenBy(pair => pair.Key.Y).First().Key;
        mine.createLadderAt(new Vector2(hole.X, hole.Y));
        return (fromUp[stand], fromHere[hole]);
    }

    /// <summary>Stand barrels on open tiles near the player. Returns where.</summary>
    public static List<Vector2> PlaceBarrels(MineShaft mine, Farmer player, int count, Random random)
    {
        var placed = new List<Vector2>();
        foreach (Vector2 tile in OpenTiles(mine, player, 2, 7, random))
        {
            if (placed.Count >= count)
                break;
            // Apart from each other, so each is its own job.
            bool crowded = false;
            foreach (Vector2 other in placed)
                crowded |= Math.Abs(other.X - tile.X) <= 1 && Math.Abs(other.Y - tile.Y) <= 1;
            if (crowded || mine.objects.ContainsKey(tile))
                continue;
            mine.objects.Add(tile, BreakableContainer.GetBarrelForMines(tile, mine));
            placed.Add(tile);
        }
        return placed;
    }
}
