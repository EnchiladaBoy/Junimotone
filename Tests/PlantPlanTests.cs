using System;
using System.Collections.Generic;
using System.Linq;
using Junimotone.Core;
using Xunit;

namespace Tests;

/// <summary>Which seed goes on which empty tile, and when chores eat or stop.</summary>
public class PlantPlanTests
{
    private static bool Anything(string seed, int x, int y) => true;
    private static bool Open(int x, int y) => false;

    private static List<(int X, int Y)> Row(int y, int from, int count) => Enumerable.Range(from, count).Select(x => (x, y)).ToList();

    [Fact]
    public void A_kind_is_used_up_before_the_next_is_begun()
    {
        List<(int X, int Y)> tiles = Row(5, 0, 10);
        var seeds = new[] { new SeedStock("parsnip", 4, false), new SeedStock("potato", 3, false) };
        Dictionary<(int X, int Y), string> plan = PlantPlan.Assign(tiles, seeds, Anything, Open);
        Assert.Equal(new[] { "parsnip", "parsnip", "parsnip", "parsnip", "potato", "potato", "potato" }, tiles.Take(7).Select(t => plan[t]));
        Assert.Equal(7, plan.Count);
        Assert.DoesNotContain(tiles.Skip(7), plan.ContainsKey);
    }

    [Fact]
    public void Never_more_than_there_are_seeds_or_tiles()
    {
        var seeds = new[] { new SeedStock("parsnip", 30, false) };
        Assert.Equal(6, PlantPlan.Assign(Row(0, 0, 6), seeds, Anything, Open).Count);
        Assert.Empty(PlantPlan.Assign(new List<(int X, int Y)>(), seeds, Anything, Open));
        Assert.Empty(PlantPlan.Assign(Row(0, 0, 6), Array.Empty<SeedStock>(), Anything, Open));
        Assert.Empty(PlantPlan.Assign(Row(0, 0, 6), new[] { new SeedStock("parsnip", 0, false) }, Anything, Open));
    }

    [Fact]
    public void A_seed_the_game_wont_plant_here_is_left_in_the_backpack()
    {
        // Melon seeds in spring: the next kind is planted instead.
        bool InSeason(string seed, int x, int y) => seed != "melon";
        var seeds = new[] { new SeedStock("melon", 5, false), new SeedStock("parsnip", 2, false) };
        Dictionary<(int X, int Y), string> plan = PlantPlan.Assign(Row(0, 0, 6), seeds, InSeason, Open);
        Assert.Equal(2, plan.Count);
        Assert.All(plan.Values, seed => Assert.Equal("parsnip", seed));

        // Some tiles take it and some don't (a seed that only grows in a pot, say).
        bool OnlyOnTheLeft(string seed, int x, int y) => x < 3;
        plan = PlantPlan.Assign(Row(0, 0, 6), new[] { new SeedStock("parsnip", 9, false) }, OnlyOnTheLeft, Open);
        Assert.Equal(new[] { (0, 0), (1, 0), (2, 0) }, plan.Keys.OrderBy(t => t.X));
    }

    [Fact]
    public void Trellis_crops_go_on_every_other_row()
    {
        var tiles = new List<(int X, int Y)>();
        for (int y = 10; y < 15; y++)
            tiles.AddRange(Row(y, 0, 4));
        Dictionary<(int X, int Y), string> plan = PlantPlan.Assign(tiles, new[] { new SeedStock("hops", 99, true) }, Anything, Open);
        // Rows 10, 12 and 14; the rows between stay clear to walk along.
        Assert.Equal(12, plan.Count);
        Assert.All(plan.Keys, tile => Assert.True((tile.Y - 10) % 2 == 0));
    }

    [Fact]
    public void The_rows_between_trellis_crops_take_the_next_kind()
    {
        var tiles = new List<(int X, int Y)>();
        for (int y = 0; y < 3; y++)
            tiles.AddRange(Row(y, 0, 3));
        var seeds = new[] { new SeedStock("hops", 99, true), new SeedStock("parsnip", 99, false) };
        Dictionary<(int X, int Y), string> plan = PlantPlan.Assign(tiles, seeds, Anything, Open);
        Assert.Equal(9, plan.Count);
        Assert.All(tiles, tile => Assert.Equal(tile.Y == 1 ? "parsnip" : "hops", plan[tile]));
    }

    [Fact]
    public void Every_trellis_crop_can_still_be_reached()
    {
        var random = new Random(3);
        for (int layout = 0; layout < 200; layout++)
        {
            // A ragged field with things standing in and around it.
            var tiles = new List<(int X, int Y)>();
            var blocked = new HashSet<(int, int)>();
            for (int y = 0; y < 10; y++)
            {
                for (int x = 0; x < 10; x++)
                {
                    int roll = random.Next(10);
                    if (roll < 6)
                        tiles.Add((x, y));
                    else if (roll < 8)
                        blocked.Add((x, y));
                }
            }
            for (int i = -1; i <= 10; i++)
            {
                if (random.Next(2) == 0) blocked.Add((i, -1));
                if (random.Next(2) == 0) blocked.Add((i, 10));
            }
            bool IsBlocked(int x, int y) => blocked.Contains((x, y));
            var seeds = new[] { new SeedStock("hops", random.Next(0, 80), true), new SeedStock("parsnip", random.Next(0, 80), false) };

            Dictionary<(int X, int Y), string> plan = PlantPlan.Assign(tiles, seeds, Anything, IsBlocked);
            Assert.True(plan.Values.Count(seed => seed == "hops") <= seeds[0].Count);
            Assert.True(plan.Values.Count(seed => seed == "parsnip") <= seeds[1].Count);
            foreach (KeyValuePair<(int X, int Y), string> pair in plan.Where(pair => pair.Value == "hops"))
            {
                (int x, int y) = pair.Key;
                // The tile above or below is somewhere to stand, now and after everything is planted.
                bool above = !IsBlocked(x, y - 1) && plan.GetValueOrDefault((x, y - 1)) != "hops";
                bool below = !IsBlocked(x, y + 1) && plan.GetValueOrDefault((x, y + 1)) != "hops";
                Assert.True(above || below, $"layout {layout}: the hops at ({x},{y}) are walled in");
            }
        }
    }

    [Fact]
    public void A_tile_listed_twice_gets_one_seed()
    {
        var tiles = new List<(int X, int Y)> { (1, 1), (1, 1), (2, 1) };
        Dictionary<(int X, int Y), string> plan = PlantPlan.Assign(tiles, new[] { new SeedStock("parsnip", 9, false) }, Anything, Open);
        Assert.Equal(2, plan.Count);
    }

    /*********
    ** Eating and stopping
    *********/
    private static readonly ChoreLimits Limits = new();

    private static Verdict Judge(float energy, int time = 900, bool food = false, ChoreLimits? limits = null) =>
        ChoreRules.Judge(energy, time, food, limits ?? Limits, out _);

    [Fact]
    public void With_energy_and_daylight_it_carries_on()
    {
        Assert.Equal(Verdict.Go, Judge(270));
        Assert.Equal(Verdict.Go, Judge(30));
        Assert.Equal(Verdict.Go, Judge(270, time: 2350));
    }

    [Fact]
    public void Low_on_energy_it_eats_if_it_can_and_otherwise_carries_on_until_its_really_low()
    {
        Assert.Equal(Verdict.Eat, Judge(29, food: true));
        Assert.Equal(Verdict.Go, Judge(29, food: false));
        Assert.Equal(Verdict.Eat, Judge(5, food: true));
        Assert.Equal(Verdict.Leave, ChoreRules.Judge(14, 900, false, Limits, out LeaveReason reason));
        Assert.Equal(LeaveReason.NoEnergy, reason);
    }

    [Fact]
    public void With_eating_switched_off_it_never_eats()
    {
        var limits = new ChoreLimits { EatFood = false };
        Assert.Equal(Verdict.Go, Judge(29, food: true, limits: limits));
        Assert.Equal(Verdict.Leave, Judge(14, food: true, limits: limits));
    }

    [Fact]
    public void It_stops_at_the_time_set_and_never_for_health_floors_or_a_full_backpack()
    {
        Assert.Equal(Verdict.Leave, ChoreRules.Judge(270, 2400, false, Limits, out LeaveReason reason));
        Assert.Equal(LeaveReason.Late, reason);
        Assert.Equal(Verdict.Leave, Judge(270, time: 2530));
        Assert.Equal(Verdict.Go, Judge(270, time: 2530, limits: new ChoreLimits { StopByTime = 0 }));
        Assert.Equal(Verdict.Leave, Judge(270, time: 1800, limits: new ChoreLimits { StopByTime = 1800 }));
    }
}
