using System;
using System.Collections.Generic;

namespace StardewAssist.Core;

/// <summary>
/// One moment of a swing that can hit. The game checks for hits only a few times during a swing: once as
/// each animation frame starts, each time against a different area.
/// </summary>
/// <param name="Tick">How many ticks after the swing starts this check happens.</param>
/// <param name="Area">The area checked, in world pixels.</param>
public readonly record struct SwingFrame(int Tick, Box Area);

/// <summary>When and where a melee swing hits. No game types, so it can be tested on its own.</summary>
public static class SwingMath
{
    /// <summary>The game's time step in milliseconds (it rounds 1/60 s to this).</summary>
    private const double TickMs = 16.6667;

    /// <summary>How long a sword or club swing shows each of its first five frames. The sixth lasts until the swing ends.</summary>
    private static readonly int[] FrameMs = { 55, 45, 25, 25, 25 };

    /// <summary>
    /// The ticks, counted from the tick the swing starts, at which each of the six frames of a sword or club
    /// swing checks for hits. An exhausted farmer swings at half speed.
    /// </summary>
    public static int[] FrameTicks(bool exhausted)
    {
        var ticks = new int[FrameMs.Length + 1];
        // The frame timer already counts during the tick the swing starts in, so the first wait is one tick shorter.
        int tick = -1;
        for (int i = 0; i < FrameMs.Length; i++)
        {
            int ms = FrameMs[i] * (exhausted ? 2 : 1);
            // A frame ends on the first tick its timer is past its length.
            tick += (int)Math.Floor(ms / TickMs) + 1;
            ticks[i + 1] = tick;
        }
        return ticks;
    }

    /// <summary>
    /// How many ticks a sword or club swing holds the farmer before they can act again, counted from the
    /// tick it starts. The sixth frame lasts <paramref name="lastFrameMs"/>, which depends on the weapon's speed.
    /// </summary>
    public static int LockTicks(double lastFrameMs, bool exhausted)
    {
        int[] ticks = FrameTicks(exhausted);
        double ms = lastFrameMs * (exhausted ? 2 : 1);
        // The sixth frame, then a zero-length frame that hands control back.
        return ticks[^1] + (int)Math.Floor(ms / TickMs) + 2;
    }

    /// <summary>
    /// Whether a swing started now is sure to reach this target. That takes one frame whose area the target
    /// is inside both if it stops dead right now and if it keeps going as it is, which also covers it slowing
    /// down. A target that only gets there if it keeps its speed (a lunge that may stop short) doesn't count.
    /// Shots fly steadily, so for them only the keep-going case is checked.
    /// </summary>
    public static bool SureHit(IReadOnlyList<SwingFrame> frames, in Target target) => FirstSureHit(frames, in target) >= 0;

    /// <summary>
    /// The tick (counted from the swing's start) of the first hit check that is sure to reach this target,
    /// or -1 if none is. See <see cref="SureHit"/> for what "sure" means.
    /// </summary>
    /// <param name="notBefore">Ignore checks earlier than this tick (the target can't be hit until then).</param>
    public static int FirstSureHit(IReadOnlyList<SwingFrame> frames, in Target target, int notBefore = 0)
    {
        for (int i = 0; i < frames.Count; i++)
        {
            SwingFrame frame = frames[i];
            if (frame.Tick < notBefore)
                continue;
            // The first check happens as the swing starts. Later ones may come just before or just after
            // the target's move that tick, so allow for one more tick of travel.
            float late = frame.Tick == 0 ? 0f : frame.Tick + 1f;
            float early = target.Steady ? frame.Tick : 0f;
            if (frame.Area.Intersects(target.Box.Offset(target.Velocity * early))
                && frame.Area.Intersects(target.Box.Offset(target.Velocity * late)))
                return frame.Tick;
        }
        return -1;
    }

    /// <summary>
    /// The game's rule for whether a melee hit lands on a walking monster: unless the two are on touching
    /// tiles, the tiles between them (and the monster's own) must be clear along at least one of two stepped
    /// lines. Flying monsters skip this rule.
    /// </summary>
    /// <param name="blocked">Whether a tile stops hits (a solid object or a wall).</param>
    public static bool HasDamageLine(int playerX, int playerY, int monsterX, int monsterY, Func<int, int, bool> blocked)
    {
        if (Math.Abs(playerX - monsterX) + Math.Abs(playerY - monsterY) <= 1)
            return true;
        return LineClear(playerX, playerY, monsterX, monsterY, blocked, horizontalFirst: true)
            || LineClear(playerX, playerY, monsterX, monsterY, blocked, horizontalFirst: false);
    }

    private static bool LineClear(int x, int y, int toX, int toY, Func<int, int, bool> blocked, bool horizontalFirst)
    {
        int dx = toX - x;
        int dy = toY - y;
        while (dx != 0 || dy != 0)
        {
            bool stepX = horizontalFirst ? Math.Abs(dx) >= Math.Abs(dy) : Math.Abs(dy) < Math.Abs(dx);
            if (stepX)
            {
                x += Math.Sign(dx);
                dx -= Math.Sign(dx);
            }
            else
            {
                y += Math.Sign(dy);
                dy -= Math.Sign(dy);
            }
            if (blocked(x, y))
                return false;
        }
        return true;
    }
}
