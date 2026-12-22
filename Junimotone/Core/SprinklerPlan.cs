using System;
using System.Collections.Generic;

namespace Junimotone.Core;

/// <summary>A kind of sprinkler, and how many there are of it.</summary>
/// <param name="Radius">0 waters the four tiles beside it, 1 the eight around it, 2 the twenty-four around it, and so on.</param>
public readonly record struct SprinklerStock(string Id, int Radius, int Count);

/// <summary>Something to put down, and where.</summary>
public readonly record struct Placing(string Id, int X, int Y);

/// <summary>
/// Where to put sprinklers in the marked fields so that they water the most with the fewest. Each kind has
/// a pattern that covers open ground without a gap or an overlap (every third tile for the ones that water
/// eight, every fifth for twenty-four, a knight's move apart for four); every way of laying that pattern
/// over the field is tried, and compared with simply taking the best spot over and over. Then the odd
/// corners are filled, as long as a sprinkler there still waters enough to be worth it. No game types, so
/// it can be tested on its own.
/// </summary>
public static class SprinklerPlan
{
    /// <summary>The tiles a sprinkler waters (not its own).</summary>
    public static IEnumerable<(int X, int Y)> Reach(int radius, int x, int y)
    {
        if (radius <= 0)
        {
            yield return (x, y - 1);
            yield return (x + 1, y);
            yield return (x, y + 1);
            yield return (x - 1, y);
            yield break;
        }
        for (int dy = -radius; dy <= radius; dy++)
        {
            for (int dx = -radius; dx <= radius; dx++)
            {
                if (dx != 0 || dy != 0)
                    yield return (x + dx, y + dy);
            }
        }
    }

    /// <summary>How many tiles a sprinkler waters.</summary>
    public static int Size(int radius) => radius <= 0 ? 4 : (2 * radius + 1) * (2 * radius + 1) - 1;

    /// <summary>Choose the places, the widest-reaching sprinklers first.</summary>
    /// <param name="fields">Where they may go, the field to start with first.</param>
    /// <param name="worth">What watering a tile is worth: 0 where nothing can grow, more for a tile with a crop on it than for bare ground.</param>
    /// <param name="sprinkled">Whether a sprinkler that's there already reaches a tile.</param>
    /// <param name="canPlace">Whether a sprinkler could stand on a tile.</param>
    /// <param name="nearX">Between equally good places, the ones nearest this tile.</param>
    public static List<Placing> Choose(IReadOnlyList<TileRect> fields, Func<int, int, int> worth, Func<int, int, bool> sprinkled, Func<int, int, bool> canPlace,
        IReadOnlyList<SprinklerStock> stock, int nearX, int nearY)
    {
        var placed = new List<Placing>();
        var kinds = new List<SprinklerStock>(stock);
        kinds.Sort((a, b) => b.Radius.CompareTo(a.Radius));
        int widest = 1;
        foreach (SprinklerStock kind in kinds)
            widest = Math.Max(widest, kind.Radius);

        var watered = new HashSet<(int X, int Y)>();
        var used = new HashSet<(int X, int Y)>();
        int[] left = new int[kinds.Count];
        for (int i = 0; i < kinds.Count; i++)
            left[i] = kinds[i].Count;
        foreach (TileRect field in fields)
        {
            var ground = new Ground(field, widest, worth, (x, y) => watered.Contains((x, y)) || sprinkled(x, y), (x, y) => canPlace(x, y) && !used.Contains((x, y)), used);
            for (int i = 0; i < kinds.Count; i++)
            {
                if (left[i] <= 0)
                    continue;
                foreach ((int x, int y) in ground.Lay(kinds[i].Radius, left[i], nearX, nearY))
                {
                    left[i]--;
                    used.Add((x, y));
                    foreach ((int X, int Y) tile in Reach(kinds[i].Radius, x, y))
                        watered.Add(tile);
                    placed.Add(new Placing(kinds[i].Id, x, y));
                }
            }
        }
        return placed;
    }

    /// <summary>One field and its surroundings, as numbers in a grid.</summary>
    private sealed class Ground
    {
        private readonly TileRect field;
        private readonly int margin, width, height;
        private readonly int[] worth;
        private readonly bool[] dry, open;
        private readonly int growing;
        private int uncovered;

        public Ground(TileRect field, int widest, Func<int, int, int> worthOf, Func<int, int, bool> watered, Func<int, int, bool> canPlace, HashSet<(int X, int Y)> used)
        {
            this.field = field;
            margin = widest;
            width = field.Width + margin * 2;
            height = field.Height + margin * 2;
            worth = new int[width * height];
            dry = new bool[width * height];
            open = new bool[width * height];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int i = y * width + x, tileX = field.X + x - margin, tileY = field.Y + y - margin;
                    worth[i] = Math.Max(0, worthOf(tileX, tileY));
                    dry[i] = worth[i] > 0 && !watered(tileX, tileY) && !used.Contains((tileX, tileY));
                    open[i] = field.Contains(tileX, tileY) && canPlace(tileX, tileY);
                    if (dry[i])
                        uncovered++;
                    if (worth[i] > 0 && field.Contains(tileX, tileY))
                        growing++;
                }
            }
        }

        private int At(int x, int y) => (y - field.Y + margin) * width + (x - field.X + margin);

        /// <summary>What a sprinkler here would add: how many dry tiles, and what they're worth.</summary>
        private (int Tiles, int Worth) Gain(int radius, int x, int y, bool[] dryNow)
        {
            int tiles = 0, sum = 0;
            foreach ((int tx, int ty) in Reach(radius, x, y))
            {
                int i = At(tx, ty);
                if (dryNow[i])
                {
                    tiles++;
                    sum += worth[i];
                }
            }
            return (tiles, sum);
        }

        /// <summary>Whether a sprinkler that waters this many more tiles is worth putting down: a third of what it could, or half of a small field.</summary>
        private bool Enough(int radius, int tiles) => tiles > 0 && (tiles * 3 >= Size(radius) || tiles * 2 >= growing);

        public List<(int X, int Y)> Lay(int radius, int count, int nearX, int nearY)
        {
            List<(int X, int Y)> best = Fill(radius, count, nearX, nearY, new List<(int X, int Y)>());
            long bestValue = Value(radius, best, nearX, nearY);
            foreach (Func<int, int, bool> pattern in Patterns(radius))
            {
                List<(int X, int Y)> laid = Fill(radius, count, nearX, nearY, OnPattern(radius, count, nearX, nearY, pattern));
                long value = Value(radius, laid, nearX, nearY);
                if (value > bestValue)
                {
                    best = laid;
                    bestValue = value;
                }
            }
            foreach ((int x, int y) in best)
                Water(radius, x, y, dry, ref uncovered);
            foreach ((int x, int y) in best)
                open[At(x, y)] = false;
            return best;
        }

        /// <summary>The ways of covering a plane with this sprinkler, each as a test for whether a tile is one of its places.</summary>
        private static IEnumerable<Func<int, int, bool>> Patterns(int radius)
        {
            if (radius <= 0)
            {
                for (int i = 0; i < 5; i++)
                {
                    int shift = i;
                    yield return (x, y) => Mod(x + 2 * y, 5) == shift;
                    yield return (x, y) => Mod(x - 2 * y, 5) == shift;
                }
                yield break;
            }
            int step = 2 * radius + 1;
            for (int i = 0; i < step * step; i++)
            {
                int across = i % step, down = i / step;
                yield return (x, y) => Mod(x, step) == across && Mod(y, step) == down;
            }
        }

        private static int Mod(int value, int by) => ((value % by) + by) % by;

        private List<(int X, int Y)> OnPattern(int radius, int count, int nearX, int nearY, Func<int, int, bool> pattern)
        {
            var spots = new List<(int X, int Y, int Worth, int Far)>();
            for (int y = field.Y; y < field.Bottom; y++)
            {
                for (int x = field.X; x < field.Right; x++)
                {
                    if (!pattern(x, y) || !open[At(x, y)])
                        continue;
                    (int tiles, int sum) = Gain(radius, x, y, dry);
                    if (tiles * 3 >= Size(radius))
                        spots.Add((x, y, sum, Math.Max(Math.Abs(x - nearX), Math.Abs(y - nearY))));
                }
            }
            spots.Sort((a, b) => a.Worth != b.Worth ? b.Worth.CompareTo(a.Worth) : a.Far != b.Far ? a.Far.CompareTo(b.Far) : a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));
            var chosen = new List<(int X, int Y)>();
            for (int i = 0; i < spots.Count && i < count; i++)
                chosen.Add((spots[i].X, spots[i].Y));
            return chosen;
        }

        /// <summary>Add the best spot over and over, as long as there are sprinklers and it's worth it.</summary>
        private List<(int X, int Y)> Fill(int radius, int count, int nearX, int nearY, List<(int X, int Y)> spots)
        {
            var now = (bool[])dry.Clone();
            int stillDry = uncovered;
            var taken = new HashSet<(int X, int Y)>(spots);
            foreach ((int x, int y) in spots)
                Water(radius, x, y, now, ref stillDry);
            while (spots.Count < count && stillDry > 0)
            {
                (int X, int Y) best = default;
                int bestScore = 0, bestFar = 0;
                for (int y = field.Y; y < field.Bottom; y++)
                {
                    for (int x = field.X; x < field.Right; x++)
                    {
                        if (!open[At(x, y)] || taken.Contains((x, y)))
                            continue;
                        (int tiles, int sum) = Gain(radius, x, y, now);
                        if (!Enough(radius, tiles))
                            continue;
                        // (Its own tile grows nothing: better one that's no loss.)
                        int score = sum * 4 - Math.Min(3, worth[At(x, y)]) + 4;
                        int far = Math.Max(Math.Abs(x - nearX), Math.Abs(y - nearY));
                        if (score > bestScore || (score == bestScore && far < bestFar))
                        {
                            best = (x, y);
                            bestScore = score;
                            bestFar = far;
                        }
                    }
                }
                if (bestScore == 0)
                    break;
                spots.Add(best);
                taken.Add(best);
                Water(radius, best.X, best.Y, now, ref stillDry);
            }
            return spots;
        }

        private void Water(int radius, int x, int y, bool[] tiles, ref int stillDry)
        {
            int own = At(x, y);
            if (tiles[own])
            {
                tiles[own] = false;
                stillDry--;
            }
            foreach ((int tx, int ty) in Reach(radius, x, y))
            {
                int i = At(tx, ty);
                if (!tiles[i])
                    continue;
                tiles[i] = false;
                stillDry--;
            }
        }

        /// <summary>How good a set of places is: what it waters first, then how few it takes, then how close together near the start.</summary>
        private long Value(int radius, List<(int X, int Y)> spots, int nearX, int nearY)
        {
            var seen = new HashSet<int>();
            long sum = 0, far = 0;
            foreach ((int x, int y) in spots)
            {
                foreach ((int tx, int ty) in Reach(radius, x, y))
                {
                    int i = At(tx, ty);
                    if (dry[i] && seen.Add(i))
                        sum += worth[i];
                }
                far += Math.Max(Math.Abs(x - nearX), Math.Abs(y - nearY));
            }
            foreach ((int x, int y) in spots)
            {
                // (What stands under a sprinkler isn't watered by its neighbour.)
                if (seen.Contains(At(x, y)))
                    sum -= worth[At(x, y)];
            }
            return sum * 1_000_000L - spots.Count * 10_000L - Math.Min(9_999L, far);
        }
    }
}
