using System;
using System.Collections.Generic;

namespace Junimotone.Core;

/// <summary>A kind of seed in the backpack.</summary>
/// <param name="Id">The seed's item ID.</param>
/// <param name="Count">How many there are.</param>
/// <param name="Raised">It grows on a trellis, which can't be walked through.</param>
public readonly record struct SeedStock(string Id, int Count, bool Raised);

/// <summary>
/// Which seed goes on which empty tile. The tiles come in the order they'll be visited and the seeds in
/// the order they sit in the backpack, and a kind is used up before the next is begun, so each kind ends
/// up in one stretch of the field. Trellis crops block the way once they've sprouted, so they only go on
/// every other row (counted from the topmost tile), and only where the row above or below is somewhere
/// to stand: every one of them can still be reached to water and pick. No game types, so it can be
/// tested on its own.
/// </summary>
public static class PlantPlan
{
    /// <summary>The seed for each tile that gets one. Tiles left out get nothing.</summary>
    /// <param name="tiles">Empty tilled soil (or ground about to be tilled), in visiting order.</param>
    /// <param name="seeds">What's in the backpack, in backpack order.</param>
    /// <param name="canPlant">Whether the game lets this seed be planted on this tile today.</param>
    /// <param name="isBlocked">Whether a tile can't be stood on (and isn't one of <paramref name="tiles"/>).</param>
    public static Dictionary<(int X, int Y), string> Assign(IReadOnlyList<(int X, int Y)> tiles, IReadOnlyList<SeedStock> seeds,
        Func<string, int, int, bool> canPlant, Func<int, int, bool> isBlocked)
    {
        var plan = new Dictionary<(int X, int Y), string>();
        if (tiles.Count == 0 || seeds.Count == 0)
            return plan;

        int top = int.MaxValue;
        foreach ((int X, int Y) tile in tiles)
            top = Math.Min(top, tile.Y);
        int[] left = new int[seeds.Count];
        for (int i = 0; i < seeds.Count; i++)
            left[i] = Math.Max(0, seeds[i].Count);

        foreach ((int X, int Y) tile in tiles)
        {
            if (plan.ContainsKey(tile))
                continue;
            for (int i = 0; i < seeds.Count; i++)
            {
                if (left[i] <= 0)
                    continue;
                SeedStock seed = seeds[i];
                if (seed.Raised && !TrellisFits(tile, top, isBlocked))
                    continue;
                if (!canPlant(seed.Id, tile.X, tile.Y))
                    continue;
                plan[tile] = seed.Id;
                left[i]--;
                break;
            }
        }
        return plan;
    }

    /// <summary>
    /// Whether a trellis crop may go here: on an even row counted from the top of the field, with somewhere
    /// to stand in the row above or below (those rows never get a trellis crop, so it stays that way).
    /// </summary>
    private static bool TrellisFits((int X, int Y) tile, int top, Func<int, int, bool> isBlocked)
    {
        if ((tile.Y - top) % 2 != 0)
            return false;
        return !isBlocked(tile.X, tile.Y - 1) || !isBlocked(tile.X, tile.Y + 1);
    }
}
