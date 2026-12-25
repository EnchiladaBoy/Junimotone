using System;

namespace Junimotone.Core;

/// <summary>What the way-home safeguard should do now.</summary>
public enum HomeCall
{
    /// <summary>There's time yet.</summary>
    Wait,

    /// <summary>It's time: say so, and set off after the notice.</summary>
    Go,

    /// <summary>It's past time: set off at once.</summary>
    GoNow,
}

/// <summary>
/// When to set off for home so as to be there before 2am, when the farmer passes out. No game types.
/// Everything is counted in ticks (60 a second), which is what both walking and the clock go by.
/// </summary>
public static class HomeRules
{
    /// <summary>When the farmer passes out, as the game writes the time.</summary>
    public const int PassOut = 2600;

    /// <summary>
    /// How long ten minutes on the clock last. The game adds 16 (whole) milliseconds a tick and moves the
    /// clock once they're past 7,000. In a few places (the Skull Cavern, alone) it runs slower; never faster.
    /// </summary>
    public const int TenMinutes = 438;

    /// <summary>How long the farmer gets between being told and setting off.</summary>
    public const int Notice = 300;

    /// <summary>How much further home can get during the notice, for a farmer who goes on walking the wrong way (ticks of the trip, its allowance included; and a tile, home being counted in whole ones).</summary>
    public const int Astray = (Notice + 13) * (100 + WalkAllowance) / 100;

    /// <summary>What's added to the walk for villagers in the way, turns taken wide and gates (percent).</summary>
    public const int WalkAllowance = 15;

    /// <summary>What's added on a mine floor, where monsters see to it that no walk goes as planned (percent), and at the least (ticks).</summary>
    public const int MineAllowance = 100;
    public const int MineLeast = 900;

    /// <summary>The way out of a mine floor when it isn't known yet (ticks).</summary>
    public const int MineUnknown = 1800;

    /// <summary>The clock's time as minutes since midnight (2600 is 26 hours).</summary>
    public static int Minutes(int time) => time / 100 * 60 + time % 100;

    /// <summary>How many ticks are left until 2am.</summary>
    /// <param name="intoTen">How many ticks of the ten minutes showing on the clock have gone by.</param>
    public static float TicksLeft(int time, float intoTen) =>
        Math.Max(0f, (Minutes(PassOut) - Minutes(time)) / 10f * TenMinutes - Math.Clamp(intoTen, 0f, TenMinutes));

    /// <summary>Ticks as minutes on the clock, rounded up: how long something takes is never made to look shorter.</summary>
    public static int ToMinutes(float ticks) => float.IsFinite(ticks) ? (int)MathF.Ceiling(ticks * 10f / TenMinutes) : int.MaxValue;

    /// <summary>The walk with its allowance, in ticks.</summary>
    /// <param name="walk">The shortest way home there is.</param>
    /// <param name="mine">The way out of the mine floor before that, or null when not in the mines (infinity = not known).</param>
    public static float Trip(float walk, float? mine = null)
    {
        float trip = walk * (100 + WalkAllowance) / 100f;
        if (mine is float floor)
            trip += float.IsFinite(floor) ? Math.Max(MineLeast, floor * (100 + MineAllowance) / 100f) : MineUnknown;
        return trip;
    }

    /// <summary>Whether it's time to go.</summary>
    /// <param name="left">Ticks until 2am.</param>
    /// <param name="trip">Ticks the trip takes, allowance included.</param>
    /// <param name="spareMinutes">Minutes on the clock the player wants to have left once home.</param>
    /// <param name="moving">Whether the farmer is on the move: that goes on during the notice, and may well lead away from home.</param>
    public static HomeCall Judge(float left, float trip, int spareMinutes, bool moving = false)
    {
        float need = trip + spareMinutes * TenMinutes / 10f;
        if (left > need + Notice + (moving ? Astray : 0))
            return HomeCall.Wait;
        // Under the notice, the walk itself would be eating into the time to spare: the notice only when it's there to give.
        return left > need ? HomeCall.Go : HomeCall.GoNow;
    }

    /// <summary>How much of the notice is left, in ticks: what's left of its five seconds, or less if home has got so much further away meanwhile that it would come out of the time to spare. Zero = go.</summary>
    /// <param name="given">How long ago the farmer was told.</param>
    public static int NoticeLeft(int given, float left, float trip, int spareMinutes) =>
        (int)Math.Clamp(left - trip - spareMinutes * TenMinutes / 10f, 0f, Math.Max(0, Notice - given));

    /// <summary>Whether walking would be too late, so that a warp totem is worth using up. (The player's spare time isn't counted: it's for this.)</summary>
    public static bool TooLateOnFoot(float left, float trip) => !(trip < left);

    /// <summary>How long one tile takes to walk, in ticks.</summary>
    /// <param name="speed">The farmer's speed: 5 running, 2 walking, and what food, boots and books add.</param>
    public static float TileTicks(float speed) => 64f / Math.Max(1f, speed * 0.066f * 16f);
}
