namespace Junimotone.Core;

/// <summary>The limits the player set for farm chores.</summary>
public sealed class ChoreLimits
{
    /// <summary>Whether food may be eaten.</summary>
    public bool EatFood = true;

    /// <summary>Eat when energy is under this.</summary>
    public int EatEnergy = 30;

    /// <summary>Stop when energy is under this and there's nothing to eat.</summary>
    public int StopEnergy = 15;

    /// <summary>Stop once the clock reaches this (the game's 24-hour number, 2400 = midnight; 0 = never).</summary>
    public int StopByTime = 2400;
}

/// <summary>
/// When farm chores eat or stop. The same rules as a mine descent's (<see cref="DescentRules"/>), less
/// everything about health, floors and ladders: a field has no monsters in it, and being hurt at all ends
/// the chores. No game types, so it can be tested on its own.
/// </summary>
public static class ChoreRules
{
    /// <summary><see cref="Verdict.Go"/>, <see cref="Verdict.Eat"/>, or <see cref="Verdict.Leave"/> (stop) with the reason.</summary>
    /// <param name="energy">Energy now.</param>
    /// <param name="time">The game clock (600 to 2600).</param>
    /// <param name="foodForEnergy">There's food allowed to be eaten that restores energy.</param>
    public static Verdict Judge(float energy, int time, bool foodForEnergy, ChoreLimits limits, out LeaveReason reason)
    {
        var now = new Vitals(Health: 1, MaxHealth: 1, Energy: energy, Time: time, Floor: 0, PackFull: false,
            FoodForHealth: false, FoodForEnergy: foodForEnergy, SecondsWithoutWayDown: 0);
        var descent = new DescentLimits
        {
            StopAtFloor = 0,
            Bottom = 0,
            EatFood = limits.EatFood,
            EatHealthPercent = 0,
            EatEnergy = limits.EatEnergy,
            LeaveHealthPercent = 0,
            LeaveEnergy = limits.StopEnergy,
            LeaveByTime = limits.StopByTime,
            LeaveWhenFull = false,
            NoWayDownSeconds = 0,
        };
        return DescentRules.Judge(now, descent, out reason);
    }
}
