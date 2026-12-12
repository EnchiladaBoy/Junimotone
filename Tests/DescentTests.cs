using System;
using System.Collections.Generic;
using StardewAssist.Core;
using Xunit;

namespace Tests;

/// <summary>The ladder odds (checked against the game's formula played out rock by rock) and the rules for eating, leaving and stopping.</summary>
public class DescentTests
{
    private static readonly LadderLuck Plain = new(StonesLeft: 30, LuckLevel: 0, DailyLuck: 0.0, NoMonsters: false, StatueBuff: false);

    [Fact]
    public void Chance_IsTheGamesFormula()
    {
        Assert.Equal(0.12, LadderOdds.Chance(10, Plain), 6);
        Assert.Equal(0.16, LadderOdds.Chance(10, Plain with { NoMonsters = true }), 6);
        Assert.Equal(0.15, LadderOdds.Chance(10, Plain with { StatueBuff = true }), 6);
        Assert.Equal(0.12 + 0.03 + 0.02, LadderOdds.Chance(10, Plain with { LuckLevel = 3, DailyLuck = 0.1 }), 6);
        // The count can't make the chance blow up.
        Assert.Equal(1.02, LadderOdds.Chance(0, Plain), 6);
        Assert.Equal(1.02, LadderOdds.Chance(-3, Plain), 6);
    }

    [Fact]
    public void TheLastRock_AlwaysGivesTheLadder()
    {
        Assert.True(LadderOdds.Gives(0.999, Plain with { StonesLeft = 1 }));
        Assert.False(LadderOdds.Gives(0.999, Plain with { StonesLeft = 5 }));
        Assert.True(LadderOdds.Gives(0.01, Plain with { StonesLeft = 500 }));
    }

    [Fact]
    public void RocksFirst_MatchesBreakingRocksOneByOne()
    {
        var random = new Random(7);
        for (int trial = 0; trial < 2000; trial++)
        {
            var luck = new LadderLuck(random.Next(1, 120), random.Next(0, 4), random.NextDouble() * 0.2 - 0.1, random.Next(2) == 0, random.Next(4) == 0);
            double roll = random.NextDouble();
            int said = LadderOdds.RocksFirst(roll, luck);

            // Break other rocks until this one would give the ladder.
            int broken = 0;
            while (!LadderOdds.Gives(roll, luck with { StonesLeft = luck.StonesLeft - broken }))
                broken++;
            Assert.Equal(broken, said);
            if (said > 0)
                Assert.False(LadderOdds.Gives(roll, luck with { StonesLeft = luck.StonesLeft - said + 1 }));
        }
    }

    [Fact]
    public void Plan_GoesStraightForARockThatGivesTheLadderNow()
    {
        var rocks = new List<RockOption>
        {
            new(Cost: 3f, Work: 2f, ClearedOnTheWay: 0, RocksFirst: 4),
            new(Cost: 9f, Work: 2f, ClearedOnTheWay: 0, RocksFirst: 0),
            new(Cost: 14f, Work: 2f, ClearedOnTheWay: 0, RocksFirst: 0),
        };
        Assert.Equal(1, LadderPlan.Next(rocks, out int goal, out float estimate));
        Assert.Equal(1, goal);
        Assert.Equal(9f, estimate, 3);
    }

    [Fact]
    public void Plan_BreaksTheNearestRockFirst_WhenTheCountHasToComeDown()
    {
        var rocks = new List<RockOption>
        {
            new(Cost: 3f, Work: 2f, ClearedOnTheWay: 0, RocksFirst: 9),
            new(Cost: 5f, Work: 2f, ClearedOnTheWay: 0, RocksFirst: 1),
            new(Cost: 40f, Work: 2f, ClearedOnTheWay: 0, RocksFirst: 0),
        };
        // Rock 1 needs one other gone first: 5 + (2 + 1.5) beats walking 40 for rock 2. So break rock 0 now.
        Assert.Equal(0, LadderPlan.Next(rocks, out int goal, out float estimate));
        Assert.Equal(1, goal);
        Assert.Equal(8.5f, estimate, 3);
    }

    [Fact]
    public void Plan_CountsRocksBrokenOnTheWay()
    {
        var rocks = new List<RockOption>
        {
            new(Cost: 12f, Work: 2f, ClearedOnTheWay: 2, RocksFirst: 2),
            new(Cost: 2f, Work: 2f, ClearedOnTheWay: 0, RocksFirst: 30),
        };
        // The two rocks in the way are the two that have to go first: head straight for it.
        Assert.Equal(0, LadderPlan.Next(rocks, out int goal, out _));
        Assert.Equal(0, goal);
    }

    [Fact]
    public void Plan_IgnoresRocksOutOfReach()
    {
        var rocks = new List<RockOption>
        {
            new(Cost: float.PositiveInfinity, Work: 1f, ClearedOnTheWay: 0, RocksFirst: 0),
            new(Cost: 6f, Work: 1f, ClearedOnTheWay: 0, RocksFirst: 0),
        };
        Assert.Equal(1, LadderPlan.Next(rocks, out _, out _));
        Assert.Equal(-1, LadderPlan.Next(new List<RockOption> { rocks[0] }, out _, out _));
        Assert.Equal(-1, LadderPlan.Next(new List<RockOption>(), out _, out _));
    }

    /*********
    ** Rules
    *********/
    [Fact]
    public void Health_within_two_of_the_worst_hits_counts_as_low_whatever_the_share()
    {
        // 45 of 100 is under no percentage here, but two hits of 25 would be the end.
        var limits = new DescentLimits { EatHealthPercent = 30, LeaveHealthPercent = 10 };
        Assert.Equal(Verdict.Go, Judge(Fine with { Health = 45 }, limits));
        Assert.Equal(Verdict.Eat, Judge(Fine with { Health = 45, WorstHit = 25 }, limits));
        // Not at full health, however hard things hit.
        Assert.Equal(Verdict.Go, Judge(Fine with { Health = 100, WorstHit = 80 }, limits));
    }

    [Fact]
    public void With_nothing_to_eat_it_leaves_before_one_more_bad_hit_would_end_it()
    {
        // 13 of 40 is over 30%, but a hit of 14 has already landed and there's no food.
        var hungry = Fine with { MaxHealth = 40, Health = 13, FoodForHealth = false, WorstHit = 14 };
        Assert.Equal(Verdict.Leave, Judge(hungry));
        Assert.Equal(LeaveReason.LowHealth, Why(hungry));
        Assert.Equal(Verdict.Go, Judge(hungry with { WorstHit = 0 }));
        // Already leaving (the rule switched off): it isn't told to leave again.
        Assert.Equal(Verdict.Go, Judge(hungry, new DescentLimits { LeaveHealthPercent = 0 }));
    }

    private static readonly Vitals Fine = new(Health: 100, MaxHealth: 100, Energy: 200f, Time: 1200, Floor: 12, PackFull: false, FoodForHealth: true, FoodForEnergy: true, SecondsWithoutWayDown: 0);

    private static Verdict Judge(Vitals now, DescentLimits? limits = null) => DescentRules.Judge(now, limits ?? new DescentLimits(), out _);

    private static LeaveReason Why(Vitals now, DescentLimits? limits = null)
    {
        DescentRules.Judge(now, limits ?? new DescentLimits(), out LeaveReason reason);
        return reason;
    }

    [Fact]
    public void Healthy_CarriesOn() => Assert.Equal(Verdict.Go, Judge(Fine));

    [Fact]
    public void LowHealth_EatsIfItCan_OtherwiseLeavesOnceItsLowEnough()
    {
        Assert.Equal(Verdict.Eat, Judge(Fine with { Health = 49 }));
        // Nothing to eat: between the two marks it carries on, under the lower one it leaves.
        Assert.Equal(Verdict.Go, Judge(Fine with { Health = 40, FoodForHealth = false }));
        Assert.Equal(Verdict.Leave, Judge(Fine with { Health = 29, FoodForHealth = false }));
        Assert.Equal(LeaveReason.LowHealth, Why(Fine with { Health = 29, FoodForHealth = false }));
        // Eating switched off counts as nothing to eat.
        Assert.Equal(Verdict.Leave, Judge(Fine with { Health = 29 }, new DescentLimits { EatFood = false }));
    }

    [Fact]
    public void LowEnergy_EatsIfItCan_OtherwiseLeavesOnceItsLowEnough()
    {
        Assert.Equal(Verdict.Eat, Judge(Fine with { Energy = 29f }));
        Assert.Equal(Verdict.Go, Judge(Fine with { Energy = 20f, FoodForEnergy = false }));
        Assert.Equal(LeaveReason.NoEnergy, Why(Fine with { Energy = 14f, FoodForEnergy = false }));
    }

    [Fact]
    public void Late_Full_OrNoWayDown_Leaves()
    {
        Assert.Equal(LeaveReason.Late, Why(Fine with { Time = 2400 }));
        Assert.Equal(Verdict.Go, Judge(Fine with { Time = 2400 }, new DescentLimits { LeaveByTime = 0 }));
        Assert.Equal(LeaveReason.PackFull, Why(Fine with { PackFull = true }));
        Assert.Equal(Verdict.Go, Judge(Fine with { PackFull = true }, new DescentLimits { LeaveWhenFull = false }));
        Assert.Equal(LeaveReason.NoWayDown, Why(Fine with { SecondsWithoutWayDown = 60 }));
    }

    [Fact]
    public void TheFloorAskedFor_OrTheBottom_Stops()
    {
        Assert.Equal(Verdict.Arrived, Judge(Fine with { Floor = 40 }, new DescentLimits { StopAtFloor = 40 }));
        Assert.Equal(Verdict.Go, Judge(Fine with { Floor = 39 }, new DescentLimits { StopAtFloor = 40 }));
        Assert.Equal(Verdict.Arrived, Judge(Fine with { Floor = 120 }, new DescentLimits { Bottom = 120 }));
        // Being hurt comes before having arrived.
        Assert.Equal(Verdict.Eat, Judge(Fine with { Floor = 40, Health = 10 }, new DescentLimits { StopAtFloor = 40 }));
    }

    [Fact]
    public void Food_IsTheCheapestThatHelps_UnderTheCap()
    {
        var foods = new List<Food>
        {
            new(Slot: 3, Price: 500, Health: 90, Energy: 200),
            new(Slot: 5, Price: 20, Health: 11, Energy: 25),
            new(Slot: 7, Price: 20, Health: 30, Energy: 60),
            new(Slot: 9, Price: 5, Health: 0, Energy: 13),
        };
        Assert.Equal(2, DescentRules.PickFood(foods, forHealth: true, forEnergy: false, priceCap: 300));   // same price, restores more
        Assert.Equal(3, DescentRules.PickFood(foods, forHealth: false, forEnergy: true, priceCap: 300));  // cheapest with energy
        Assert.Equal(0, DescentRules.PickFood(new List<Food> { foods[0] }, true, false, priceCap: 500));
        Assert.Equal(-1, DescentRules.PickFood(new List<Food> { foods[0] }, true, false, priceCap: 300)); // too dear
        Assert.Equal(-1, DescentRules.PickFood(new List<Food> { foods[3] }, true, false, priceCap: 300)); // no health in it
    }

    [Fact]
    public void In_a_tight_spot_the_food_that_restores_the_most_is_picked()
    {
        var foods = new List<Food>
        {
            new(Slot: 0, Price: 20, Health: 20, Energy: 45),
            new(Slot: 1, Price: 110, Health: 50, Energy: 113),
            new(Slot: 2, Price: 150, Health: 50, Energy: 113),
            new(Slot: 3, Price: 900, Health: 200, Energy: 400),
        };
        Assert.Equal(0, DescentRules.PickFood(foods, forHealth: true, forEnergy: false, priceCap: 300));
        Assert.Equal(1, DescentRules.PickFood(foods, forHealth: true, forEnergy: false, priceCap: 300, most: true));
        Assert.Equal(3, DescentRules.PickFood(foods, forHealth: true, forEnergy: false, priceCap: 1000, most: true));
        Assert.Equal(-1, DescentRules.PickFood(foods, forHealth: true, forEnergy: false, priceCap: 10, most: true));
    }
}
