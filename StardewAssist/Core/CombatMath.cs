using System;
using System.Collections.Generic;

namespace StardewAssist.Core;

/// <summary>A 2D vector in game pixels (y grows downward). Velocities are pixels per tick (1/60 s).</summary>
public readonly record struct Vec(float X, float Y)
{
    public static Vec operator +(Vec a, Vec b) => new(a.X + b.X, a.Y + b.Y);
    public static Vec operator -(Vec a, Vec b) => new(a.X - b.X, a.Y - b.Y);
    public static Vec operator *(Vec a, float k) => new(a.X * k, a.Y * k);

    public float Length => MathF.Sqrt(X * X + Y * Y);

    public static float Dot(Vec a, Vec b) => a.X * b.X + a.Y * b.Y;

    public Vec Normalized()
    {
        float length = Length;
        return length < 1e-6f ? default : new Vec(X / length, Y / length);
    }
}

/// <summary>An axis-aligned box in game pixels, overlapping the way XNA's <c>Rectangle.Intersects</c> does.</summary>
public readonly record struct Box(float X, float Y, float W, float H)
{
    public Vec Center => new(X + W / 2f, Y + H / 2f);

    public Box Offset(Vec d) => new(X + d.X, Y + d.Y, W, H);

    public Box Inflate(float margin) => new(X - margin, Y - margin, W + 2 * margin, H + 2 * margin);

    public bool Intersects(Box o) => o.X < X + W && X < o.X + o.W && o.Y < Y + H && Y < o.Y + o.H;
}

/// <summary>
/// Something to hit, as the combat assist sees it: where its hitbox is and how it's moving. A monster's
/// speed is a guess (it may stop or turn); a shot is <paramref name="Steady"/>: it keeps exactly that speed.
/// </summary>
public readonly record struct Target(Box Box, Vec Velocity, bool Steady = false);

/// <summary>Geometry for the combat assist. No game types, so it can be tested on its own.</summary>
public static class CombatMath
{
    /// <summary>
    /// The earliest time (in ticks, from 0 to <paramref name="horizon"/>) at which two boxes moving at
    /// constant velocity overlap, or null if they don't within the horizon. 0 means they overlap now.
    /// </summary>
    public static float? TimeToContact(Box a, Vec aVelocity, Box b, Vec bVelocity, float horizon)
    {
        Vec relative = bVelocity - aVelocity;
        if (!OverlapInterval(b.X - a.X, relative.X, -b.W, a.W, out float x0, out float x1))
            return null;
        if (!OverlapInterval(b.Y - a.Y, relative.Y, -b.H, a.H, out float y0, out float y1))
            return null;

        // They overlap while both axes overlap: from max(x0, y0) until min(x1, y1).
        float start = Math.Max(0f, Math.Max(x0, y0));
        float overlapEnd = Math.Min(x1, y1);
        return start <= horizon && start < overlapEnd ? start : null;
    }

    /// <summary>Times t where lo &lt; p + v·t &lt; hi (an open interval).</summary>
    private static bool OverlapInterval(float p, float v, float lo, float hi, out float t0, out float t1)
    {
        if (MathF.Abs(v) < 1e-6f)
        {
            t0 = float.NegativeInfinity;
            t1 = float.PositiveInfinity;
            return p > lo && p < hi;
        }
        float a = (lo - p) / v;
        float b = (hi - p) / v;
        t0 = Math.Min(a, b);
        t1 = Math.Max(a, b);
        return true;
    }

    /// <summary>
    /// Where to aim a shot fired from <paramref name="origin"/> at <paramref name="shotSpeed"/> so it meets a
    /// target moving at constant velocity. If the target can't be caught, aims at where it is now.
    /// </summary>
    public static Vec Intercept(Vec origin, Vec target, Vec targetVelocity, float shotSpeed, out float time)
    {
        Vec d = target - origin;
        float a = Vec.Dot(targetVelocity, targetVelocity) - shotSpeed * shotSpeed;
        float b = 2f * Vec.Dot(d, targetVelocity);
        float c = Vec.Dot(d, d);

        float t = -1f;
        if (MathF.Abs(a) < 1e-6f)
        {
            if (MathF.Abs(b) > 1e-6f)
                t = -c / b;
        }
        else
        {
            float disc = b * b - 4f * a * c;
            if (disc >= 0f)
            {
                float sq = MathF.Sqrt(disc);
                float t1 = (-b - sq) / (2f * a);
                float t2 = (-b + sq) / (2f * a);
                t = (t1 > 0f && (t1 < t2 || t2 <= 0f)) ? t1 : t2;
            }
        }

        if (t <= 0f)
        {
            time = d.Length / Math.Max(1e-3f, shotSpeed);
            return target;
        }
        time = t;
        return target + targetVelocity * t;
    }

    /// <summary>Angle between two directions, in degrees (0-180).</summary>
    public static float AngleBetween(Vec a, Vec b)
    {
        float la = a.Length, lb = b.Length;
        if (la < 1e-6f || lb < 1e-6f)
            return 180f;
        float cos = Math.Clamp(Vec.Dot(a, b) / (la * lb), -1f, 1f);
        return MathF.Acos(cos) * (180f / MathF.PI);
    }

    /// <summary>
    /// Pick the slingshot target: the one closest to where the player is aiming, within
    /// <paramref name="maxAngle"/> degrees and <paramref name="range"/> pixels. Returns -1 if none.
    /// </summary>
    public static int PickAimTarget(Vec origin, Vec aimDirection, IReadOnlyList<Target> targets, float range, float maxAngle)
    {
        int best = -1;
        float bestScore = float.MaxValue;
        for (int i = 0; i < targets.Count; i++)
        {
            Vec toTarget = targets[i].Box.Center - origin;
            float distance = toTarget.Length;
            if (distance > range)
                continue;
            float angle = AngleBetween(aimDirection, toTarget);
            if (angle > maxAngle)
                continue;
            // Mostly "closest to the aim line", with a nudge toward nearer monsters.
            float score = angle + distance / 64f * 2f;
            if (score < bestScore)
            {
                bestScore = score;
                best = i;
            }
        }
        return best;
    }
}
