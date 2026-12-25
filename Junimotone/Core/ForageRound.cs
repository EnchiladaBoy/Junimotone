using System;
using System.Collections.Generic;

namespace Junimotone.Core;

/// <summary>A place with something to gather in it.</summary>
/// <param name="Count">How many things there are.</param>
/// <param name="Inside">How long gathering all of them takes once there.</param>
public readonly record struct ForagePatch(int Count, float Inside);

/// <summary>
/// The round to make when gathering what grows wild: which places to go to and in what order, and the way
/// through one place past everything in it. It gets as much as there's time for, and between two rounds that
/// get the same, takes the shorter. No game types; lengths and times come from the caller, all in one unit.
/// </summary>
public static class ForageRound
{
    /// <summary>The most places weighed against each other in one go (more than the valley has with something growing in them).</summary>
    public const int MostPlaces = 12;

    /// <summary>
    /// The places to go to, in order. Every order of every choice of them is weighed. The last one may be a
    /// place there's only time for part of. Empty if there's no time for anything.
    /// </summary>
    /// <param name="fromStart">How long it takes to get to each place from here (infinity: no way there).</param>
    /// <param name="between">How long it takes from one place to another.</param>
    /// <param name="home">How long the way home from each place takes. That has to fit in the time as well.</param>
    /// <param name="budget">How much time there is in all.</param>
    public static List<int> Places(IReadOnlyList<ForagePatch> patches, IReadOnlyList<float> fromStart, Func<int, int, float> between, IReadOnlyList<float> home, float budget)
    {
        // With more places than can be weighed: the ones that give the most for the time.
        var use = new List<int>();
        for (int i = 0; i < patches.Count; i++)
        {
            if (patches[i].Count > 0 && float.IsFinite(fromStart[i]) && fromStart[i] + home[i] < budget)
                use.Add(i);
        }
        if (use.Count > MostPlaces)
        {
            use.Sort((a, b) => (patches[b].Count / Math.Max(1f, fromStart[b] + patches[b].Inside)).CompareTo(patches[a].Count / Math.Max(1f, fromStart[a] + patches[a].Inside)));
            use.RemoveRange(MostPlaces, use.Count - MostPlaces);
        }
        int n = use.Count;
        if (n == 0)
            return new List<int>();

        var way = new float[n, n];
        for (int a = 0; a < n; a++)
        {
            for (int b = 0; b < n; b++)
                way[a, b] = a == b ? 0f : between(use[a], use[b]);
        }

        // The quickest way to have done a set of places and be in the last of them.
        int sets = 1 << n;
        var cost = new float[sets * n];
        var before = new sbyte[sets * n];
        var count = new int[sets];
        Array.Fill(cost, float.PositiveInfinity);
        Array.Fill(before, (sbyte)-1);

        int bestSet = 0, bestLast = -1, bestPart = -1, most = 0;
        float shortest = float.PositiveInfinity;
        void Offer(int set, int last, int part, int got, float time)
        {
            if (got < most || got == 0 || (got == most && time >= shortest))
                return;
            (bestSet, bestLast, bestPart, most, shortest) = (set, last, part, got, time);
        }
        // Going on to one more place: all of it if that fits, or as much of it as does.
        void GoOn(int set, int last, float soFar)
        {
            for (int next = 0; next < n; next++)
            {
                if ((set & (1 << next)) != 0)
                    continue;
                ForagePatch patch = patches[use[next]];
                float there = soFar + (last < 0 ? fromStart[use[next]] : way[last, next]);
                float left = budget - there - home[use[next]];
                if (!(left > 0f))
                    continue;
                if (left < patch.Inside)
                {
                    Offer(set, last, next, count[set] + (int)(patch.Count * left / patch.Inside), budget - home[use[next]]);
                    continue;
                }
                int with = set | (1 << next);
                float done = there + patch.Inside;
                if (done < cost[with * n + next])
                {
                    cost[with * n + next] = done;
                    before[with * n + next] = (sbyte)last;
                }
            }
        }

        GoOn(0, -1, 0f);
        for (int set = 1; set < sets; set++)
        {
            int low = System.Numerics.BitOperations.TrailingZeroCount(set);
            count[set] = count[set & (set - 1)] + patches[use[low]].Count;
            for (int last = 0; last < n; last++)
            {
                float soFar = cost[set * n + last];
                if (!float.IsFinite(soFar))
                    continue;
                Offer(set, last, -1, count[set], soFar);
                GoOn(set, last, soFar);
            }
        }

        var order = new List<int>();
        if (bestPart >= 0)
            order.Add(use[bestPart]);
        for (int set = bestSet, last = bestLast; last >= 0;)
        {
            order.Add(use[last]);
            int earlier = before[set * n + last];
            set &= ~(1 << last);
            last = earlier;
        }
        order.Reverse();
        return order;
    }

    /// <summary>
    /// The order to gather things in, in one place: past all of them by about the shortest way that ends
    /// near the way out, if there's time for that; else the most there's time for. What can't be got to is left out.
    /// </summary>
    /// <param name="fromStart">How long it takes to get to each thing from here (infinity: it can't be reached).</param>
    /// <param name="between">How long it takes from one to another.</param>
    /// <param name="toEnd">How long it takes from each to where the farmer goes next (0 for each if that's nowhere).</param>
    /// <param name="budget">How much time there is.</param>
    /// <param name="perStop">How long gathering one takes.</param>
    public static List<int> Stops(IReadOnlyList<float> fromStart, Func<int, int, float> between, IReadOnlyList<float> toEnd, float budget, float perStop)
    {
        var order = new List<int>();
        for (int i = 0; i < fromStart.Count; i++)
        {
            if (float.IsFinite(fromStart[i]))
                order.Add(i);
        }
        if (order.Count == 0)
            return order;

        // Each thing goes in where it makes the way the least longer, the farthest first: that gives the outline
        // of a good round. Then it's put right wherever turning a stretch round, or moving one, shortens it.
        order.Sort((a, b) => fromStart[b].CompareTo(fromStart[a]) is int by and not 0 ? by : a.CompareTo(b));
        var way = new List<int>(order.Count);
        float Step(int from, int to) => to < 0 ? (from < 0 ? 0f : toEnd[from]) : from < 0 ? fromStart[to] : between(from, to);
        int At(int index) => index < 0 || index >= way.Count ? -1 : way[index];
        foreach (int stop in order)
        {
            int best = 0;
            float least = float.PositiveInfinity;
            for (int i = 0; i <= way.Count; i++)
            {
                float longer = Step(At(i - 1), stop) + Step(stop, At(i)) - Step(At(i - 1), At(i));
                if (longer < least)
                {
                    least = longer;
                    best = i;
                }
            }
            way.Insert(best, stop);
        }

        for (int round = 0; round < 40 && Shorten(way, Step); round++)
        {
        }
        if (Length(way, fromStart, between) + perStop * way.Count <= budget)
            return way;
        List<int> most = StopOrder.Most(fromStart, between, budget, perStop);
        // (Not even one: StopOrder gives the nearest all the same, and here being late is worse than having nothing.)
        return most.Count > 0 && fromStart[most[0]] + perStop <= budget ? most : new List<int>();
    }

    /// <summary>One pass over the way: turn a stretch round, or move up to three stops elsewhere, wherever that's shorter. False if nothing was.</summary>
    private static bool Shorten(List<int> way, Func<int, int, float> step)
    {
        const float Gain = 0.01f;
        int n = way.Count;
        bool better = false;
        int At(int index) => index < 0 || index >= n ? -1 : way[index];

        // (The way back is as long as the way there, near enough: only the two ends of a stretch change.)
        for (int i = 0; i < n - 1; i++)
        {
            for (int j = i + 1; j < n; j++)
            {
                float now = step(At(i - 1), way[i]) + step(way[j], At(j + 1));
                float then = step(At(i - 1), way[j]) + step(way[i], At(j + 1));
                if (then + Gain < now)
                {
                    way.Reverse(i, j - i + 1);
                    better = true;
                }
            }
        }
        for (int size = 1; size <= 3; size++)
        {
            for (int i = 0; i + size <= n; i++)
            {
                int first = way[i], last = way[i + size - 1];
                float without = step(At(i - 1), first) + step(last, At(i + size)) - step(At(i - 1), At(i + size));
                int best = -1;
                float gain = Gain;
                for (int to = 0; to <= n; to++)
                {
                    if (to >= i && to <= i + size)
                        continue;
                    float with = step(At(to - 1), first) + step(last, At(to)) - step(At(to - 1), At(to));
                    if (without - with > gain)
                    {
                        gain = without - with;
                        best = to;
                    }
                }
                if (best < 0)
                    continue;
                List<int> moved = way.GetRange(i, size);
                way.RemoveRange(i, size);
                way.InsertRange(best > i ? best - size : best, moved);
                better = true;
            }
        }
        return better;
    }

    /// <summary>How long a way past some stops is, without the stops themselves.</summary>
    public static float Length(IReadOnlyList<int> way, IReadOnlyList<float> fromStart, Func<int, int, float> between)
    {
        float length = 0f;
        for (int i = 0; i < way.Count; i++)
            length += i == 0 ? fromStart[way[i]] : between(way[i - 1], way[i]);
        return length;
    }
}
