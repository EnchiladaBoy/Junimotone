using System.Linq;
using Junimotone.Core;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Menus;

namespace Junimotone.Menu;

/// <summary>The bar at the top of the screen that says what the mod is doing: where it goes, and the plain one with a line of text.</summary>
internal static class TopBar
{
    private const int Edge = 24;

    /// <summary>Where a bar of this size goes just now.</summary>
    public static Rectangle Place(int width, int height)
    {
        int left = BarPlace.Left(Game1.uiViewport.Width, width);
        return new Rectangle(left, Tools() is { } tools ? BarPlace.Down(left, width, height, (tools.Left, tools.Top, tools.Right, tools.Bottom)) : BarPlace.Top, width, height);
    }

    /// <summary>A bar with one line of text.</summary>
    public static void Draw(SpriteBatch batch, string text)
    {
        SpriteFont font = Game1.smallFont;
        Vector2 size = font.MeasureString(text);
        Rectangle panel = Place((int)size.X + Edge * 2, (int)size.Y + Edge * 2);
        IClickableMenu.drawTextureBox(batch, panel.X, panel.Y, panel.Width, panel.Height, Color.White);
        Utility.drawTextWithShadow(batch, text, font, new Vector2(panel.X + Edge, panel.Y + Edge), Game1.textColor, 1f, 0.1f);
    }

    /// <summary>
    /// The game's toolbar where it was last drawn, or null while there is none (at a festival, in a cutscene). While
    /// a fish is on the hook it's hidden, but the bar stays where it was: it would only jump up and back.
    /// </summary>
    private static Rectangle? Tools()
    {
        if (Game1.eventUp || !Game1.displayHUD || Game1.onScreenMenus.OfType<Toolbar>().FirstOrDefault() is not { } toolbar)
            return null;
        // (The numbers are the game's own, in Toolbar.draw.)
        return new Rectangle(Game1.uiViewport.Width / 2 - 400, toolbar.yPositionOnScreen - 104, 800, 96);
    }
}
