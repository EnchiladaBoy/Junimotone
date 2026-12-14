using Junimotone.Core;
using Xunit;

namespace Tests;

/// <summary>When the mine descent may turn the toolbar to another row of the backpack.</summary>
public class HandRulesTests
{
    private static readonly object Pickaxe = new(), Sword = new(), Salad = new();

    /// <summary>
    /// Play out requests the way the descent makes them: each tick one part asks for one item, and the
    /// toolbar is turned if the rules allow. Returns how often it turned.
    /// </summary>
    private static int Turns(HandRules rules, int ticks, System.Func<int, (object Item, HandUse Use)> ask)
    {
        object? front = null;
        int turns = 0;
        for (int tick = 0; tick < ticks; tick++)
        {
            (object item, HandUse use) = ask(tick);
            if (ReferenceEquals(front, item) || !rules.MayTurn(item, use, tick))
                continue;
            rules.Turned(item, use, tick);
            front = item;
            turns++;
        }
        return turns;
    }

    [Fact]
    public void The_first_turn_is_always_allowed()
    {
        var rules = new HandRules();
        Assert.True(rules.MayTurn(Pickaxe, HandUse.Work, 0));
    }

    [Fact]
    public void Having_the_weapon_ready_is_never_worth_a_turn()
    {
        var rules = new HandRules();
        Assert.False(rules.MayTurn(Sword, HandUse.Ready, 0));
        rules.Turned(Pickaxe, HandUse.Work, 0);
        rules.Used(Pickaxe);
        Assert.False(rules.MayTurn(Sword, HandUse.Ready, 1000));
    }

    [Fact]
    public void A_turn_for_one_item_stands_until_its_used_or_time_has_passed()
    {
        var rules = new HandRules();
        rules.Turned(Sword, HandUse.Work, 100);
        Assert.False(rules.MayTurn(Pickaxe, HandUse.Work, 101));
        Assert.False(rules.MayTurn(Pickaxe, HandUse.Work, 100 + HandRules.Dwell - 1));
        Assert.True(rules.MayTurn(Pickaxe, HandUse.Work, 100 + HandRules.Dwell));

        rules.Used(Sword);
        Assert.True(rules.MayTurn(Pickaxe, HandUse.Work, 101));
    }

    [Fact]
    public void Something_more_pressing_turns_it_at_once()
    {
        var rules = new HandRules();
        rules.Turned(Pickaxe, HandUse.Work, 100);
        Assert.True(rules.MayTurn(Sword, HandUse.Fight, 101));
        rules.Turned(Sword, HandUse.Fight, 101);
        // ...and the rock then waits for the fight.
        Assert.False(rules.MayTurn(Pickaxe, HandUse.Work, 102));
        Assert.True(rules.MayTurn(Salad, HandUse.UrgentMeal, 102));
        Assert.False(rules.MayTurn(Salad, HandUse.Meal, 102));
    }

    [Fact]
    public void Carrying_on_turning_toward_the_same_item_is_always_allowed()
    {
        var rules = new HandRules();
        rules.Turned(Salad, HandUse.Meal, 10);
        Assert.True(rules.MayTurn(Salad, HandUse.Meal, 11));
    }

    [Fact]
    public void Using_another_item_doesnt_release_a_turn()
    {
        var rules = new HandRules();
        rules.Turned(Sword, HandUse.Fight, 10);
        rules.Used(Pickaxe);
        Assert.False(rules.MayTurn(Pickaxe, HandUse.Work, 11));
    }

    [Fact]
    public void Two_parts_taking_turns_asking_cant_turn_it_back_and_forth()
    {
        // The loop this was written for: a rock to break and a monster that's a fight one tick and not the next.
        var rules = new HandRules();
        int turns = Turns(rules, 600, tick => tick % 2 == 0 ? (Pickaxe, HandUse.Work) : (Sword, HandUse.Fight));
        // The fight wins and keeps the toolbar; the rock gets it back at most once per dwell, and the fight takes it again.
        Assert.InRange(turns, 1, 2 * (600 / HandRules.Dwell) + 2);

        // Two requests of the same weight: one turn per dwell at most.
        rules = new HandRules();
        turns = Turns(rules, 600, tick => tick % 2 == 0 ? (Pickaxe, HandUse.Work) : (Sword, HandUse.Work));
        Assert.InRange(turns, 1, 600 / HandRules.Dwell + 1);
    }

    [Fact]
    public void With_the_rules_off_every_request_turns_it()
    {
        var rules = new HandRules();
        HandRules.Arbitrate = false;
        try
        {
            Assert.Equal(600, Turns(rules, 600, tick => tick % 2 == 0 ? (Pickaxe, HandUse.Work) : (Sword, HandUse.Ready)));
        }
        finally
        {
            HandRules.Arbitrate = true;
        }
    }
}
