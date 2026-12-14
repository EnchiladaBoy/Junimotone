using System;
using System.Collections.Generic;

namespace Junimotone.Core;

/// <summary>
/// The order to make a set of stops in, as one trip: from where you stand, through every stop, and on to
/// where the trip has to end (the way down), if that's known. The costs are whatever the caller measures
/// (walking and digging on a mine floor); they needn't be the same in both directions.
/// <para>
/// Up to <see cref="ExactUpTo"/> stops every order is tried, so the answer is the shortest there is. Beyond
/// that it starts from "always go to the nearest stop next" and keeps making the two changes that shorten
/// such a trip (turn a stretch of it round; move one stop somewhere else) until neither helps. That isn't
/// a proof of the shortest trip, only never longer than nearest-next.
/// </para>
/// No game types, so it can be tested on its own.
/// </summary>
public static class SweepPlan
{
    /// <summary>Try every order when there are no more stops than this (8 stops is 40,320 orders).</summary>
    public const int ExactUpTo = 8;

    /// <summary>What a leg that can't be walked counts as, so one bad leg doesn't make every trip look the same.</summary>
    private const float Unwalkable = 100_000f;

    /// <summary>Fill <paramref name="order"/> with the stops' numbers in the order to visit them. Returns the trip's length.</summary>
    /// <param name="fromStart">The cost from where you stand to each stop.</param>
    /// <param name="between">The cost from stop [i] to stop [j].</param>
    /// <param name="toEnd">The cost from each stop to where the trip must end, or null if it can end anywhere.</param>
    public static float Order(IReadOnlyList<float> fromStart, float[,] between, IReadOnlyList<float>? toEnd, List<int> order)
    {
        int count = fromStart.Count;
        order.Clear();
        if (count == 0)
            return 0f;
        if (between.GetLength(0) < count || between.GetLength(1) < count || (toEnd is not null && toEnd.Count < count))
            throw new ArgumentException("The cost tables are smaller than the list of stops.");

        var trip = new Trip(fromStart, between, toEnd, count);
        int[] best = count <= ExactUpTo ? trip.Shortest() : trip.Improved(trip.NearestNext());
        order.AddRange(best);
        return trip.Length(best);
    }

    /// <summary>The trip that always goes to the nearest stop not yet made. For comparison, and as the starting point.</summary>
    public static float NearestNext(IReadOnlyList<float> fromStart, float[,] between, IReadOnlyList<float>? toEnd, List<int> order)
    {
        order.Clear();
        if (fromStart.Count == 0)
            return 0f;
        var trip = new Trip(fromStart, between, toEnd, fromStart.Count);
        int[] stops = trip.NearestNext();
        order.AddRange(stops);
        return trip.Length(stops);
    }

    private sealed class Trip
    {
        private readonly IReadOnlyList<float> fromStart;
        private readonly float[,] between;
        private readonly IReadOnlyList<float>? toEnd;
        private readonly int count;

        public Trip(IReadOnlyList<float> fromStart, float[,] between, IReadOnlyList<float>? toEnd, int count)
        {
            this.fromStart = fromStart;
            this.between = between;
            this.toEnd = toEnd;
            this.count = count;
        }

        private static float Leg(float cost) => float.IsFinite(cost) ? cost : Unwalkable;

        private float First(int stop) => Leg(fromStart[stop]);

        private float Hop(int from, int to) => Leg(between[from, to]);

        private float Last(int stop) => toEnd is null ? 0f : Leg(toEnd[stop]);

        public float Length(int[] stops)
        {
            float total = First(stops[0]);
            for (int i = 1; i < stops.Length; i++)
                total += Hop(stops[i - 1], stops[i]);
            return total + Last(stops[^1]);
        }

        public int[] NearestNext()
        {
            var stops = new int[count];
            var made = new bool[count];
            int at = -1;
            for (int n = 0; n < count; n++)
            {
                int pick = -1;
                float nearest = float.PositiveInfinity;
                for (int stop = 0; stop < count; stop++)
                {
                    if (made[stop])
                        continue;
                    float cost = at < 0 ? First(stop) : Hop(at, stop);
                    if (cost < nearest)
                    {
                        nearest = cost;
                        pick = stop;
                    }
                }
                made[pick] = true;
                stops[n] = pick;
                at = pick;
            }
            return stops;
        }

        /// <summary>Every order, cutting a branch off as soon as it's already longer than the best found.</summary>
        public int[] Shortest()
        {
            int[] best = NearestNext();
            float bestLength = Length(best);
            var stops = new int[count];
            var made = new bool[count];

            void Extend(int depth, float soFar)
            {
                if (soFar >= bestLength)
                    return;
                if (depth == count)
                {
                    float total = soFar + Last(stops[count - 1]);
                    if (total < bestLength)
                    {
                        bestLength = total;
                        Array.Copy(stops, best, count);
                    }
                    return;
                }
                for (int stop = 0; stop < count; stop++)
                {
                    if (made[stop])
                        continue;
                    made[stop] = true;
                    stops[depth] = stop;
                    Extend(depth + 1, soFar + (depth == 0 ? First(stop) : Hop(stops[depth - 1], stop)));
                    made[stop] = false;
                }
            }

            Extend(0, 0f);
            return best;
        }

        /// <summary>Shorten a trip by turning stretches of it round and by moving single stops, until neither helps.</summary>
        public int[] Improved(int[] stops)
        {
            float length = Length(stops);
            var trial = new int[count];
            // (Each pass that changes anything shortens the trip, so this ends; the cap is only a seat belt.)
            for (int pass = 0; pass < 200; pass++)
            {
                bool better = false;

                // Turn the stretch from a to b round.
                for (int a = 0; a < count - 1 && !better; a++)
                {
                    for (int b = a + 1; b < count && !better; b++)
                    {
                        Array.Copy(stops, trial, count);
                        Array.Reverse(trial, a, b - a + 1);
                        better = Take(trial, stops, ref length);
                    }
                }

                // Move the stop at a to just before what's now at b.
                for (int a = 0; a < count && !better; a++)
                {
                    for (int b = 0; b < count && !better; b++)
                    {
                        if (a == b)
                            continue;
                        int moved = stops[a];
                        int next = 0;
                        for (int i = 0; i < count; i++)
                        {
                            if (i == a)
                                continue;
                            if (i == b && b < a)
                                trial[next++] = moved;
                            trial[next++] = stops[i];
                            if (i == b && b > a)
                                trial[next++] = moved;
                        }
                        better = Take(trial, stops, ref length);
                    }
                }

                if (!better)
                    break;
            }
            return stops;
        }

        /// <summary>Keep the trial trip if it's shorter (by more than rounding).</summary>
        private bool Take(int[] trial, int[] stops, ref float length)
        {
            float trialLength = Length(trial);
            if (trialLength >= length - 0.001f)
                return false;
            Array.Copy(trial, stops, count);
            length = trialLength;
            return true;
        }
    }
}
