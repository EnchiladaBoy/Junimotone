using System;
using System.Collections.Generic;
using System.Linq;
using Junimotone.Core;
using Xunit;

namespace Tests;

/// <summary>The order to collect things in to get the most before time runs out (the egg hunt).</summary>
public class StopOrderTests
{
    /// <summary>Stops on a plane, with the walk between two of them as the crow flies.</summary>
    private sealed class Field
    {
        public readonly List<(float X, float Y)> Stops = new();
        public (float X, float Y) Start;

        public float[] FromStart => Stops.Select(s => Dist(Start, s)).ToArray();

        public float Between(int a, int b) => Dist(Stops[a], Stops[b]);

        private static float Dist((float X, float Y) a, (float X, float Y) b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
    }

    /// <summary>The most stops that fit a budget, by trying every order.</summary>
    private static int BestByTryingAll(Field field, float budget, float perStop)
    {
        int best = 0;
        void Go(int last, ulong visited, float cost, int count)
        {
            best = Math.Max(best, count);
            for (int i = 0; i < field.Stops.Count; i++)
            {
                if ((visited & (1UL << i)) != 0)
                    continue;
                float next = cost + (last < 0 ? field.FromStart[i] : field.Between(last, i)) + perStop;
                if (next <= budget)
                    Go(i, visited | (1UL << i), next, count + 1);
            }
        }
        Go(-1, 0, 0f, 0);
        return best;
    }

    [Fact]
    public void Nothing_to_stop_at_gives_no_order()
    {
        Assert.Empty(StopOrder.Most(Array.Empty<float>(), (_, _) => 1f, 100f));
        Assert.Empty(StopOrder.Most(new[] { float.PositiveInfinity, float.PositiveInfinity }, (_, _) => 1f, 100f));
    }

    [Fact]
    public void Stops_in_a_row_are_taken_in_a_row()
    {
        var field = new Field { Start = (0, 0) };
        foreach (int x in new[] { 9, 3, 12, 6 })
            field.Stops.Add((x, 0));
        List<int> order = StopOrder.Most(field.FromStart, field.Between, 100f);
        Assert.Equal(new[] { 1, 3, 0, 2 }, order);
        Assert.Equal(12f, StopOrder.Cost(order, field.FromStart, field.Between), 3);
    }

    [Fact]
    public void The_budget_decides_how_many()
    {
        var field = new Field { Start = (0, 0) };
        for (int x = 3; x <= 30; x += 3)
            field.Stops.Add((x, 0));
        Assert.Equal(10, StopOrder.Most(field.FromStart, field.Between, 30f).Count);
        Assert.Equal(5, StopOrder.Most(field.FromStart, field.Between, 15f).Count);
        Assert.Equal(4, StopOrder.Most(field.FromStart, field.Between, 14.9f).Count);
        // Each stop takes time too.
        Assert.Equal(3, StopOrder.Most(field.FromStart, field.Between, 15f, perStop: 2f).Count);
    }

    [Fact]
    public void With_no_time_for_even_one_the_nearest_is_still_named()
    {
        var field = new Field { Start = (0, 0) };
        field.Stops.Add((50, 0));
        field.Stops.Add((20, 0));
        Assert.Equal(new[] { 1 }, StopOrder.Most(field.FromStart, field.Between, 5f));
    }

    [Fact]
    public void A_far_cluster_beats_near_stragglers()
    {
        // Three singles nearby, each in a different direction, and six in a bunch a little further off.
        // Going to the nearest each time spends the budget walking back and forth for the singles.
        var field = new Field { Start = (0, 0) };
        field.Stops.Add((0, -8));
        field.Stops.Add((-8, 0));
        field.Stops.Add((0, 8));
        for (int i = 0; i < 6; i++)
            field.Stops.Add((12 + i, 0));
        List<int> order = StopOrder.Most(field.FromStart, field.Between, 20f);
        Assert.Equal(6, order.Count);
        Assert.All(order, stop => Assert.True(stop >= 3));

        // Nearest-first, for comparison: fewer.
        var left = Enumerable.Range(0, field.Stops.Count).ToList();
        float spent = 0f;
        int last = -1, made = 0;
        while (left.Count > 0)
        {
            int next = left.OrderBy(i => last < 0 ? field.FromStart[i] : field.Between(last, i)).First();
            spent += last < 0 ? field.FromStart[next] : field.Between(last, next);
            if (spent > 20f)
                break;
            made++;
            last = next;
            left.Remove(next);
        }
        Assert.True(made < 6, $"nearest-first made {made}");
    }

    [Fact]
    public void A_stop_that_cant_be_reached_is_left_out()
    {
        float[] fromStart = { 2f, float.PositiveInfinity, 4f };
        float Between(int a, int b) => a == 1 || b == 1 ? float.PositiveInfinity : 2f;
        List<int> order = StopOrder.Most(fromStart, Between, 100f);
        Assert.Equal(new[] { 0, 2 }, order);
    }

    [Fact]
    public void A_stop_only_reachable_from_another_is_still_made()
    {
        // (Behind a fence from where things stand now, say, but next to another stop.)
        float[] fromStart = { 2f, 3f };
        float Between(int a, int b) => 1f;
        Assert.Equal(2, StopOrder.Most(fromStart, Between, 100f).Count);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void On_small_fields_it_makes_as_many_stops_as_trying_every_order_does(int seed)
    {
        var random = new Random(seed * 7919);
        for (int round = 0; round < 40; round++)
        {
            var field = new Field { Start = (random.Next(0, 40), random.Next(0, 40)) };
            int count = random.Next(3, 8);
            for (int i = 0; i < count; i++)
                field.Stops.Add((random.Next(0, 40), random.Next(0, 40)));
            float budget = random.Next(10, 90);
            float perStop = random.Next(0, 3);

            List<int> order = StopOrder.Most(field.FromStart, field.Between, budget, perStop);
            int best = BestByTryingAll(field, budget, perStop);
            Assert.Equal(order.Count, order.Distinct().Count());
            if (best == 0)
                Assert.Single(order);
            else
            {
                Assert.Equal(best, order.Count);
                Assert.True(StopOrder.Cost(order, field.FromStart, field.Between, perStop) <= budget + 0.001f);
            }
        }
    }

    [Fact]
    public void On_a_field_the_size_of_an_egg_hunt_it_beats_nearest_first_and_is_quick()
    {
        var random = new Random(13);
        int better = 0, worse = 0;
        double quickest = double.PositiveInfinity;
        for (int round = 0; round < 60; round++)
        {
            var field = new Field { Start = (random.Next(20, 60), random.Next(40, 80)) };
            for (int i = 0; i < 32; i++)
                field.Stops.Add((random.Next(0, 100), random.Next(0, 110)));
            const float budget = 200f;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            List<int> order = StopOrder.Most(field.FromStart, field.Between, budget, 0.5f);
            quickest = Math.Min(quickest, watch.Elapsed.TotalMilliseconds);
            Assert.True(StopOrder.Cost(order, field.FromStart, field.Between, 0.5f) <= budget + 0.001f);

            var left = Enumerable.Range(0, 32).ToList();
            float spent = 0f;
            int last = -1, made = 0;
            while (left.Count > 0)
            {
                int next = left.OrderBy(i => last < 0 ? field.FromStart[i] : field.Between(last, i)).First();
                spent += (last < 0 ? field.FromStart[next] : field.Between(last, next)) + 0.5f;
                if (spent > budget)
                    break;
                made++;
                last = next;
                left.Remove(next);
            }
            if (order.Count > made)
                better++;
            else if (order.Count < made)
                worse++;
        }
        Assert.Equal(0, worse);
        Assert.True(better >= 20, $"better than nearest-first on only {better} of 60 fields");
        // (They're all the same size. The quickest one says how long the work takes; the rest, how busy the computer is.)
        Assert.True(quickest < 50, $"no plan took less than {quickest:0.0} ms");
    }

    [Fact]
    public void More_stops_than_it_looks_at_are_cut_to_the_nearest()
    {
        var field = new Field { Start = (0, 0) };
        for (int i = 0; i < 100; i++)
            field.Stops.Add((i + 1, 0));
        List<int> order = StopOrder.Most(field.FromStart, field.Between, 1000f);
        Assert.Equal(StopOrder.MaxStops, order.Count);
        Assert.Equal(Enumerable.Range(0, StopOrder.MaxStops), order);
    }
}
