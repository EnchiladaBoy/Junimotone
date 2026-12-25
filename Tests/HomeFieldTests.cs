using System;
using System.Collections.Generic;
using Junimotone.Core;
using Xunit;

namespace Junimotone.Tests;

public class HomeFieldTests
{
    private static MineGrid Grid(params string[] rows)
    {
        var grid = new MineGrid();
        grid.Reset(rows[0].Length, rows.Length);
        for (int y = 0; y < rows.Length; y++)
        {
            for (int x = 0; x < rows[y].Length; x++)
                grid[x, y] = rows[y][x] switch { '#' => MineGrid.Closed, '|' => 2f, _ => 0f };
        }
        return grid;
    }

    private static HomeField Field(PlaceGraph graph, Dictionary<string, MineGrid> grounds, float tile = 10f, float hop = 50f, Func<Way, bool>? shut = null) =>
        new(graph, name => grounds.GetValueOrDefault(name), _ => hop, tile, shut);

    [Fact]
    public void OnePlaceIsTheWalkToTheBed()
    {
        var grounds = new Dictionary<string, MineGrid> { ["Home"] = Grid(".....", ".....") };
        HomeField field = Field(new PlaceGraph(), grounds);
        field.Seed("Home", 0, 0);
        Assert.True(field.Grow());
        Assert.Equal(0f, field.Ticks("Home", 0, 0));
        Assert.Equal(40f, field.Ticks("Home", 4, 0), 3);
        Assert.Equal(10f * MathF.Sqrt(2f), field.Ticks("Home", 1, 1), 3);
    }

    [Fact]
    public void AShorterLookingWayBehindAWallIsNotTaken()
    {
        // Two ways to the house. The near one is behind a wall that has no gap; the far one is open.
        var grounds = new Dictionary<string, MineGrid>
        {
            ["Farm"] = Grid("##........", ".#........", "##........"),
            ["Home"] = Grid("....."),
        };
        var graph = new PlaceGraph();
        graph.Add(new Way("Farm", "Home", WayKind.Door, 0, 0, 0, 0));   // only 0,1 is beside it, and that's walled in
        var far = new Way("Farm", "Home", WayKind.Door, 9, 1, 0, 0);
        graph.Add(far);
        HomeField field = Field(graph, grounds);
        field.Seed("Home", 0, 0);
        field.Grow();
        Assert.Equal(6 * 10f + 50f, field.Ticks("Farm", 2, 1), 3);
        Assert.Equal(50f, field.After(far), 3);
    }

    [Fact]
    public void ARoadThatEndsATileOffTheMapIsStillARoad()
    {
        // As the island's south-east shore: its road ends beside the next map, not on it.
        var grounds = new Dictionary<string, MineGrid> { ["Shore"] = Grid("....."), ["Home"] = Grid(".....") };
        var road = new Way("Shore", "Home", WayKind.Step, 5, 0, 5, 0);
        var graph = new PlaceGraph();
        graph.Add(road);
        HomeField field = Field(graph, grounds);
        field.Seed("Home", 0, 0);
        field.Grow();
        Assert.Equal(50f + 40f, field.After(road), 3);
        Assert.Equal(40f + 10f + 50f + 40f, field.Ticks("Shore", 0, 0), 3);
    }

    [Fact]
    public void WhatStandsInACornerIsPickedUpAcrossIt()
    {
        // The thing is the wall at 3,0: only 2,1 is open beside it, across a corner nobody could step round.
        var grounds = new Dictionary<string, MineGrid> { ["Home"] = Grid("..##", "...#", "....") };
        HomeField field = Field(new PlaceGraph(), grounds);
        field.Seed("Home", 0, 1);
        field.Grow();
        Assert.True(float.IsPositiveInfinity(field.Ticks("Home", 3, 0)));
        Assert.Equal(20f, field.Beside("Home", 3, 0, straight: false), 3);
        Assert.True(float.IsPositiveInfinity(field.Beside("Home", 3, 0, straight: true)));
        Assert.True(float.IsPositiveInfinity(field.Beside("Nowhere", 3, 0, straight: false)));
        Assert.True(float.IsPositiveInfinity(field.Beside("Home", 40, 40, straight: false)));
    }

    [Fact]
    public void AShutWayIsGoneRound()
    {
        var grounds = new Dictionary<string, MineGrid> { ["Farm"] = Grid(".........."), ["Home"] = Grid(".") };
        var near = new Way("Farm", "Home", WayKind.Door, 0, 1, 0, 0);
        var far = new Way("Farm", "Home", WayKind.Door, 9, 1, 0, 0);
        var graph = new PlaceGraph();
        graph.Add(near);
        graph.Add(far);
        HomeField open = Field(graph, grounds), shut = Field(graph, grounds, shut: way => way == near);
        foreach (HomeField field in new[] { open, shut })
        {
            field.Seed("Home", 0, 0);
            field.Grow();
        }
        Assert.Equal(50f, open.Ticks("Farm", 0, 0), 3);
        Assert.Equal(140f, shut.Ticks("Farm", 0, 0), 3);
    }

    [Fact]
    public void NoWayHomeIsInfinity()
    {
        var grounds = new Dictionary<string, MineGrid> { ["Home"] = Grid(".#."), ["Island"] = Grid("...") };
        HomeField field = Field(new PlaceGraph(), grounds);
        field.Seed("Home", 0, 0);
        field.Grow();
        Assert.True(float.IsPositiveInfinity(field.Ticks("Home", 2, 0)));
        Assert.True(float.IsPositiveInfinity(field.Ticks("Island", 1, 0)));
        Assert.True(float.IsPositiveInfinity(field.Ticks("Nowhere", 1, 0)));
    }

    [Fact]
    public void ARideIsStoodOn()
    {
        var grounds = new Dictionary<string, MineGrid> { ["Desert"] = Grid("....."), ["Home"] = Grid(".") };
        var graph = new PlaceGraph();
        graph.Add(new Way("Desert", "Home", WayKind.Ride, 4, 0, 0, 0));
        HomeField field = Field(graph, grounds);
        field.Seed("Home", 0, 0);
        field.Grow();
        Assert.Equal(50f, field.Ticks("Desert", 4, 0), 3);
        Assert.Equal(90f, field.Ticks("Desert", 0, 0), 3);
    }

    [Fact]
    public void AGateIsWorthOpeningOnlyIfTheWayRoundIsLonger()
    {
        var grounds = new Dictionary<string, MineGrid>
        {
            ["Short"] = Grid(".|.", ".#.", "..."),    // round: 6 tiles; through: 2 and the gate's 2
            ["Long"] = Grid("..", ".."),
        };
        HomeField field = Field(new PlaceGraph(), grounds);
        field.Seed("Short", 0, 0);
        field.Grow();
        Assert.Equal(40f, field.Ticks("Short", 2, 0), 3);
    }

    [Fact]
    public void WorkedOutInSmallPiecesIsTheSame()
    {
        (PlaceGraph graph, Dictionary<string, MineGrid> grounds) = World(new Random(5), 4, 24);
        HomeField whole = Field(graph, grounds), pieces = Field(graph, grounds);
        whole.Seed("P0", 1, 1);
        pieces.Seed("P0", 1, 1);
        whole.Grow();
        int turns = 0;
        while (!pieces.Grow(() => true))
            turns++;
        Assert.True(turns > 1);
        foreach (string place in grounds.Keys)
        {
            for (int i = 0; i < 24 * 24; i++)
                Assert.Equal(whole.Ticks(place, i % 24, i / 24), pieces.Ticks(place, i % 24, i / 24));
        }
    }

    /// <summary>
    /// The proof that it's the quickest way: made-up valleys full of walls, gates, one-way drops, doors, rides
    /// and carts. For hundreds of starting tiles, every route there is gets tried the slow way, forwards, with
    /// the walker's own <see cref="MineRoute"/>, and the best of them must take just as long.
    /// </summary>
    [Fact]
    public void NoRouteIsQuicker()
    {
        int compared = 0, reachable = 0;
        for (int seed = 0; seed < 150; seed++)
        {
            var random = new Random(seed);
            int size = random.Next(6, 15);
            (PlaceGraph graph, Dictionary<string, MineGrid> grounds) = World(random, random.Next(2, 7), size);
            const float tile = 12.12f;
            Func<Way, float> hop = way => way.Kind switch { WayKind.Step => 40f, WayKind.Door => 55f, WayKind.Ride => 400f, _ => 130f };
            var field = new HomeField(graph, name => grounds.GetValueOrDefault(name), hop, tile);
            field.Seed("P0", 1, 1);
            field.Grow();
            for (int i = 0; i < 12; i++)
            {
                string place = "P" + random.Next(grounds.Count);
                int x = random.Next(size), y = random.Next(size);
                float slow = Slowly(graph, grounds, hop, tile, place, x, y);
                float quick = field.Ticks(place, x, y);
                compared++;
                if (float.IsPositiveInfinity(slow))
                {
                    Assert.True(float.IsPositiveInfinity(quick), $"seed {seed}: {place} {x},{y} has no way home, but the field says {quick}");
                    continue;
                }
                reachable++;
                Assert.True(MathF.Abs(slow - quick) < 0.05f + slow * 1e-4f, $"seed {seed}: from {place} {x},{y} the best route takes {slow}, the field says {quick}");
            }
        }
        Assert.True(compared == 1800 && reachable > 900, $"only {reachable} of {compared} starts had a way home");
    }

    private static (PlaceGraph, Dictionary<string, MineGrid>) World(Random random, int places, int size)
    {
        var grounds = new Dictionary<string, MineGrid>();
        for (int p = 0; p < places; p++)
        {
            var grid = new MineGrid();
            grid.Reset(size, size);
            for (int i = 0; i < size * size; i++)
            {
                double roll = random.NextDouble();
                grid[i % size, i / size] = roll < 0.24 ? MineGrid.Closed : roll < 0.29 ? 2f : 0f;
            }
            grounds["P" + p] = grid;
        }
        grounds["P0"][1, 1] = 0f;
        var graph = new PlaceGraph();
        for (int i = 0; i < places * 4; i++)
        {
            string from = "P" + random.Next(places), to = "P" + random.Next(places);
            var kind = (WayKind)random.Next(4);
            // (Ways walked into are often just off the map.)
            int x = random.Next(kind == WayKind.Step ? -1 : 0, size), y = random.Next(size);
            graph.Add(new Way(from, to, kind, x, y, random.Next(size), random.Next(size)));
        }
        return (graph, grounds);
    }

    /// <summary>The time home by trying everything: from where you stand to every way out, and from where each lands on to every next one.</summary>
    private static float Slowly(PlaceGraph graph, Dictionary<string, MineGrid> grounds, Func<Way, float> hop, float tile, string place, int x, int y)
    {
        var best = new Dictionary<Way, float>();
        float home = float.PositiveInfinity;
        void From(string at, int fromX, int fromY, float soFar)
        {
            var route = new MineRoute();
            MineGrid grid = grounds[at];
            route.Build(grid, fromX, fromY);
            if (at == "P0" && route.CanReach(1, 1))
                home = Math.Min(home, soFar + route.CostTo(1, 1) * tile);
            foreach (Way way in graph.From(at))
            {
                float walk = float.PositiveInfinity;
                if (way.Kind == WayKind.Ride)
                {
                    if (grid.IsOpen(way.X, way.Y))
                        walk = route.CostTo(way.X, way.Y);
                }
                else
                {
                    // In front of it if anything there is open at all, else at a corner.
                    for (int pass = 0; pass < 2; pass++)
                    {
                        bool any = false;
                        for (int i = 0; i < 9; i++)
                        {
                            int dx = i % 3 - 1, dy = i / 3 - 1;
                            if ((dx == 0 && dy == 0) || (dx != 0 && dy != 0) != (pass == 1) || !grid.IsOpen(way.X + dx, way.Y + dy))
                                continue;
                            any = true;
                            walk = Math.Min(walk, route.CostTo(way.X + dx, way.Y + dy));
                        }
                        if (any)
                            break;
                    }
                    if (way.Kind == WayKind.Step)
                        walk += 1f;
                }
                float there = soFar + walk * tile + hop(way);
                if (float.IsPositiveInfinity(there) || (best.TryGetValue(way, out float old) && old <= there) || there >= home)
                    continue;
                best[way] = there;
                From(way.To, way.ArriveX, way.ArriveY, there);
            }
        }
        From(place, x, y, 0f);
        return home;
    }
}
