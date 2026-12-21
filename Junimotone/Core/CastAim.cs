using System;

namespace Junimotone.Core;

/// <summary>
/// A cast: which way to face (0 up, 1 right, 2 down, 3 left), the power to let go at (0 to 1),
/// and how good the water is where it lands (0 = it doesn't land in water).
/// </summary>
public readonly record struct CastChoice(int Direction, float Power, int Score);

/// <summary>
/// Where to cast from a standing spot. The landing spots come from the game's own formula
/// (<c>FishingRod.tickUpdate</c>); how good each spot is comes from the caller, so this needs no game code.
/// </summary>
public static class CastAim
{
    /// <summary>How much the power meter moves per tick (0.001 per millisecond, 16 ms per tick).</summary>
    public const float PowerPerTick = 0.016f;

    /// <summary>Extra cast distance in tiles for a Fishing level (<c>FishingRod.getAddedDistance</c>).</summary>
    public static int AddedDistance(int fishingLevel) =>
        fishingLevel >= 15 ? 4 : fishingLevel >= 8 ? 3 : fishingLevel >= 4 ? 2 : fishingLevel >= 1 ? 1 : 0;

    /// <summary>Where the bobber lands, in pixels, for a cast in this direction at this power.</summary>
    /// <param name="standing">The player's standing pixel.</param>
    public static Vec Landing(Vec standing, int direction, float power, int addedDistance)
    {
        if (direction is 1 or 3)
        {
            float distance = MathF.Max(128f, power * (addedDistance + 4) * 64f) - 8f;
            return new Vec(standing.X + (direction == 3 ? -distance : distance), standing.Y);
        }
        else
        {
            float distance = MathF.Max(128f, power * (addedDistance + 3) * 64f);
            return new Vec(standing.X, standing.Y + (direction == 0 ? -distance : distance));
        }
    }

    /// <summary>
    /// The power to cast at in one direction: full power if that lands in water at least as good as anything
    /// nearer, otherwise the power that reaches the best water in line. A score of 0 (and full power) means
    /// no cast in this direction lands in water.
    /// </summary>
    /// <param name="score">How good a landing pixel is: 0 if it isn't fishable water, higher is better.</param>
    public static CastChoice BestPower(Vec standing, int direction, int addedDistance, Func<Vec, int> score)
    {
        float best = 1f;
        int bestScore = 0;
        for (int i = 100; i >= 1; i--) // from the top, so equally good water goes to the longer cast
        {
            float power = i / 100f;
            // The meter moves in steps, so the cast lands a few pixels either side of the plan: both must be good.
            int here = Math.Min(
                score(Landing(standing, direction, MathF.Min(1f, power + PowerPerTick / 2f), addedDistance)),
                score(Landing(standing, direction, power - PowerPerTick / 2f, addedDistance)));
            if (here > bestScore)
            {
                bestScore = here;
                best = power;
            }
        }
        return new CastChoice(direction, best, bestScore);
    }

    /// <summary>
    /// The way to face, and the power for it: whichever of the four directions reaches the best water.
    /// The way you're already facing wins a tie; after that, a quarter turn beats turning right round.
    /// </summary>
    public static CastChoice BestDirection(Vec standing, int facing, int addedDistance, Func<Vec, int> score)
    {
        CastChoice best = BestPower(standing, facing, addedDistance, score);
        foreach (int turn in QuarterTurnsFirst)
        {
            CastChoice other = BestPower(standing, ((facing + turn) % 4 + 4) % 4, addedDistance, score);
            if (other.Score > best.Score)
                best = other;
        }
        return best;
    }

    /// <summary>
    /// The quickest cast in one direction that lands in water: the lowest power that does, since the meter
    /// has less far to climb and the bobber less far to fly. For when only the number of fish counts and
    /// not how good the water is (the Festival of Ice's contest). A score of 0 (and full power) means no
    /// cast in this direction lands in water.
    /// </summary>
    /// <param name="score">0 if a landing pixel isn't fishable water, anything higher if it is.</param>
    public static CastChoice QuickestPower(Vec standing, int direction, int addedDistance, Func<Vec, int> score)
    {
        for (int i = 0; i <= 100; i++)
        {
            float power = i / 100f;
            // (As in BestPower: the meter moves in steps, so both sides of the plan have to land in water.)
            int here = Math.Min(
                score(Landing(standing, direction, MathF.Min(1f, power + PowerPerTick / 2f), addedDistance)),
                score(Landing(standing, direction, MathF.Max(0f, power - PowerPerTick / 2f), addedDistance)));
            if (here > 0)
                return new CastChoice(direction, power, here);
        }
        return new CastChoice(direction, 1f, 0);
    }

    /// <summary>
    /// The way to face for the quickest cast that lands in water, and its power. The way you're already
    /// facing wins a tie; after that, a quarter turn beats turning right round.
    /// </summary>
    public static CastChoice QuickestDirection(Vec standing, int facing, int addedDistance, Func<Vec, int> score)
    {
        CastChoice best = QuickestPower(standing, facing, addedDistance, score);
        foreach (int turn in QuarterTurnsFirst)
        {
            CastChoice other = QuickestPower(standing, ((facing + turn) % 4 + 4) % 4, addedDistance, score);
            if (other.Score > 0 && (best.Score == 0 || other.Power < best.Power))
                best = other;
        }
        return best;
    }

    private static readonly int[] QuarterTurnsFirst = { 1, 3, 2 };
}
