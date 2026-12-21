using System;
using System.Collections.Generic;

namespace Junimotone.Core;

/// <summary>
/// The order to make stops in so as to make the most of them before time runs out: the eggs of an egg
/// hunt, where the nearest egg first isn't always the way to the most eggs. No game types here; the
/// distances come from the caller.
/// <para>
/// It's a beam search: of all the ways of making one stop, the cheapest few are kept; each is carried on
/// to its nearest few unvisited stops to give the ways of making two; and so on, for as long as some way
/// still fits the budget. With few stops the beam holds every way there is and the answer is exact; with
/// many it's a good one found in a millisecond or so.
/// </para>
/// </summary>
public static class StopOrder
{
    /// <summary>The most stops looked at (the nearest ones are kept when there are more).</summary>
    public const int MaxStops = 64;

    private struct State
    {
        public ulong Visited;
        public int Last;
        public float Cost;
        public int Parent;
    }

    /// <summary>A set of stops made and the one it ended at: two ways with the same are the same but for their cost.</summary>
    private readonly struct Made : IEquatable<Made>
    {
        private readonly ulong visited;
        private readonly int last;

        public Made(ulong visited, int last)
        {
            this.visited = visited;
            this.last = last;
        }

        public bool Equals(Made other) => visited == other.visited && last == other.last;

        public override bool Equals(object? obj) => obj is Made other && Equals(other);

        public override int GetHashCode() => (int)(visited ^ (visited >> 32)) * 397 ^ last;
    }

    /// <summary>The cheapest few of the first <paramref name="count"/> states, cheapest first.</summary>
    private static State[] Cheapest(State[] states, int count, int keep)
    {
        var costs = new float[count];
        var places = new int[count];
        for (int i = 0; i < count; i++)
        {
            costs[i] = states[i].Cost;
            places[i] = i;
        }
        Array.Sort(costs, places);
        var kept = new State[Math.Min(count, keep)];
        for (int i = 0; i < kept.Length; i++)
            kept[i] = states[places[i]];
        return kept;
    }

    /// <summary>
    /// The stops to make, in order, to make as many as the budget allows (and, between equals, by the
    /// shortest way). If not even one fits, the nearest one alone: something to try for.
    /// </summary>
    /// <param name="fromStart">The cost of getting to each stop from where things stand (infinity: can't be reached).</param>
    /// <param name="between">The cost of getting from one stop to another.</param>
    /// <param name="budget">The cost there's time for.</param>
    /// <param name="perStop">What making a stop costs, on top of getting to it.</param>
    /// <param name="beam">How many ways are kept at each step.</param>
    /// <param name="branch">How many next stops each way is carried on to.</param>
    public static List<int> Most(IReadOnlyList<float> fromStart, Func<int, int, float> between, float budget, float perStop = 0f, int beam = 600, int branch = 8)
    {
        // The stops in play: the reachable ones, nearest first, and no more than fit in the visited set.
        var stops = new List<int>();
        for (int i = 0; i < fromStart.Count; i++)
        {
            if (float.IsFinite(fromStart[i]))
                stops.Add(i);
        }
        stops.Sort((a, b) => fromStart[a].CompareTo(fromStart[b]));
        if (stops.Count > MaxStops)
            stops.RemoveRange(MaxStops, stops.Count - MaxStops);
        var order = new List<int>();
        if (stops.Count == 0)
            return order;

        // The way from every stop to every other, asked for once, and each stop's others nearest first.
        int n = stops.Count;
        var step = new float[n * n];
        var others = new int[n][];
        var keys = new float[n];
        var row = new int[n];
        for (int a = 0; a < n; a++)
        {
            int count = 0;
            for (int b = 0; b < n; b++)
            {
                float cost = a == b ? float.PositiveInfinity : between(stops[a], stops[b]);
                step[a * n + b] = cost;
                if (float.IsFinite(cost))
                {
                    keys[count] = cost;
                    row[count++] = b;
                }
            }
            Array.Sort(keys, row, 0, count);
            others[a] = row.AsSpan(0, count).ToArray();
        }

        var levels = new List<State[]>();
        var level = new State[n];
        for (int s = 0; s < n; s++)
            level[s] = new State { Visited = 1UL << s, Last = s, Cost = fromStart[stops[s]] + perStop, Parent = -1 };
        levels.Add(Cheapest(level, n, beam));

        branch = Math.Max(1, branch);
        var seen = new Dictionary<Made, int>(beam * branch);
        var next = new State[Math.Max(n, beam) * branch];
        while (levels[^1][0].Cost <= budget && levels.Count < n)
        {
            State[] from = levels[^1];
            int made = 0;
            seen.Clear();
            for (int f = 0; f < from.Length; f++)
            {
                State state = from[f];
                if (state.Cost > budget)
                    break;   // (sorted: the rest are over the budget too, and can't be carried on)

                // On to its nearest few unvisited stops.
                int[] near = others[state.Last];
                int carriedOn = 0;
                for (int k = 0; k < near.Length && carriedOn < branch; k++)
                {
                    int stop = near[k];
                    ulong bit = 1UL << stop;
                    if ((state.Visited & bit) != 0)
                        continue;
                    carriedOn++;
                    var carried = new State
                    {
                        Visited = state.Visited | bit,
                        Last = stop,
                        Cost = state.Cost + step[state.Last * n + stop] + perStop,
                        Parent = f,
                    };
                    // The same stops made, ending at the same one: only the cheaper way is worth keeping.
                    var key = new Made(carried.Visited, stop);
                    if (seen.TryGetValue(key, out int same))
                    {
                        if (carried.Cost < next[same].Cost)
                            next[same] = carried;
                    }
                    else
                    {
                        seen[key] = made;
                        next[made++] = carried;
                    }
                }
            }
            if (made == 0)
                break;
            // (Sorting moves the states about, which is fine: each carries its parent's place in the level before.)
            levels.Add(Cheapest(next, made, beam));
        }

        // The deepest level whose cheapest way fits the budget (the first level, if none does).
        int deepest = 0;
        for (int l = levels.Count - 1; l > 0; l--)
        {
            if (levels[l][0].Cost <= budget)
            {
                deepest = l;
                break;
            }
        }
        int index = 0;
        for (int l = deepest; l >= 0; l--)
        {
            State state = levels[l][index];
            order.Add(stops[state.Last]);
            index = state.Parent;
        }
        order.Reverse();

        // Keeping only the cheapest ways at each step can lose the one that would have gone furthest. Going to
        // the nearest stop every time is the plain way of doing this, so the answer is never worse than that.
        List<int> plain = NearestEachTime(stops, fromStart, between, budget, perStop);
        return plain.Count > order.Count ? plain : order;
    }

    /// <summary>The plain order: the nearest stop not yet made, every time, for as long as the budget lasts.</summary>
    private static List<int> NearestEachTime(List<int> stops, IReadOnlyList<float> fromStart, Func<int, int, float> between, float budget, float perStop)
    {
        var order = new List<int>();
        var made = new bool[stops.Count];
        float spent = 0f;
        int last = -1;
        while (order.Count < stops.Count)
        {
            int pick = -1;
            float best = float.PositiveInfinity;
            for (int s = 0; s < stops.Count; s++)
            {
                if (made[s])
                    continue;
                float step = last < 0 ? fromStart[stops[s]] : between(stops[last], stops[s]);
                if (step < best)
                {
                    best = step;
                    pick = s;
                }
            }
            if (pick < 0 || spent + best + perStop > budget)
                break;
            spent += best + perStop;
            made[pick] = true;
            last = pick;
            order.Add(stops[pick]);
        }
        return order;
    }

    /// <summary>What a given order costs: the way to the first stop, each way on, and each stop made.</summary>
    public static float Cost(IReadOnlyList<int> order, IReadOnlyList<float> fromStart, Func<int, int, float> between, float perStop = 0f)
    {
        float cost = 0f;
        for (int i = 0; i < order.Count; i++)
            cost += (i == 0 ? fromStart[order[0]] : between(order[i - 1], order[i])) + perStop;
        return cost;
    }
}
