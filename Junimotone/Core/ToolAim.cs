using System;

namespace Junimotone.Core;

/// <summary>Where to aim a tool that takes hold of what's under it (the milk pail, the shears). No game types, so it can be tested on its own.</summary>
public static class ToolAim
{
    private const float Tile = 64f;

    /// <summary>How near the farmer's own middle the game takes no notice of where a tool is aimed (pixels, across and up or down).</summary>
    private const float TooNear = 32f;

    /// <summary>
    /// The spot to aim at: the middle of the thing, or as near to it as is of any use. The game takes a spot on the farmer's own
    /// tile, or right beside it, for "straight ahead", and swings a tile past an animal that stands where the farmer does.
    /// The tool takes hold within half a tile round the spot, so from just outside that it still has the animal.
    /// </summary>
    /// <param name="thing">What the tool has to touch.</param>
    /// <param name="tileX">The farmer's tile.</param>
    /// <param name="middle">The middle of the farmer's box, in pixels.</param>
    public static Vec At(Box thing, int tileX, int tileY, Vec middle)
    {
        float left = tileX * Tile, top = tileY * Tile;
        // (No further than the tiles round the farmer: that's as far as a click counts.)
        var best = new Vec(Math.Clamp(thing.Center.X, left - Tile, left + 2 * Tile - 1), Math.Clamp(thing.Center.Y, top - Tile, top + 2 * Tile - 1));
        if (Counts(best, tileX, tileY, middle))
            return best;
        Vec wanted = best;
        float nearest = float.PositiveInfinity;
        foreach (Vec spot in new[]
        {
            wanted with { X = MathF.Floor(Math.Min(left - 1, middle.X - TooNear)) },
            wanted with { X = MathF.Ceiling(Math.Max(left + Tile, middle.X + TooNear)) },
            wanted with { Y = MathF.Floor(Math.Min(top - 1, middle.Y - TooNear)) },
            wanted with { Y = MathF.Ceiling(Math.Max(top + Tile, middle.Y + TooNear)) },
        })
        {
            float off = (spot - thing.Center).Length;
            if (off < nearest)
                (best, nearest) = (spot, off);
        }
        return best;
    }

    /// <summary>Whether the game goes by where a tool is aimed for this spot. (It has to be on the farmer's tile or one next to it as well.)</summary>
    public static bool Counts(Vec spot, int tileX, int tileY, Vec middle) =>
        (MathF.Floor(spot.X / Tile) != tileX || MathF.Floor(spot.Y / Tile) != tileY)
        && (Math.Abs(spot.X - middle.X) >= TooNear || Math.Abs(spot.Y - middle.Y) >= TooNear);
}
