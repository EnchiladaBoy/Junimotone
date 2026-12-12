using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Monsters;
using StardewValley.Objects;

namespace StardewAssistLab;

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
