using System;

namespace Junimotone.Core;

/// <summary>What a step of marking came to.</summary>
public enum GestureKind
{
    /// <summary>Nothing.</summary>
    None,

    /// <summary>A click set the first corner; the next click sets the opposite one.</summary>
    Corner,

    /// <summary>A rectangle was marked.</summary>
    Field,

    /// <summary>A click landed in a field that's already there: it's the one being talked about now.</summary>
    Select,
}

/// <summary>What a step of marking came to, and the rectangle it's about.</summary>
public readonly record struct GestureResult(GestureKind Kind, TileRect Rect = default);

/// <summary>
/// How a rectangle is marked on the ground, as a state machine over three things that can happen:
/// something is pressed with the pointer on a tile, it's let go with the pointer on a tile, or the player
/// backs out. Two ways come out of that:
/// <list type="bullet">
/// <item><b>A drag:</b> pressed on one tile, let go on another. Those two are the corners.</item>
/// <item><b>Two clicks:</b> pressed and let go on the same tile sets a corner; the next click sets the
/// opposite one. Nothing has to be held down while the pointer moves, which a trackpad makes awkward.</item>
/// </list>
/// A click inside a field that's already marked selects that field rather than starting another. No game
/// types here, so the rules can be tested without the game; what counts as "pressed" (a mouse button, a
/// key, a controller button) and where the pointer is are the caller's business.
/// </summary>
public sealed class FieldGesture
{
    /// <summary>Where the pointer was when what's now held went down.</summary>
    public (int X, int Y)? HeldFrom { get; private set; }

    /// <summary>The first corner, set by a click and waiting for the second.</summary>
    public (int X, int Y)? Corner { get; private set; }

    /// <summary>Whether a rectangle is half marked.</summary>
    public bool Busy => HeldFrom is not null || Corner is not null;

    /// <summary>Something was pressed with the pointer on this tile.</summary>
    public void Press(int x, int y) => HeldFrom = (x, y);

    /// <summary>What was pressed has been let go, with the pointer on this tile.</summary>
    /// <param name="fieldAt">The field already marked on a tile, if there is one (to select it); null to select nothing.</param>
    /// <param name="clicks">
    /// Whether letting go on the tile it went down on is a click. A mouse button's is. A key held to stand
    /// in for one (Control, so that nothing need be clicked at all) isn't: tapping it does nothing.
    /// </param>
    public GestureResult Release(int x, int y, Func<int, int, TileRect?>? fieldAt = null, bool clicks = true)
    {
        if (HeldFrom is not (int, int) from)
            return default;
        HeldFrom = null;

        // Let go somewhere else: a drag, whatever came before it.
        if (from != (x, y))
        {
            Corner = null;
            return new GestureResult(GestureKind.Field, TileRect.FromCorners(from.X, from.Y, x, y));
        }
        if (!clicks)
            return default;

        // A click. The second of two finishes the rectangle (on the first one's own tile: a field of one tile).
        if (Corner is (int, int) corner)
        {
            Corner = null;
            return new GestureResult(GestureKind.Field, TileRect.FromCorners(corner.X, corner.Y, x, y));
        }
        if (fieldAt?.Invoke(x, y) is TileRect field)
            return new GestureResult(GestureKind.Select, field);
        Corner = (x, y);
        return new GestureResult(GestureKind.Corner, new TileRect(x, y, 1, 1));
    }

    /// <summary>Back out of a half-marked rectangle. Returns whether there was one.</summary>
    public bool Cancel()
    {
        bool was = Busy;
        HeldFrom = null;
        Corner = null;
        return was;
    }

    /// <summary>The rectangle that would be marked if this step ended with the pointer on this tile, to show while marking.</summary>
    public TileRect? Preview(int x, int y)
    {
        if (HeldFrom is (int, int) from)
        {
            // (Held on the tile it went down on, with a corner waiting: this is the second click being made.)
            if (from == (x, y) && Corner is (int, int) first)
                return TileRect.FromCorners(first.X, first.Y, x, y);
            return TileRect.FromCorners(from.X, from.Y, x, y);
        }
        if (Corner is (int, int) corner)
            return TileRect.FromCorners(corner.X, corner.Y, x, y);
        return null;
    }
}
