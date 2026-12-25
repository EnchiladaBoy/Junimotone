using System;
using System.Collections.Generic;
using System.Linq;
using Junimotone.Core;
using Xunit;

namespace Tests;

/// <summary>The round made when gathering what grows wild: which places, in what order, and the way through each.</summary>
public class ForageRoundTests
{
    private const float Plenty = 1_000_000f;

    /// <summary>Places along a road, by how far along they are; the farmer's at 0 and so is home.</summary>
    private static List<int> Road(float budget, params (float At, int Count, float Inside)[] places) =>
        ForageRound.Places(places.Select(place => new ForagePatch(place.Count, place.Inside)).ToArray(), places.Select(place => Math.Abs(place.At)).ToArray(),
            (a, b) => Math.Abs(places[a].At - places[b].At), places.Select(place => Math.Abs(place.At)).ToArray(), budget);

    [Fact]
    public void WithTimeForAllItGoesToAllByTheShortestWay()
    {
        Assert.Equal(new[] { 1, 2, 0 }, Road(Plenty, (300, 5, 10), (100, 1, 10), (200, 3, 10)));
        // (The short side first, and then the long one: 50 back and not 300.)
        Assert.Equal(new[] { 1, 0 }, Road(Plenty, (300, 5, 10), (-50, 1, 10)));
    }

    [Fact]
    public void WithoutTimeForAllItGoesWhereThereIsMost()
    {
        // There and home again is 600 for the one side, 400 for the other; both don't fit in 900.
        Assert.Equal(new[] { 0 }, Road(700, (300, 9, 50), (-200, 4, 50)));
        Assert.Equal(new[] { 1 }, Road(500, (300, 9, 50), (-200, 4, 50)));
    }

    [Fact]
    public void ThePlaceThereIsOnlyTimeForPartOfComesLast()
    {
        // 100 there, 50 gathering, 100 on, and 200 home leaves half of what the second place takes.
        Assert.Equal(new[] { 0, 1 }, Road(550, (100, 10, 50), (200, 20, 200)));
        // With next to nothing in the first, straight on to the second gets more: fifteen, and not twelve.
        Assert.Equal(new[] { 1 }, Road(550, (100, 2, 50), (200, 20, 200)));
        // And nothing's planned that would only be walked to and left again.
        Assert.Equal(new[] { 0 }, Road(451, (100, 2, 50), (200, 4, 200)));
    }

    [Fact]
    public void NothingThatCantBeBackFromInTime()
    {
        Assert.Empty(Road(500, (300, 9, 50)));
        Assert.Empty(Road(0, (0, 9, 50)));
        Assert.Empty(Road(-100, (0, 9, 50)));
        Assert.Empty(ForageRound.Places(Array.Empty<ForagePatch>(), Array.Empty<float>(), (_, _) => 0, Array.Empty<float>(), Plenty));
    }

    [Fact]
    public void APlaceWithNoWayThereIsLeftOut()
    {
        var order = ForageRound.Places(new[] { new ForagePatch(5, 10), new ForagePatch(5, 10) }, new[] { float.PositiveInfinity, 100f }, (_, _) => float.PositiveInfinity, new[] { 10f, 10f }, Plenty);
        Assert.Equal(new[] { 1 }, order);
    }

    [Fact]
    public void MorePlacesThanItWeighsStillGivesARound()
    {
        var places = Enumerable.Range(0, 20).Select(i => ((float)(i * 10), 1 + i % 3, 5f)).ToArray();
        List<int> order = Road(Plenty, places);
        Assert.Equal(ForageRound.MostPlaces, order.Count);
        Assert.Equal(order.Count, order.Distinct().Count());
    }

    [Fact]
    public void ItsRoundIsAsGoodAsTheBestOfEveryOrder()
    {
        var dice = new Random(4);
        for (int time = 0; time < 60; time++)
        {
            int n = 2 + dice.Next(5);
            var at = Enumerable.Range(0, n).Select(_ => (X: dice.NextSingle() * 200, Y: dice.NextSingle() * 200)).ToArray();
            var patches = at.Select(_ => new ForagePatch(1 + dice.Next(9), 10 + dice.Next(60))).ToArray();
            float Off((float X, float Y) a, (float X, float Y) b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
            float[] start = at.Select(p => Off(p, (100, 100))).ToArray(), home = at.Select(p => Off(p, (0, 0))).ToArray();
            float budget = 150 + dice.Next(900);

            // Every order of every choice, counted out by hand.
            (int Got, float Time) best = (0, 0);
            void Try(List<int> so, int got, float time)
            {
                if (got > best.Got || (got == best.Got && time < best.Time))
                    best = (got, time);
                for (int next = 0; next < n; next++)
                {
                    if (so.Contains(next))
                        continue;
                    float there = time + (so.Count == 0 ? start[next] : Off(at[so[^1]], at[next])), left = budget - there - home[next];
                    if (left <= 0)
                        continue;
                    if (left < patches[next].Inside)
                    {
                        int part = got + (int)(patches[next].Count * left / patches[next].Inside);
                        if (part > best.Got)
                            best = (part, budget - home[next]);
                        continue;
                    }
                    so.Add(next);
                    Try(so, got + patches[next].Count, there + patches[next].Inside);
                    so.RemoveAt(so.Count - 1);
                }
            }
            Try(new List<int>(), 0, 0);

            List<int> order = ForageRound.Places(patches, start, (a, b) => Off(at[a], at[b]), home, budget);
            int made = 0;
            float clock = 0;
            for (int i = 0; i < order.Count; i++)
            {
                clock += i == 0 ? start[order[i]] : Off(at[order[i - 1]], at[order[i]]);
                float left = budget - clock - home[order[i]];
                Assert.True(left > 0);
                made += left < patches[order[i]].Inside ? (int)(patches[order[i]].Count * left / patches[order[i]].Inside) : patches[order[i]].Count;
                clock += patches[order[i]].Inside;
            }
            Assert.Equal(best.Got, made);
        }
    }

    /*********
    ** Through one place
    *********/
    private static List<int> Past(float budget, float perStop, (float X, float Y)[] at, (float X, float Y) from, (float X, float Y)? to = null) =>
        ForageRound.Stops(at.Select(p => Off(p, from)).ToArray(), (a, b) => Off(at[a], at[b]), at.Select(p => to is { } end ? Off(p, end) : 0f).ToArray(), budget, perStop);

    private static float Off((float X, float Y) a, (float X, float Y) b) => MathF.Max(MathF.Abs(a.X - b.X), MathF.Abs(a.Y - b.Y));

    [Fact]
    public void ItEndsNearTheWayOut()
    {
        var row = new[] { (10f, 0f), (20f, 0f), (30f, 0f) };
        Assert.Equal(new[] { 0, 1, 2 }, Past(Plenty, 1, row, (15, 5), (100, 0)));
        Assert.Equal(new[] { 2, 1, 0 }, Past(Plenty, 1, row, (25, 5), (-60, 0)));
    }

    [Fact]
    public void WhatCantBeReachedIsLeftOut()
    {
        var order = ForageRound.Stops(new[] { 5f, float.PositiveInfinity, 9f }, (_, _) => 4f, new[] { 0f, 0f, 0f }, Plenty, 1);
        Assert.Equal(new[] { 0, 2 }, order.OrderBy(i => i));
        Assert.Empty(ForageRound.Stops(new[] { float.PositiveInfinity }, (_, _) => 4f, new[] { 0f }, Plenty, 1));
        Assert.Empty(ForageRound.Stops(Array.Empty<float>(), (_, _) => 0f, Array.Empty<float>(), Plenty, 1));
    }

    [Fact]
    public void WithoutTimeForAllItTakesTheMostThereIsTimeFor()
    {
        // One lies near by itself, four lie together a bit further the other way: the four.
        var at = new[] { (-10f, 0f), (20f, 0f), (21f, 0f), (22f, 0f), (23f, 0f) };
        Assert.Equal(new[] { 1, 2, 3, 4 }, Past(32, 2, at, (0, 0)));
        // Time for none: none, and not the nearest all the same.
        Assert.Empty(Past(5, 2, at, (0, 0)));
    }

    [Fact]
    public void ItsWayIsCloseToTheShortestThereIs()
    {
        var dice = new Random(11);
        float worst = 0, sum = 0;
        const int Times = 60;
        for (int time = 0; time < Times; time++)
        {
            int n = 3 + dice.Next(6);
            var at = Enumerable.Range(0, n).Select(_ => ((float)dice.Next(120), (float)dice.Next(80))).ToArray();
            (float, float) from = (dice.Next(120), dice.Next(80)), to = (dice.Next(120), dice.Next(80));
            float Whole(IReadOnlyList<int> way) => Enumerable.Range(0, way.Count).Sum(i => i == 0 ? Off(at[way[0]], from) : Off(at[way[i - 1]], at[way[i]])) + Off(at[way[^1]], to);
            float shortest = float.PositiveInfinity;
            void Try(List<int> so)
            {
                if (so.Count == n)
                    shortest = Math.Min(shortest, Whole(so));
                for (int next = 0; next < n; next++)
                {
                    if (so.Contains(next))
                        continue;
                    so.Add(next);
                    Try(so);
                    so.RemoveAt(so.Count - 1);
                }
            }
            Try(new List<int>());
            List<int> way = Past(Plenty, 1, at, from, to);
            Assert.Equal(n, way.Distinct().Count());
            float over = Whole(way) / Math.Max(1f, shortest) - 1f;
            worst = Math.Max(worst, over);
            sum += over;
        }
        Assert.True(worst < 0.15f, $"at the worst {worst:P1} longer than the shortest");
        Assert.True(sum / Times < 0.02f, $"on average {sum / Times:P1} longer than the shortest");
    }

    [Fact]
    public void AWholeForestIsPlannedInNoTime()
    {
        var dice = new Random(2);
        var at = Enumerable.Range(0, 48).Select(_ => ((float)dice.Next(120), (float)dice.Next(120))).ToArray();
        Past(Plenty, 1, at, (0, 0), (119, 60));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        List<int> way = Past(Plenty, 1, at, (0, 0), (119, 60));
        Assert.Equal(48, way.Count);
        Assert.True(clock.ElapsedMilliseconds < 200, $"{clock.ElapsedMilliseconds} ms");
    }
}
