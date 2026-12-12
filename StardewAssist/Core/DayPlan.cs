using System;
using System.Collections.Generic;

namespace StardewAssist.Core;

/// <summary>One entry of a villager's schedule: at this time they set off for a place.</summary>
/// <param name="Time">When they set off, as the game writes times (630 = 6:30, 1340 = 1:40 pm).</param>
/// <param name="Target">The place they walk to (the game's own name for it).</param>
/// <param name="Steps">How many tiles the walk is.</param>
public readonly record struct Leg(int Time, string Target, int Steps);

/// <summary>Where a villager should be by their schedule.</summary>
/// <param name="Place">The place they're in, or the one they last left.</param>
/// <param name="Heading">Where they're walking to, if they're on the way; otherwise null.</param>
public readonly record struct Whereabout(string Place, string? Heading);

/// <summary>
/// Works out where a villager should be from their schedule for the day, for when the game doesn't say
/// (a co-op farmhand is only told about the area they're in). No game types, so it can be tested on its own.
/// </summary>
public static class DayPlan
{
    /// <summary>
    /// How many tiles a villager walks in ten minutes on the clock: two pixels a tick for the seven
    /// seconds that ten minutes take.
    /// </summary>
    public const float StepsPerTenMinutes = 2f * 60f * 7f / 64f;

    /// <summary>Where a villager is at a time of day, going by their schedule.</summary>
    /// <param name="legs">The day's schedule, in any order.</param>
    /// <param name="home">Where they start the day.</param>
    /// <param name="now">The time on the clock.</param>
    public static Whereabout At(IReadOnlyList<Leg> legs, string home, int now)
    {
        // The last walk that has started, and where they were before it.
        int current = -1;
        for (int i = 0; i < legs.Count; i++)
        {
            if (legs[i].Time <= now && (current < 0 || legs[i].Time > legs[current].Time))
                current = i;
        }
        if (current < 0)
            return new Whereabout(home, null);

        string before = home;
        int beforeTime = int.MinValue;
        for (int i = 0; i < legs.Count; i++)
        {
            if (legs[i].Time < legs[current].Time && legs[i].Time > beforeTime)
            {
                beforeTime = legs[i].Time;
                before = legs[i].Target;
            }
        }

        Leg leg = legs[current];
        int arrives = Minutes(leg.Time) + WalkMinutes(leg.Steps);
        if (Minutes(now) >= arrives || leg.Target == before)
            return new Whereabout(leg.Target, null);
        return new Whereabout(before, leg.Target);
    }

    /// <summary>How long a walk takes on the clock, in minutes.</summary>
    public static int WalkMinutes(int steps) => (int)MathF.Ceiling(Math.Max(0, steps) / StepsPerTenMinutes * 10f);

    /// <summary>Minutes since midnight for a time as the game writes it (1340 is 13 hours 40).</summary>
    public static int Minutes(int time) => time / 100 * 60 + time % 100;
}
