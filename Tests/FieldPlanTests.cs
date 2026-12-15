using System;
using System.Collections.Generic;
using System.Linq;
using Junimotone.Core;
using Xunit;

namespace Tests;

/// <summary>Where the farmer stands to work a field, and in what order.</summary>
public class FieldPlanTests
{
    private static List<WorkTile> Block(int x, int y, int width, int height, bool fromBeside = false)
    {
        var tiles = new List<WorkTile>();
        for (int row = 0; row < height; row++)
        {
            for (int column = 0; column < width; column++)
                tiles.Add(new WorkTile(x + column, y + row, fromBeside));
        }
        return tiles;
    }

    private static bool Anywhere(int x, int y) => true;

    /// <summary>Every tile is served exactly once, from a spot that reaches it and can be stood on.</summary>
    private static void AssertServes(FieldPlan plan, IReadOnlyList<WorkTile> work, Func<int, int, bool> canStand)
    {
        var served = new Dictionary<(int, int), int>();
        foreach (Station station in plan.Stations)
        {
            Assert.True(canStand(station.X, station.Y), $"stands on ({station.X},{station.Y}), which can't be stood on");
            Assert.NotEmpty(station.Tiles);
            foreach ((int x, int y) in station.Tiles)
            {
                Assert.True(FieldPlan.Steps(station.X, station.Y, x, y) <= 1, $"({x},{y}) is out of reach of ({station.X},{station.Y})");
                served[(x, y)] = served.GetValueOrDefault((x, y)) + 1;
            }
        }
        var left = new HashSet<(int, int)>(plan.OutOfReach);
        foreach (WorkTile tile in work)
        {
            if (left.Contains((tile.X, tile.Y)))
            {
                Assert.False(served.ContainsKey((tile.X, tile.Y)));
                continue;
            }
            Assert.True(served.GetValueOrDefault((tile.X, tile.Y)) == 1, $"({tile.X},{tile.Y}) is served {served.GetValueOrDefault((tile.X, tile.Y))} times");
            if (tile.FromBeside)
                Assert.DoesNotContain(plan.Stations, s => s.X == tile.X && s.Y == tile.Y && s.Tiles.Contains((tile.X, tile.Y)));
        }
    }

    private static float NearestNext(IReadOnlyList<Station> stations, int startX, int startY)
    {
        var left = stations.ToList();
        float total = 0f;
        int x = startX, y = startY;
        while (left.Count > 0)
        {
            // (Of two as near: the upper, then the one further left.)
            Station next = left.OrderBy(s => FieldPlan.Steps(x, y, s.X, s.Y)).ThenBy(s => s.Y).ThenBy(s => s.X).First();
            total += FieldPlan.Steps(x, y, next.X, next.Y);
            (x, y) = (next.X, next.Y);
            left.Remove(next);
        }
        return total;
    }

    private static float Shortest(IReadOnlyList<Station> stations, int startX, int startY)
    {
        float best = float.PositiveInfinity;
        var order = stations.ToArray();
        void Permute(int depth)
        {
            if (depth == order.Length)
            {
                best = MathF.Min(best, FieldPlan.Length(order, startX, startY));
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
    public void Nothing_to_do_is_no_trip()
    {
        FieldPlan plan = FieldPlan.Make(new List<WorkTile>(), Anywhere, 0, 0);
        Assert.Empty(plan.Stations);
        Assert.Empty(plan.OutOfReach);
        Assert.Equal(0f, plan.Walk);
    }

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(3, 3, 1)]
    [InlineData(9, 9, 9)]
    [InlineData(12, 6, 8)]
    [InlineData(30, 30, 100)]
    [InlineData(10, 4, 8)]
    public void A_block_of_crops_needs_the_fewest_spots_there_can_be(int width, int height, int spots)
    {
        List<WorkTile> work = Block(20, 20, width, height);
        FieldPlan plan = FieldPlan.Make(work, Anywhere, 0, 0);
        AssertServes(plan, work, Anywhere);
        Assert.Empty(plan.OutOfReach);
        // One spot serves a 3 by 3 square, so this many is the least possible.
        Assert.Equal((width + 2) / 3 * ((height + 2) / 3), spots);
        Assert.Equal(spots, plan.Stations.Count);
    }

    [Fact]
    public void Work_that_cant_be_done_from_the_tile_itself_is_done_from_beside_it()
    {
        // Hoeing a block of bare ground: the farmer can't hoe the tile underfoot.
        List<WorkTile> work = Block(5, 5, 9, 6, fromBeside: true);
        FieldPlan plan = FieldPlan.Make(work, Anywhere, 0, 0);
        AssertServes(plan, work, Anywhere);
        Assert.Empty(plan.OutOfReach);
        // Never more than twice what a block of crops the same size would take.
        Assert.InRange(plan.Stations.Count, 6, 12);
    }

    [Fact]
    public void It_never_stands_where_it_cant_and_says_which_tiles_it_cant_reach()
    {
        // Crops with a wall through them, a rock to break that's walled in on all sides, and one crop
        // on an island nothing reaches.
        var walls = new HashSet<(int, int)>();
        for (int y = 0; y < 12; y++)
            walls.Add((4, y));
        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
                walls.Add((20 + dx, 20 + dy));
        }
        walls.Add((30, 30));
        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
                walls.Add((30 + dx, 30 + dy));
        }
        bool CanStand(int x, int y) => !walls.Contains((x, y));

        List<WorkTile> work = Block(0, 0, 9, 9);
        work.Add(new WorkTile(20, 20, FromBeside: true));
        work.Add(new WorkTile(30, 30));
        FieldPlan plan = FieldPlan.Make(work, CanStand, 0, 0);
        AssertServes(plan, work, CanStand);
        Assert.Equal(new[] { (20, 20), (30, 30) }, plan.OutOfReach.OrderBy(t => t.X));
        // The crops under the wall itself are still watered, from beside it.
        Assert.Contains(plan.Stations, s => s.Tiles.Contains((4, 5)));
    }

    [Fact]
    public void A_block_is_walked_along_one_row_and_back_along_the_next()
    {
        List<WorkTile> work = Block(10, 10, 30, 30);
        FieldPlan plan = FieldPlan.Make(work, Anywhere, 0, 0);
        Assert.Equal(100, plan.Stations.Count);
        // From (0,0) to the first spot at (11,11), then 99 hops of three tiles: nothing is walked twice.
        Assert.Equal(11 + 99 * 3, plan.Walk);
        Assert.Equal(plan.Walk, FieldPlan.Length(plan.Stations, 0, 0));
    }

    [Fact]
    public void The_nearest_patch_comes_first()
    {
        List<WorkTile> work = Block(10, 10, 6, 6);
        work.AddRange(Block(60, 10, 6, 6));
        FieldPlan fromLeft = FieldPlan.Make(work, Anywhere, 0, 12);
        Assert.True(fromLeft.Stations[0].X < 30);
        Assert.True(fromLeft.Stations[^1].X > 30);
        // All of one patch, then all of the other.
        Assert.Equal(1, Enumerable.Range(1, fromLeft.Stations.Count - 1).Count(i => (fromLeft.Stations[i].X < 30) != (fromLeft.Stations[i - 1].X < 30)));

        FieldPlan fromRight = FieldPlan.Make(work, Anywhere, 80, 12);
        Assert.True(fromRight.Stations[0].X > 30);
    }

    [Fact]
    public void The_trip_is_never_longer_than_always_walking_to_the_nearest_spot()
    {
        var random = new Random(5);
        for (int layout = 0; layout < 120; layout++)
        {
            // Crops scattered in clumps, as a hand-planted farm has them.
            var work = new List<WorkTile>();
            int clumps = 1 + layout % 7;
            for (int clump = 0; clump < clumps; clump++)
                work.AddRange(Block(random.Next(0, 70), random.Next(0, 50), random.Next(1, 12), random.Next(1, 9), fromBeside: random.Next(4) == 0));
            (int startX, int startY) = (random.Next(0, 80), random.Next(0, 60));

            FieldPlan plan = FieldPlan.Make(work, Anywhere, startX, startY);
            AssertServes(plan, work.GroupBy(t => (t.X, t.Y)).Select(g => g.First()).ToList(), Anywhere);
            Assert.Equal(FieldPlan.Length(plan.Stations, startX, startY), plan.Walk);
            Assert.True(plan.Walk <= NearestNext(plan.Stations, startX, startY) + 0.01f,
                $"layout {layout}: {plan.Walk} against {NearestNext(plan.Stations, startX, startY)}");
        }
    }

    [Fact]
    public void A_small_trip_is_the_shortest_there_is()
    {
        var random = new Random(9);
        for (int layout = 0; layout < 60; layout++)
        {
            var work = new List<WorkTile>();
            int spots = 1 + layout % 8;
            // Single crops far apart: one spot each.
            var used = new HashSet<(int, int)>();
            while (work.Count < spots)
            {
                (int x, int y) = (random.Next(0, 12) * 5, random.Next(0, 12) * 5);
                if (used.Add((x, y)))
                    work.Add(new WorkTile(x, y));
            }
            (int startX, int startY) = (random.Next(0, 60), random.Next(0, 60));
            FieldPlan plan = FieldPlan.Make(work, Anywhere, startX, startY);
            Assert.Equal(spots, plan.Stations.Count);
            Assert.Equal(Shortest(plan.Stations, startX, startY), plan.Walk);
        }
    }

    [Fact]
    public void The_same_field_gets_the_same_plan()
    {
        List<WorkTile> work = Block(3, 4, 17, 11);
        work.AddRange(Block(40, 9, 5, 5, fromBeside: true));
        FieldPlan one = FieldPlan.Make(work, Anywhere, 7, 30);
        FieldPlan two = FieldPlan.Make(work, Anywhere, 7, 30);
        Assert.Equal(one.Stations.Select(s => (s.X, s.Y)), two.Stations.Select(s => (s.X, s.Y)));
    }

    [Fact]
    public void A_crowded_patch_is_worked_from_inside_it()
    {
        // A patch packed with weeds and stones, all to be cleared. The way in goes through them (each is
        // cleared on the way), so the farmer can stand anywhere in the patch, and a spot on a weed takes
        // care of that weed by getting onto it.
        List<WorkTile> work = Block(0, 0, 12, 7, fromBeside: true);
        bool InPatch(int x, int y) => x >= 0 && x < 12 && y >= 0 && y < 7;
        FieldPlan plan = FieldPlan.Make(work, Anywhere, -1, -1, clearedOnArrival: InPatch);

        Assert.Empty(plan.OutOfReach);
        // Each tile is worked from one spot, or is the tile a spot stands on (cleared on the way in).
        var listed = new Dictionary<(int, int), int>();
        foreach (Station station in plan.Stations)
        {
            Assert.DoesNotContain((station.X, station.Y), station.Tiles);
            foreach ((int x, int y) in station.Tiles)
            {
                Assert.True(FieldPlan.Steps(station.X, station.Y, x, y) == 1, $"({x},{y}) from ({station.X},{station.Y})");
                listed[(x, y)] = listed.GetValueOrDefault((x, y)) + 1;
            }
        }
        var stoodOn = plan.Stations.Select(s => (s.X, s.Y)).ToHashSet();
        foreach (WorkTile tile in work)
        {
            int times = listed.GetValueOrDefault((tile.X, tile.Y));
            Assert.True(times <= 1, $"({tile.X},{tile.Y}) is worked {times} times");
            Assert.True(times == 1 || stoodOn.Contains((tile.X, tile.Y)), $"({tile.X},{tile.Y}) is never worked");
        }

        // Nine tiles a spot where it can: 84 tiles take 12 spots, not the 14 round the edge (and the
        // layers inside) that standing only on open ground would need.
        Assert.True(plan.Stations.Count <= 12, $"{plan.Stations.Count} spots");
        Assert.True(plan.Stations.All(s => InPatch(s.X, s.Y)), "every spot is in the patch");
        Assert.True(plan.Walk <= 40, $"{plan.Walk} tiles of walking");
    }

    [Fact]
    public void A_spot_is_only_counted_as_clearing_its_own_tile_where_it_can_be_stood_on()
    {
        // The weed at (5,5) is cleared on the way in, but the farmer can't stand there (say it's on a
        // ledge): it has to be done from beside it, like any other.
        var work = new List<WorkTile> { new(5, 5, FromBeside: true) };
        FieldPlan plan = FieldPlan.Make(work, (x, y) => (x, y) != (5, 5), 0, 0, clearedOnArrival: (_, _) => true);
        Assert.Single(plan.Stations);
        Assert.NotEqual((5, 5), (plan.Stations[0].X, plan.Stations[0].Y));
        Assert.Equal(new[] { (5, 5) }, plan.Stations[0].Tiles);
    }

    [Fact]
    public void A_tile_listed_twice_is_worked_once()
    {
        var work = new List<WorkTile> { new(5, 5), new(5, 5), new(6, 5) };
        FieldPlan plan = FieldPlan.Make(work, Anywhere, 0, 0);
        Assert.Single(plan.Stations);
        Assert.Equal(2, plan.Stations[0].Tiles.Count);
    }
}
