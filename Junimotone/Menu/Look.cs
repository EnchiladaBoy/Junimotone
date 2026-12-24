using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Menus;

namespace Junimotone.Menu;

/// <summary>How the mod's menus are drawn: the game's own boxes, buttons, arrows and lettering, put together the same way everywhere.</summary>
internal static class Look
{
    private static readonly Rectangle WindowBox = new(384, 373, 18, 18);
    private static readonly Rectangle PanelBox = new(384, 396, 15, 15);
    private static readonly Rectangle OrangeBox = new(432, 439, 9, 9);
    private static readonly Rectangle CreamBox = new(403, 373, 9, 9);
    private static readonly Rectangle LeftArrow = new(352, 495, 12, 11);
    private static readonly Rectangle RightArrow = new(365, 495, 12, 11);

    private static readonly Dictionary<(string Text, int Width), string[]> Wrapped = new();

    /// <summary>For titles, section names and the values of settings.</summary>
    public static readonly Color Accent = new(110, 36, 16);

    public static Color Ink => Game1.textColor;
    public static Color Faint => Game1.textColor * 0.65f;

    public static SpriteFont Font => Game1.smallFont;

    /// <summary>From one line of small text to the next.</summary>
    public const int LineHeight = 28;

    /// <summary>Where the pointer is, in the menus' own coordinates.</summary>
    public static Point Pointer => new(Game1.getMouseX(ui_scale: true), Game1.getMouseY(ui_scale: true));

    /*********
    ** Text
    *********/
    public static int Wide(string text) => (int)Math.Ceiling(Font.MeasureString(text).X);

    public static void Text(SpriteBatch b, string text, float x, float y, Color color, bool shadow = true)
    {
        var at = new Vector2((int)x, (int)y);
        if (shadow)
            Utility.drawTextWithShadow(b, text, Font, at, color);
        else
            b.DrawString(Font, text, at, color);
    }

    /// <summary>A line of small text with its middle at a height.</summary>
    public static void Line(SpriteBatch b, string text, float x, float middle, Color color, bool shadow = true) => Text(b, text, x, middle - 15, color, shadow);

    /// <summary>Small text, but heavier.</summary>
    public static void Bold(SpriteBatch b, string text, float x, float y, Color color) => Utility.drawBoldText(b, text, Font, new Vector2((int)x, (int)y), color);

    /// <summary>Cut text to a width, with "..." when it doesn't fit.</summary>
    public static string Fit(string text, int width)
    {
        if (Font.MeasureString(text).X <= width)
            return text;
        while (text.Length > 1 && Font.MeasureString(text + "...").X > width)
            text = text.Substring(0, text.Length - 1);
        return text.TrimEnd() + "...";
    }

    /// <summary>The lines of a text at a width. Between paragraphs there's an empty one.</summary>
    public static string[] Wrap(string text, int width)
    {
        if (!Wrapped.TryGetValue((text, width), out string[]? lines))
        {
            if (Wrapped.Count > 400)
                Wrapped.Clear();
            Wrapped[(text, width)] = lines = text.Split('\n').SelectMany(part => part.Length == 0 ? new[] { "" } : Game1.parseText(part, Font, width).Split('\n').Select(line => line.TrimEnd('\r', ' '))).ToArray();
        }
        return lines;
    }

    /// <summary>How tall <see cref="Paragraphs"/> comes out.</summary>
    public static int ParagraphsHeight(string text, int width) => Wrap(text, width).Sum(line => line.Length == 0 ? LineHeight / 2 : LineHeight);

    /// <summary>Text over several lines, with half a line between paragraphs. Returns where it ends.</summary>
    public static int Paragraphs(SpriteBatch b, string text, int x, int y, int width, Color color)
    {
        foreach (string line in Wrap(text, width))
        {
            if (line.Length > 0)
                Text(b, line, x, y, color, shadow: false);
            y += line.Length == 0 ? LineHeight / 2 : LineHeight;
        }
        return y;
    }

    /*********
    ** Boxes
    *********/
    /// <summary>A menu's own frame.</summary>
    public static void Window(SpriteBatch b, Rectangle at) => Box(b, WindowBox, at, Color.White, shadow: true);

    /// <summary>A lighter panel inside one.</summary>
    public static void Panel(SpriteBatch b, Rectangle at) => Box(b, PanelBox, at, Color.White);

    /// <summary>Behind what's chosen in a list.</summary>
    public static void Chosen(SpriteBatch b, Rectangle at) => Box(b, OrangeBox, at, Color.White);

    /// <summary>The game's own frame for a portrait, with the portrait in it, at 2 or 3 times its size. Returns where it ends.</summary>
    public static int Portrait(SpriteBatch b, Texture2D portrait, int middle, int y, int scale)
    {
        int size = 74 * scale, x = middle - size / 2;
        b.Draw(Game1.mouseCursors, new Vector2(x, y), new Rectangle(603, 414, 74, 74), Color.White, 0f, Vector2.Zero, scale, SpriteEffects.None, 0.4f);
        b.Draw(portrait, new Vector2(x + 5 * scale, y + 5 * scale), new Rectangle(0, 0, 64, 64), Color.White, 0f, Vector2.Zero, scale, SpriteEffects.None, 0.5f);
        return y + size;
    }

    /// <summary>The colour behind what's pointed at.</summary>
    public static void Glow(SpriteBatch b, Rectangle at) => b.Draw(Game1.staminaRect, at, Color.Wheat * 0.55f);

    /// <summary>A thin line across.</summary>
    public static void Rule(SpriteBatch b, int x, int y, int width)
    {
        b.Draw(Game1.staminaRect, new Rectangle(x, y, width, 2), Accent * 0.35f);
        b.Draw(Game1.staminaRect, new Rectangle(x, y + 2, width, 2), Color.White * 0.25f);
    }

    private static void Box(SpriteBatch b, Rectangle source, Rectangle at, Color color, bool shadow = false) =>
        IClickableMenu.drawTextureBox(b, Game1.mouseCursors, source, at.X, at.Y, at.Width, at.Height, color, 4f, drawShadow: shadow);

    /*********
    ** Controls
    *********/
    /// <summary>A button. <paramref name="plain"/> is for one that isn't what's chosen, or matters less.</summary>
    public static void Button(SpriteBatch b, Rectangle at, string label, bool on = true, bool hot = false, bool plain = false)
    {
        Box(b, plain ? CreamBox : OrangeBox, at, (hot && on ? Color.Wheat : Color.White) * (on ? 1f : 0.45f));
        label = Fit(label, at.Width - 16);
        Line(b, label, at.X + (at.Width - Wide(label)) / 2, at.Center.Y, Ink * (on ? 1f : 0.45f));
    }

    public static void Tick(SpriteBatch b, Rectangle at, bool ticked, bool on) =>
        b.Draw(Game1.mouseCursors, new Vector2(at.X, at.Y), ticked ? OptionsCheckbox.sourceRectChecked : OptionsCheckbox.sourceRectUnchecked, Color.White * (on ? 1f : 0.4f), 0f, Vector2.Zero, 4f, SpriteEffects.None, 0.4f);

    /// <summary>An arrow to step through choices with (36 by 33).</summary>
    public static void Arrow(SpriteBatch b, Rectangle at, bool right, bool on, bool hot) =>
        b.Draw(Game1.mouseCursors, new Vector2(at.Center.X - 18, at.Center.Y - 16), right ? RightArrow : LeftArrow, (hot && on ? Color.Wheat : Color.White) * (on ? 1f : 0.35f), 0f, Vector2.Zero, 3f, SpriteEffects.None, 0.4f);

    /// <summary>How wide a key's name is in its box.</summary>
    public static int KeyWidth(string key) => Math.Max(48, Wide(key) + 28);

    /// <summary>A key's name in a box like the top of a key.</summary>
    public static void Key(SpriteBatch b, Rectangle at, string key, bool hot = false)
    {
        Box(b, CreamBox, at, hot ? Color.Wheat : Color.White);
        key = Fit(key, at.Width - 12);
        Line(b, key, at.X + (at.Width - Wide(key)) / 2, at.Center.Y, Ink, shadow: false);
    }

    /// <summary>A picture in the middle of a square, as large as fits it in whole pixels.</summary>
    public static void Icon(SpriteBatch b, Rectangle box, Texture2D sheet, Rectangle source, float strength = 1f)
    {
        int scale = Math.Max(1, Math.Min(box.Width / source.Width, box.Height / source.Height));
        b.Draw(sheet, new Vector2(box.Center.X - source.Width * scale / 2, box.Center.Y - source.Height * scale / 2), source, Color.White * strength, 0f, Vector2.Zero, scale, SpriteEffects.None, 0.4f);
    }

    /// <summary>An item's picture, by its ID.</summary>
    public static void Item(SpriteBatch b, Rectangle box, string itemId)
    {
        var data = ItemRegistry.GetDataOrErrorItem(itemId);
        Icon(b, box, data.GetTexture(), data.GetSourceRect());
    }
}
