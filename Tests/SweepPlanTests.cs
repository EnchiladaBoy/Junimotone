using System;
using System.Collections.Generic;
using System.Linq;
using Junimotone.Core;
using Xunit;

namespace Tests;

/// <summary>The order a floor's stops are made in when the descent clears a floor before going down.</summary>
public class SweepPlanTests
{
    /// <summary>Stops scattered on a square floor, with straight-line costs from a start in one corner.</summary>
    private static (float[] FromStart, float[,] Between, float[] ToEnd) Scatter(Random random, int count, bool lopsided = false)
    {
        var points = new (float X, float Y)[count];
        for (int i = 0; i < count; i++)
            points[i] = (random.Next(0, 40), random.Next(0, 40));
        (float X, float Y) start = (0f, 0f), end = (39f, 39f);
        float Far((float X, float Y) a, (float X, float Y) b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

        var fromStart = new float[count];
        var toEnd = new float[count];
        var between = new float[count, count];
        for (int i = 0; i < count; i++)
        {
            fromStart[i] = Far(start, points[i]);
            toEnd[i] = Far(points[i], end);
            for (int j = 0; j < count; j++)
            {
                // (Lopsided: a rock to break on the way in, as on a real floor, so there and back differ.)
                between[i, j] = Far(points[i], points[j]) + (lopsided ? random.Next(0, 6) : 0);
            }
        }
        return (fromStart, between, toEnd);
    }

    private static float Length(IReadOnlyList<int> order, float[] fromStart, float[,] between, float[]? toEnd)
    {
        float total = fromStart[order[0]];
        for (int i = 1; i < order.Count; i++)
            total += between[order[i - 1], order[i]];
        return total + (toEnd is null ? 0f : toEnd[order[^1]]);
    }

    /// <summary>The shortest trip there is, by trying every order.</summary>
    private static float Shortest(float[] fromStart, float[,] between, float[]? toEnd)
    {
        float best = float.PositiveInfinity;
        var order = Enumerable.Range(0, fromStart.Length).ToArray();
        void Permute(int depth)
        {
            if (depth == order.Length)
            {
                best = MathF.Min(best, Length(order, fromStart, between, toEnd));
                return;
            }
            for (int i = depth; i < order.Length; i++)
            {
                (order[depth], order[i]) = (order[i], order[depth]);
                Permute(depth + 1);
                (order[depth], order[i]) = (order[i], order[depth]);
            }
        }
        Permute(0);
        return best;
    }

    [Fact]
    public void No_stops_is_no_trip()
    {
        var order = new List<int> { 5 };
        Assert.Equal(0f, SweepPlan.Order(Array.Empty<float>(), new float[0, 0], null, order));
        Assert.Empty(order);
    }

    [Fact]
    public void Up_to_eight_stops_the_trip_is_the_shortest_there_is()
    {
        var random = new Random(7);
        var order = new List<int>();
        for (int count = 1; count <= SweepPlan.ExactUpTo; count++)
        {
            for (int layout = 0; layout < (count <= 6 ? 40 : 8); layout++)
            {
                var (fromStart, between, toEnd) = Scatter(random, count, lopsided: layout % 2 == 1);
                foreach (float[]? end in new[] { toEnd, null })
                {
                    float length = SweepPlan.Order(fromStart, between, end, order);
                    Assert.Equal(Enumerable.Range(0, count), order.OrderBy(stop => stop));
                    Assert.Equal(Length(order, fromStart, between, end), length, 2);
                    Assert.Equal(Shortest(fromStart, between, end), length, 2);
                }
            }
        }
    }

    [Fact]
    public void With_more_stops_its_never_longer_than_going_to_the_nearest_each_time()
    {
        var random = new Random(11);
        var order = new List<int>();
        var nearest = new List<int>();
        float planned = 0f, greedy = 0f;
        for (int layout = 0; layout < 200; layout++)
        {
            int count = 9 + layout % 12;   // 9 to 20 stops
            var (fromStart, between, toEnd) = Scatter(random, count, lopsided: layout % 2 == 1);
            float length = SweepPlan.Order(fromStart, between, toEnd, order);
            float nearestLength = SweepPlan.NearestNext(fromStart, between, toEnd, nearest);
            Assert.Equal(Enumerable.Range(0, count), order.OrderBy(stop => stop));
            Assert.True(length <= nearestLength + 0.01f, $"layout {layout}: {length} against {nearestLength}");
            planned += length;
            greedy += nearestLength;
        }
        // On floors like these the trip comes out about a seventh shorter; a tenth is the least to expect.
        Assert.True(planned < greedy * 0.9f, $"planned {planned}, nearest-next {greedy}");
    }

    [Fact]
    public void The_trip_ends_beside_the_way_down()
    {
        // Three stops in a row between you and the ladder, and one behind you: the one behind comes first.
        float[] at = { 10f, 20f, 30f, -5f };
        float[] fromStart = at.Select(MathF.Abs).ToArray();
        float[] toEnd = at.Select(x => MathF.Abs(40f - x)).ToArray();
        var between = new float[4, 4];
        for (int i = 0; i < 4; i++)
        {
            for (int j = 0; j < 4; j++)
                between[i, j] = MathF.Abs(at[i] - at[j]);
        }
        var order = new List<int>();
        SweepPlan.Order(fromStart, between, toEnd, order);
        Assert.Equal(new[] { 3, 0, 1, 2 }, order);

        // With nowhere it has to end, it needn't come back past the start: the near side first is no worse.
        SweepPlan.Order(fromStart, between, null, order);
        Assert.Equal(new[] { 3, 0, 1, 2 }, order);
    }

    [Fact]
    public void A_leg_that_cant_be_walked_doesnt_break_the_plan()
    {
        float[] fromStart = { 1f, 2f, 3f };
        var between = new float[3, 3];
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 3; j++)
                between[i, j] = i == j ? 0f : 1f;
        }
        between[0, 1] = float.PositiveInfinity;
        var order = new List<int>();
        float length = SweepPlan.Order(fromStart, between, null, order);
        Assert.Equal(3, order.Count);
        Assert.True(float.IsFinite(length));
        // The way round the bad leg: 0 then 2 then 1.
        Assert.Equal(new[] { 0, 2, 1 }, order);
    }
}
