using System;
using System.Collections.Generic;

namespace Junimotone.Core;

/// <summary>One entry of a villager's schedule: at this time they set off for a place.</summary>
/// <param name="Time">When they set off, as the game writes times (630 = 6:30, 1340 = 1:40 pm).</param>
/// <param name="Target">The place they walk to (the game's own name for it).</param>
/// <param name="Steps">How many tiles the walk is.</param>
/// <param name="X">The tile they end up on there, or -1 if that isn't known.</param>
public readonly record struct Leg(int Time, string Target, int Steps, int X = -1, int Y = -1);

/// <summary>Where a villager is for a while.</summary>
/// <param name="Place">The place they're in, or on their way to.</param>
/// <param name="X">The tile they stand on, or -1 if that isn't known.</param>
/// <param name="Until">When they leave that tile again, as the game writes times, or 0 if they stay for the day.</param>
public readonly record struct Stay(string Place, int X, int Y, int Until);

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

    /// <summary>Where a villager stays from a time of day on: the end of the last walk they've set off on by then. Null if they haven't been anywhere yet.</summary>
    public static Stay? StayAt(IReadOnlyList<Leg> legs, int time)
    {
        Leg? last = null;
        foreach (Leg leg in legs)
        {
            if (leg.Time <= time && (last is null || leg.Time > last.Value.Time))
                last = leg;
        }
        return last is Leg at ? new Stay(at.Target, at.X, at.Y, LeavesAt(legs, at.Target, at.X, at.Y, time)) : null;
    }

    /// <summary>When a villager next leaves a tile after a time of day, or 0 if not today.</summary>
    public static int LeavesAt(IReadOnlyList<Leg> legs, string place, int x, int y, int time)
    {
        int leaves = 0;
        foreach (Leg leg in legs)
        {
            if (leg.Time > time && (leaves == 0 || leg.Time < leaves) && (leg.Target != place || leg.X != x || leg.Y != y))
                leaves = leg.Time;
        }
        return leaves;
    }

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
