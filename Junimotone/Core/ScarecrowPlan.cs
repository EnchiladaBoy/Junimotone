using System;
using System.Collections.Generic;

namespace Junimotone.Core;

/// <summary>A kind of scarecrow, and how many there are of it.</summary>
/// <param name="Radius">Crows leave crops alone that are closer than this (in tiles, as the crow flies).</param>
public readonly record struct ScarecrowStock(string Id, int Radius, int Count);

/// <summary>
/// Where to put scarecrows so that the crops not yet guarded are, with as few as it takes: the spot that
/// guards the most is taken, then the best one for what's left, and that's compared with standing them in
/// even rows, which takes fewer on a big field. Between spots that guard the same, the one
/// that costs the least growing room, then the one nearest the middle of what it guards. No game types, so
/// it can be tested on its own.
/// </summary>
public static class ScarecrowPlan
{
    /// <summary>A scarecrow has to guard this much more to be worth putting down (a crop counts 3, soil 2, bare ground 1), or half of all there is.</summary>
    private const int LeastWorth = 8;

    /// <summary>Choose the places, the furthest-reaching scarecrows first.</summary>
    /// <param name="needs">The tiles with nothing guarding them yet, and what guarding each is worth.</param>
    /// <param name="spots">Where a scarecrow could stand, and what's lost by standing it there (0 = nothing grows there).</param>
    /// <param name="all">What everything that grows here is worth together, guarded or not.</param>
    public static List<Placing> Choose(IReadOnlyList<(int X, int Y, int Worth)> needs, IReadOnlyList<(int X, int Y, int Cost)> spots, IReadOnlyList<ScarecrowStock> stock, int all)
    {
        var placed = new List<Placing>();
        var open = new List<(int X, int Y, int Worth)>(needs);
        var used = new HashSet<(int X, int Y)>();
        var kinds = new List<ScarecrowStock>(stock);
        kinds.Sort((a, b) => b.Radius.CompareTo(a.Radius));
        foreach (ScarecrowStock kind in kinds)
        {
            if (kind.Count <= 0 || open.Count == 0)
                continue;
            List<(int X, int Y)> chosen = OneByOne(open, spots, used, kind, all);
            int value = Value(open, chosen, kind.Radius);
            if (chosen.Count > 2)
            {
                foreach (List<(int X, int Y)> rows in InRows(open, spots, used, kind, chosen.Count))
                {
                    int other = Value(open, rows, kind.Radius);
                    if (other > value)
                    {
                        chosen = rows;
                        value = other;
                    }
                }
            }
            foreach ((int x, int y) in chosen)
            {
                used.Add((x, y));
                open.RemoveAll(need => Guards(kind.Radius, x, y, need.X, need.Y));
                placed.Add(new Placing(kind.Id, x, y));
            }
        }
        return placed;
    }

    /// <summary>The game's own test: strictly closer than the radius.</summary>
    public static bool Guards(int radius, int x, int y, int cropX, int cropY)
    {
        int dx = x - cropX, dy = y - cropY;
        return dx * dx + dy * dy < radius * radius;
    }

    /// <summary>What a set of places guards, less what each scarecrow has to be good for.</summary>
    private static int Value(List<(int X, int Y, int Worth)> needs, List<(int X, int Y)> places, int radius)
    {
        int value = -LeastWorth * places.Count;
        foreach ((int x, int y, int worth) in needs)
        {
            foreach ((int X, int Y) at in places)
            {
                if (!Guards(radius, at.X, at.Y, x, y))
                    continue;
                value += worth;
                break;
            }
        }
        return value;
    }

    private static List<(int X, int Y)> OneByOne(List<(int X, int Y, int Worth)> needs, IReadOnlyList<(int X, int Y, int Cost)> spots, HashSet<(int X, int Y)> used, ScarecrowStock kind, int all)
    {
        var chosen = new List<(int X, int Y)>();
        var left = new List<(int X, int Y, int Worth)>(needs);
        var taken = new HashSet<(int X, int Y)>(used);
        while (chosen.Count < kind.Count && left.Count > 0 && Best(left, spots, taken, kind.Radius, all) is (int x, int y))
        {
            chosen.Add((x, y));
            taken.Add((x, y));
            left.RemoveAll(need => Guards(kind.Radius, x, y, need.X, need.Y));
        }
        return chosen;
    }

    /// <summary>Every even arrangement (so many across, so many down) with fewer scarecrows than a number, each on the spot nearest where it should be.</summary>
    private static IEnumerable<List<(int X, int Y)>> InRows(List<(int X, int Y, int Worth)> needs, IReadOnlyList<(int X, int Y, int Cost)> spots, HashSet<(int X, int Y)> used, ScarecrowStock kind, int fewerThan)
    {
        int left = int.MaxValue, top = int.MaxValue, right = int.MinValue, bottom = int.MinValue;
        foreach ((int x, int y, _) in needs)
        {
            left = Math.Min(left, x);
            top = Math.Min(top, y);
            right = Math.Max(right, x);
            bottom = Math.Max(bottom, y);
        }
        for (int across = 1; across < fewerThan; across++)
        {
            for (int down = 1; across * down < fewerThan; down++)
            {
                var chosen = new List<(int X, int Y)>();
                for (int i = 0; i < across * down; i++)
                {
                    double wantX = left + (right - left + 1) * (i % across + 0.5) / across - 0.5, wantY = top + (bottom - top + 1) * (i / across + 0.5) / down - 0.5;
                    (int X, int Y)? nearest = null;
                    double off = double.MaxValue;
                    foreach ((int x, int y, int cost) in spots)
                    {
                        double away = (x - wantX) * (x - wantX) + (y - wantY) * (y - wantY) + cost * 0.5;
                        if (away >= off || used.Contains((x, y)) || chosen.Contains((x, y)))
                            continue;
                        off = away;
                        nearest = (x, y);
                    }
                    if (nearest is (int, int) spot && off < kind.Radius * kind.Radius)
                        chosen.Add(spot);
                }
                yield return chosen;
            }
        }
    }

    private static (int X, int Y)? Best(List<(int X, int Y, int Worth)> needs, IReadOnlyList<(int X, int Y, int Cost)> spots, HashSet<(int X, int Y)> used, int radius, int all)
    {
        // Sums along each row, so that a circle is counted row by row and not tile by tile.
        int left = int.MaxValue, top = int.MaxValue, right = int.MinValue, bottom = int.MinValue;
        foreach ((int x, int y, _) in needs)
        {
            left = Math.Min(left, x);
            top = Math.Min(top, y);
            right = Math.Max(right, x);
            bottom = Math.Max(bottom, y);
        }
        int width = right - left + 1, height = bottom - top + 1;
        int[] sums = new int[(width + 1) * height];
        foreach ((int x, int y, int worth) in needs)
            sums[(y - top) * (width + 1) + x - left + 1] += worth;
        for (int y = 0; y < height; y++)
        {
            for (int x = 1; x <= width; x++)
                sums[y * (width + 1) + x] += sums[y * (width + 1) + x - 1];
        }
        int[] half = new int[radius];
        for (int dy = 0; dy < radius; dy++)
        {
            int dx = 0;
            while (Guards(radius, 0, 0, dx + 1, dy))
                dx++;
            half[dy] = dx;
        }

        (int X, int Y)? best = null;
        int bestScore = int.MinValue;
        double bestOff = 0;
        foreach ((int x, int y, int cost) in spots)
        {
            if (used.Contains((x, y)))
                continue;
            int guards = 0;
            for (int row = Math.Max(top, y - radius + 1); row <= Math.Min(bottom, y + radius - 1); row++)
            {
                int reach = half[Math.Abs(row - y)];
                int from = Math.Max(left, x - reach), to = Math.Min(right, x + reach);
                if (from > to)
                    continue;
                int at = (row - top) * (width + 1);
                guards += sums[at + to - left + 1] - sums[at + from - left];
            }
            if (guards <= 0 || (guards < LeastWorth && guards * 2 < all))
                continue;
            int score = guards - cost;
            double offX = x - (left + right) / 2.0, offY = y - (top + bottom) / 2.0, off = offX * offX + offY * offY;
            if (score > bestScore || (score == bestScore && off < bestOff))
            {
                best = (x, y);
                bestScore = score;
                bestOff = off;
            }
        }
        return best;
    }
}
