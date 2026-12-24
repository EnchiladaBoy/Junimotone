using System;
using System.Collections.Generic;
using System.Linq;

namespace Junimotone.Core;

/// <summary>
/// Which rows of a list are on screen, when the rows differ in height and only whole ones are shown.
/// Rows are counted from 0; the list scrolls a row at a time and never past its end.
/// </summary>
internal sealed class RowWindow
{
    private int[] heights = Array.Empty<int>();
    private int room;

    /// <summary>The first row showing.</summary>
    public int Top { get; private set; }

    /// <summary>The first row showing when it's scrolled all the way down.</summary>
    public int LastTop { get; private set; }

    /// <summary>How many rows are showing (at least one, if there are any).</summary>
    public int Shown { get; private set; }

    /// <summary>Whether everything is showing at once.</summary>
    public bool Fits => LastTop == 0;

    /// <summary>Change the rows or the room there is for them. It stays where it was scrolled to, as far as that still exists.</summary>
    public void Set(IEnumerable<int> rowHeights, int height)
    {
        heights = rowHeights.ToArray();
        room = height;
        int used = 0;
        LastTop = Math.Max(0, heights.Length - 1);
        for (int i = heights.Length - 1; i >= 0 && (used += heights[i]) <= room; i--)
            LastTop = i;
        MoveTo(Top);
    }

    /// <summary>Show the list from this row on (or as near to that as its end allows). Returns whether it moved.</summary>
    public bool MoveTo(int top)
    {
        int before = Top;
        Top = Math.Clamp(top, 0, LastTop);
        Shown = 0;
        int used = 0;
        for (int i = Top; i < heights.Length && (used += heights[i]) <= room; i++)
            Shown++;
        Shown = Math.Max(Shown, Math.Min(1, heights.Length));
        return Top != before;
    }

    /// <summary>Scroll as little as it takes to have this row on screen. Returns whether it moved.</summary>
    public bool Reveal(int row)
    {
        if (heights.Length == 0)
            return false;
        row = Math.Clamp(row, 0, heights.Length - 1);
        if (row < Top)
            return MoveTo(row);
        int before = Top;
        while (row >= Top + Shown && Top < LastTop)
            MoveTo(Top + 1);
        return Top != before;
    }

    public bool Shows(int row) => row >= Top && row < Top + Shown;

    /// <summary>How far down it's scrolled, from 0 to 1.</summary>
    public float Share => LastTop == 0 ? 0f : (float)Top / LastTop;

    /// <summary>Scroll to a share of the way down, from 0 to 1. Returns whether it moved.</summary>
    public bool MoveToShare(float share) => MoveTo((int)Math.Round(Math.Clamp(share, 0f, 1f) * LastTop));
}
