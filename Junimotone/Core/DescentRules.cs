using System;
using System.Collections.Generic;

namespace Junimotone.Core;

/// <summary>What the descent should do about the player's condition.</summary>
public enum Verdict
{
    /// <summary>Carry on.</summary>
    Go,

    /// <summary>Eat something first.</summary>
    Eat,

    /// <summary>Climb out of the mine.</summary>
    Leave,

    /// <summary>The floor asked for has been reached: stop here.</summary>
    Arrived,
}

/// <summary>Why the descent is leaving the mine.</summary>
public enum LeaveReason
{
    None,
    LowHealth,
    NoEnergy,
    Late,
    PackFull,
    NoWayDown,

    /// <summary>Meal after meal with a monster on the player: damage is coming faster than food mends it.</summary>
    Overwhelmed,

    /// <summary>The way-home safeguard says it's time.</summary>
    Home,

    /// <summary>An errand goes on somewhere else.</summary>
    Errand,
}

/// <summary>The limits the player set for a descent.</summary>
public sealed class DescentLimits
{
    /// <summary>Stop on reaching this floor (0 = no floor set).</summary>
    public int StopAtFloor;

    /// <summary>The deepest floor there is here (120 in the Mines; 0 = no bottom).</summary>
    public int Bottom;

    /// <summary>Whether food may be eaten.</summary>
    public bool EatFood = true;

    /// <summary>Eat when health is under this share of full, in percent.</summary>
    public int EatHealthPercent = 50;

    /// <summary>Eat when energy is under this.</summary>
    public int EatEnergy = 30;

    /// <summary>Leave when health is under this share of full and there's nothing to eat, in percent.</summary>
    public int LeaveHealthPercent = 30;

    /// <summary>Leave when energy is under this and there's nothing to eat.</summary>
    public int LeaveEnergy = 15;

    /// <summary>Leave once the clock reaches this (the game's 24-hour number, 2400 = midnight; 0 = never).</summary>
    public int LeaveByTime = 2400;

    /// <summary>Leave when nothing more of what's collected goes in the backpack.</summary>
    public bool LeaveWhenFull = true;

    /// <summary>Leave after this many seconds on a floor with no way down in sight.</summary>
    public int NoWayDownSeconds = 60;
}

/// <summary>The player's condition, as far as the rules care.</summary>
/// <param name="Health">Health now.</param>
/// <param name="MaxHealth">Full health.</param>
/// <param name="Energy">Energy now.</param>
/// <param name="Time">The game clock (600 to 2600).</param>
/// <param name="Floor">The floor the player is on.</param>
/// <param name="PackFull">The backpack has no empty slot, and no stack that what's collected here would go on.</param>
/// <param name="FoodForHealth">There's food allowed to be eaten that restores health.</param>
/// <param name="FoodForEnergy">There's food allowed to be eaten that restores energy.</param>
/// <param name="SecondsWithoutWayDown">How long this floor has had no ladder and nothing to do about it.</param>
/// <param name="WorstHit">The most health one hit has taken on this descent (0 = not hit yet).</param>
public readonly record struct Vitals(int Health, int MaxHealth, float Energy, int Time, int Floor, bool PackFull, bool FoodForHealth, bool FoodForEnergy, int SecondsWithoutWayDown, int WorstHit = 0);

/// <summary>Something in the backpack that could be eaten.</summary>
/// <param name="Slot">Where it is in the backpack.</param>
/// <param name="Price">What one sells for.</param>
/// <param name="Health">Health one restores.</param>
/// <param name="Energy">Energy one restores.</param>
public readonly record struct Food(int Slot, int Price, int Health, int Energy);

/// <summary>When a descent eats, leaves or stops. No game types, so it can be tested on its own.</summary>
public static class DescentRules
{
    public static Verdict Judge(in Vitals now, DescentLimits limits, out LeaveReason reason)
    {
        reason = LeaveReason.None;
        int max = Math.Max(1, now.MaxHealth);
        // Two more hits like the worst one so far would be the end: that's low, whatever the percentages say.
        bool lowHealth = now.Health * 100 < limits.EatHealthPercent * max || (now.Health < max && now.Health <= now.WorstHit * 2);
        bool lowEnergy = now.Energy < limits.EatEnergy;
        bool mayEat = limits.EatFood;

        // Health first: a full stomach is no use to someone who's been knocked out.
        if (lowHealth && mayEat && now.FoodForHealth)
            return Verdict.Eat;
        if (Dire(now, limits.LeaveHealthPercent))
        {
            reason = LeaveReason.LowHealth;
            return Verdict.Leave;
        }
        if (lowEnergy && mayEat && now.FoodForEnergy)
            return Verdict.Eat;
        if (now.Energy < limits.LeaveEnergy)
        {
            reason = LeaveReason.NoEnergy;
            return Verdict.Leave;
        }
        if (limits.LeaveByTime > 0 && now.Time >= limits.LeaveByTime)
        {
            reason = LeaveReason.Late;
            return Verdict.Leave;
        }
        if (limits.LeaveWhenFull && now.PackFull)
        {
            reason = LeaveReason.PackFull;
            return Verdict.Leave;
        }
        if (limits.NoWayDownSeconds > 0 && now.SecondsWithoutWayDown >= limits.NoWayDownSeconds)
        {
            reason = LeaveReason.NoWayDown;
            return Verdict.Leave;
        }
        if ((limits.StopAtFloor > 0 && now.Floor >= limits.StopAtFloor) || (limits.Bottom > 0 && now.Floor >= limits.Bottom))
            return Verdict.Arrived;
        return Verdict.Go;
    }

    /// <summary>
    /// Whether health is low enough to leave over: under the set share of full, or so low that a hit and a
    /// half like the worst one so far would be the end. A share of 0 switches the whole rule off.
    /// </summary>
    public static bool Dire(in Vitals now, int leaveHealthPercent)
    {
        if (leaveHealthPercent <= 0)
            return false;
        int max = Math.Max(1, now.MaxHealth);
        return now.Health * 100 < leaveHealthPercent * max || (now.Health < max && now.Health * 2 <= now.WorstHit * 3);
    }

    /// <summary>
    /// The food to eat: the cheapest that restores what's short and costs no more than the cap. Between two
    /// at the same price, the one that restores more. Returns the index in <paramref name="foods"/>, or -1.
    /// </summary>
    public static int PickFood(IReadOnlyList<Food> foods, bool forHealth, bool forEnergy, int priceCap, bool most = false)
    {
        int pick = -1;
        if (most)
        {
            // In a tight spot: the one that restores the most (the cheaper of two that restore the same).
            for (int i = 0; i < foods.Count; i++)
            {
                Food food = foods[i];
                if (food.Price > priceCap || Restores(food, forHealth) <= 0)
                    continue;
                if (pick < 0 || Restores(food, forHealth) > Restores(foods[pick], forHealth)
                    || (Restores(food, forHealth) == Restores(foods[pick], forHealth) && food.Price < foods[pick].Price))
                    pick = i;
            }
            return pick;
        }
        for (int i = 0; i < foods.Count; i++)
        {
            Food food = foods[i];
            if (food.Price > priceCap)
                continue;
            if ((forHealth && food.Health <= 0) || (forEnergy && !forHealth && food.Energy <= 0))
                continue;
            if (!forHealth && !forEnergy && food.Health <= 0 && food.Energy <= 0)
                continue;
            if (pick < 0 || food.Price < foods[pick].Price
                || (food.Price == foods[pick].Price && Restores(food, forHealth) > Restores(foods[pick], forHealth)))
                pick = i;
        }
        return pick;
    }

    private static int Restores(Food food, bool forHealth) => forHealth ? food.Health : food.Energy;
}
