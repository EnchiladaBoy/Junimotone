using System;
using System.Collections.Generic;

namespace StardewAssist.Core;

/// <summary>
/// Which movement keys to hold to walk a route of tiles. It only picks keys (one of eight directions); the
/// game does the walking and stops you at walls. No game types, so it can be tested on its own.
/// </summary>
public static class Walk
{
    public const int Tile = 64;

    /// <summary>How close (pixels) to the middle of the tile counts as standing on it, across the way you're heading.</summary>
    public const float Slack = 4f;

    /// <summary>Room kept between the player and solid tiles when cutting across open ground, in pixels.</summary>
    private const float Margin = 4f;

    /// <summary>How many tiles ahead on the route to look for a straight line to walk.</summary>
    private const int LookAhead = 8;

    /// <summary>The pixel in the middle of a tile.</summary>
    public static Vec Centre(int x, int y) => new(x * Tile + Tile / 2f, y * Tile + Tile / 2f);

    /// <summary>The tile a pixel is in.</summary>
    public static (int X, int Y) TileOf(Vec point) => ((int)MathF.Floor(point.X / Tile), (int)MathF.Floor(point.Y / Tile));

    /// <summary>
    /// The keys to hold this tick to follow a route, as (-1, 0 or 1) across and down. (0, 0) means the end
    /// of the walkable part has been reached, or nothing can be done from here.
    /// </summary>
    /// <param name="player">The player's hitbox.</param>
    /// <param name="path">The route, tile by tile, starting where the player was when it was made.</param>
    /// <param name="index">How far along the route the player has got. Updated.</param>
    /// <param name="last">The last tile of the route to walk onto (later tiles need something done first).</param>
    /// <param name="solid">Whether a tile can't be walked on.</param>
    /// <param name="offRoute">Set when the player is no longer on the route, so a new one is needed.</param>
    public static (int X, int Y) Follow(Box player, IReadOnlyList<(int X, int Y)> path, ref int index, int last, Func<int, int, bool> solid, out bool offRoute)
    {
        offRoute = false;
        last = Math.Min(last, path.Count - 1);
        if (path.Count == 0 || last < 0)
            return (0, 0);

        // Where on the route is the player now? Look a little either side of the last known place.
        (int X, int Y) here = TileOf(player.Center);
        int found = -1;
        for (int i = Math.Min(path.Count - 1, index + LookAhead); i >= Math.Max(0, index - 1); i--)
        {
            if (path[i] == here)
            {
                found = i;
                break;
            }
        }
        if (found < 0)
        {
            offRoute = true;
            return (0, 0);
        }
        index = found;

        if (index >= last)
        {
            // On the last tile: settle in the middle of it, so there's room to turn and work.
            return Keys(player.Center, Centre(path[last].X, path[last].Y), Slack, quantize: false);
        }

        // The furthest tile ahead that can be walked to in a straight line.
        int end = Math.Min(last, index + LookAhead);
        for (int i = end; i > index + 1; i--)
        {
            Vec goal = Centre(path[i].X, path[i].Y);
            if (PathClear(player, goal, solid, Margin))
                return Keys(player.Center, goal, Slack, quantize: true);
        }

        // Otherwise the next tile. Holding both keys lets the game slide you into line with a gap.
        return Keys(player.Center, Centre(path[index + 1].X, path[index + 1].Y), Slack, quantize: false);
    }

    /// <summary>The keys that take a point toward another: none on an axis that's within <paramref name="slack"/>.</summary>
    /// <param name="quantize">Pick the one of the eight directions nearest the true bearing, rather than holding a key for any difference.</param>
    public static (int X, int Y) Keys(Vec from, Vec to, float slack, bool quantize)
    {
        float dx = to.X - from.X, dy = to.Y - from.Y;
        float ax = MathF.Abs(dx), ay = MathF.Abs(dy);
        int x = ax > slack ? Math.Sign(dx) : 0;
        int y = ay > slack ? Math.Sign(dy) : 0;
        if (quantize && x != 0 && y != 0)
        {
            // tan(67.5°): beyond that the bearing is nearer a straight line than a diagonal.
            if (ax > 2.4142f * ay)
                y = 0;
            else if (ay > 2.4142f * ax)
                x = 0;
        }
        return (x, y);
    }

    /// <summary>Whether a hitbox can go in a straight line to a spot (given as where its centre ends up) over walkable ground.</summary>
    public static bool PathClear(Box player, Vec goalCentre, Func<int, int, bool> solid, float margin)
    {
        Vec delta = goalCentre - player.Center;
        int steps = Math.Max(1, (int)MathF.Ceiling(delta.Length / 16f));
        Box wide = player.Inflate(margin);
        for (int i = 1; i <= steps; i++)
        {
            if (Blocked(wide.Offset(delta * ((float)i / steps)), solid))
                return false;
        }
        return true;
    }

    /// <summary>Whether a hitbox overlaps any tile that can't be walked on.</summary>
    public static bool Blocked(Box box, Func<int, int, bool> solid)
    {
        int x0 = (int)MathF.Floor(box.X / Tile);
        int y0 = (int)MathF.Floor(box.Y / Tile);
        int x1 = (int)MathF.Floor((box.X + box.W - 0.01f) / Tile);
        int y1 = (int)MathF.Floor((box.Y + box.H - 0.01f) / Tile);
        for (int y = y0; y <= y1; y++)
        {
            for (int x = x0; x <= x1; x++)
            {
                if (solid(x, y))
                    return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Move a hitbox the way held keys move the farmer: each axis on its own, stopping at solid tiles, and
    /// slower along each axis when going diagonally. For tests and for looking ahead.
    /// </summary>
    public static Box Step(Box box, (int X, int Y) keys, float speed, Func<int, int, bool> solid)
    {
        float step = speed * (keys.X != 0 && keys.Y != 0 ? 0.7071f : 1f);
        if (keys.X != 0)
        {
            Box next = box.Offset(new Vec(keys.X * step, 0f));
            if (!Blocked(next, solid))
                box = next;
        }
        if (keys.Y != 0)
        {
            Box next = box.Offset(new Vec(0f, keys.Y * step));
            if (!Blocked(next, solid))
                box = next;
        }
        return box;
    }

    /// <summary>The way to face (0 up, 1 right, 2 down, 3 left) to look from one tile at the tile straight beside it.</summary>
    public static int Facing(int fromX, int fromY, int toX, int toY)
    {
        int dx = toX - fromX, dy = toY - fromY;
        if (Math.Abs(dx) > Math.Abs(dy))
            return dx > 0 ? 1 : 3;
        return dy > 0 ? 2 : 0;
    }
}
