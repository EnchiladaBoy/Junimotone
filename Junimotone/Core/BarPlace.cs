using System;

namespace Junimotone.Core;

/// <summary>
/// Where a bar at the top of the screen goes: in the middle, clear of the clock in the corner, and under the
/// toolbar while that's up there. (The game moves its toolbar to the top when the farmer is in the lower part of
/// the screen, as they are at the south edge of a map.) No game types.
/// </summary>
public static class BarPlace
{
    /// <summary>How far from the top edge a bar is.</summary>
    public const int Top = 12;

    /// <summary>What's left free between the toolbar and a bar under it.</summary>
    public const int Gap = 8;

    /// <summary>How much of the right side the clock and the money take up.</summary>
    public const int Clock = 316;

    /// <summary>The bar's left edge: in the middle, or as near it as the clock leaves room for.</summary>
    public static int Left(int screenWidth, int width) => Math.Max(8, Math.Min((screenWidth - width) / 2, screenWidth - Clock - width));

    /// <summary>The bar's top edge: at the top of the screen, or under the toolbar if it would lie over that.</summary>
    /// <param name="left">The bar's left edge.</param>
    /// <param name="width">The bar's width.</param>
    /// <param name="height">The bar's height.</param>
    /// <param name="tools">The toolbar's edges.</param>
    public static int Down(int left, int width, int height, (int Left, int Top, int Right, int Bottom) tools)
    {
        bool over = left < tools.Right && left + width > tools.Left && Top < tools.Bottom + Gap && Top + height > tools.Top;
        // (With the toolbar at the bottom of a very low screen there's nowhere better than the top.)
        return over && tools.Top <= Top ? tools.Bottom + Gap : Top;
    }
}
