using System;
using System.Collections.Generic;
using StardewAssist.Core;
using Xunit;

namespace Tests;

/// <summary>Routes through a mine floor, and walking them. Maps: '.' open, '#' closed, a digit is a rock that takes that much work.</summary>
public class MineRouteTests
{
    internal static MineGrid Map(params string[] rows)
    {
        var grid = new MineGrid();
        grid.Reset(rows[0].Length, rows.Length);
        for (int y = 0; y < rows.Length; y++)
        {
            for (int x = 0; x < rows[y].Length; x++)
            {
                char c = rows[y][x];
                grid[x, y] = c == '#' ? MineGrid.Closed : char.IsDigit(c) ? c - '0' : 0f;
            }
        }
        return grid;
    }

    private static MineRoute From(MineGrid grid, int x, int y)
    {
        var route = new MineRoute();
        route.Build(grid, x, y);
        return route;
    }

    [Fact]
    public void OpenGround_CostsItsLength_DiagonalsAreLonger()
    {
        MineRoute route = From(Map("....", "....", "...."), 0, 0);
        Assert.Equal(3f, route.CostTo(3, 0), 3);
        Assert.Equal(2.828f, route.CostTo(2, 2), 2);
        Assert.Equal(0f, route.CostTo(0, 0));
    }

    [Fact]
    public void Corners_ArentCut()
    {
        // Straight across the corner would be 1.41; going round the block is 2.
        MineRoute route = From(Map(".#", ".."), 0, 0);
        Assert.Equal(2f, route.CostTo(1, 1), 3);
    }

    [Fact]
    public void ARock_CostsItsWork_AndIsOnlyEnteredStraightOn()
    {
        MineGrid grid = Map(
            ".3.",
            "...");
        MineRoute route = From(grid, 0, 0);
        Assert.Equal(4f, route.CostTo(1, 0), 3);        // one step plus three of work
        Assert.Equal(4f, route.CostTo(2, 0), 3);        // round it underneath, square by square: no diagonals past a rock
        // From (0,1) the rock is on the diagonal: it has to be reached from (0,0) or (1,1), not across the corner.
        Assert.Equal(4f, From(grid, 0, 1).CostTo(1, 0) - 1f, 3);
    }

    [Fact]
    public void ACheapRock_IsDugThrough_AnExpensiveOneIsWalkedRound()
    {
        var path = new List<(int X, int Y)>();

        MineRoute through = From(Map(
            ".1.",
            ".#.",
            ".#.",
            "..."), 0, 0);
        Assert.True(through.PathTo(2, 0, path));
        Assert.Contains((1, 0), path);
        Assert.Equal(1, through.ClearedOnTheWay(2, 0));

        MineRoute round = From(Map(
            ".9.",
            ".#.",
            ".#.",
            "..."), 0, 0);
        Assert.True(round.PathTo(2, 0, path));
        Assert.DoesNotContain((1, 0), path);
        Assert.Equal(0, round.ClearedOnTheWay(2, 0));
    }

    [Fact]
    public void WalledOff_CantBeReached()
    {
        MineRoute route = From(Map(".#.", ".#.", ".#."), 0, 0);
        Assert.False(route.CanReach(2, 1));
        Assert.False(route.PathTo(2, 1, new List<(int X, int Y)>()));
    }

    [Fact]
    public void BestSide_IsTheNearestTileBesideSomethingSolid()
    {
        MineRoute route = From(Map(
            ".....",
            "...#.",
            "....."), 0, 1);
        Assert.True(route.BestSide(3, 1, straightOnly: true, out int x, out int y));
        Assert.Equal((2, 1), (x, y));

        // Boxed in on every side: nowhere to stand.
        MineRoute boxed = From(Map(
            ".###.",
            ".#.#.",
            ".###."), 0, 0);
        Assert.False(boxed.BestSide(2, 1, straightOnly: false, out _, out _));
    }

    [Fact]
    public void Walking_FollowsAWindingRouteToItsEnd()
    {
        MineGrid grid = Map(
            "..........",
            ".########.",
            ".#......#.",
            ".#.####.#.",
            ".#.#..#.#.",
            ".#.#.##.#.",
            ".#.#....#.",
            ".#.######.",
            ".#........",
            ".#########");
        Func<int, int, bool> solid = (x, y) => !grid.IsOpen(x, y);
        MineRoute route = From(grid, 0, 9);
        var path = new List<(int X, int Y)>();
        Assert.True(route.PathTo(4, 4, path));

        Vec start = Walk.Centre(0, 9);
        var player = new Box(start.X - 24f, start.Y - 16f, 48f, 32f);
        int index = 0;
        int ticks = 0;
        for (; ticks < 3000; ticks++)
        {
            (int X, int Y) keys = Walk.Follow(player, path, ref index, path.Count - 1, solid, out bool offRoute);
            Assert.False(offRoute);
            if (keys == (0, 0))
                break;
            player = Walk.Step(player, keys, 5f, solid);
            Assert.False(Walk.Blocked(player, solid));
        }
        Assert.Equal((4, 4), Walk.TileOf(player.Center));
        Assert.InRange((player.Center - Walk.Centre(4, 4)).Length, 0f, 8f);
        // The route is about 44 tiles; at 5 pixels a tick that's roughly 560 ticks of walking.
        Assert.InRange(ticks, 400, 900);
    }

    [Fact]
    public void Walking_StopsBeforeTheTileThatNeedsWork()
    {
        MineGrid grid = Map("...2.");
        Func<int, int, bool> solid = (x, y) => !grid.IsOpen(x, y);
        MineRoute route = From(grid, 0, 0);
        var path = new List<(int X, int Y)>();
        Assert.True(route.PathTo(4, 0, path));

        Vec start = Walk.Centre(0, 0);
        var player = new Box(start.X - 24f, start.Y - 16f, 48f, 32f);
        int index = 0;
        for (int tick = 0; tick < 500; tick++)
        {
            (int X, int Y) keys = Walk.Follow(player, path, ref index, last: 2, solid, out _);
            if (keys == (0, 0))
                break;
            player = Walk.Step(player, keys, 5f, solid);
        }
        Assert.Equal((2, 0), Walk.TileOf(player.Center));
        Assert.Equal(1, Walk.Facing(2, 0, 3, 0));
    }

    [Fact]
    public void Walking_SaysWhenThePlayerHasLeftTheRoute()
    {
        var path = new List<(int X, int Y)> { (0, 0), (1, 0), (2, 0) };
        Vec far = Walk.Centre(5, 5);
        int index = 0;
        Walk.Follow(new Box(far.X - 24f, far.Y - 16f, 48f, 32f), path, ref index, 2, (_, _) => false, out bool offRoute);
        Assert.True(offRoute);
    }
}
