using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Junimotone.Farming;
using Junimotone.Mining;
using Junimotone.People;
using Junimotone.Walking;
using StardewValley;
using StardewValley.Menus;

namespace Junimotone.Menu;

/// <summary>One line of the People tab: a face, a name, where they are, and a button that walks the farmer to them.</summary>
internal sealed class PeopleRow : OptionsElement
{
    private const int FaceX = 24;
    private const int NameX = 96;
    private const int PlaceX = 300;
    private const int GoWidth = 76;

    private readonly Person person;
    private readonly int slotWidth;
    private readonly Action? close;

    /// <param name="close">Closes the menu (the walk starts once it's shut), or null where there's no walking to be done.</param>
    public PeopleRow(Person person, int slotWidth, Action? close = null)
        : base(person.Name, 0, 0, slotWidth, 72, Rows.CustomOption)
    {
        this.person = person;
        this.slotWidth = slotWidth;
        this.close = close;
        GoBounds = new Rectangle(slotWidth - GoWidth - 20, 10, GoWidth, 52);
        // Someone who's away, or whose place can't be told, can't be walked to.
        CanGo = close is not null && (person.Player is not null || person.Npc is not null) && person.Place is not ("Away" or "Can't tell");
    }

    /// <summary>Who this line is about (the name shown).</summary>
    public string PersonName => person.Name;

    /// <summary>Where the Go button is on the line.</summary>
    public Rectangle GoBounds { get; }

    /// <summary>Whether this person can be walked to.</summary>
    public bool CanGo { get; }

    public override void receiveLeftClick(int x, int y)
    {
        // With a mouse, the button; with a controller (which presses the line as a whole), the line.
        if (!CanGo || !(GoBounds.Contains(x, y) || Game1.options.gamepadControls))
            return;
        Game1.playSound("smallSelect");
        close!();
        MinePilot.Instance?.Stop("Mine descent stopped");
        FarmPilot.Instance?.Stop("Farming stopped");
        WalkPilot.Instance?.Start(person);
    }

    public override void draw(SpriteBatch b, int slotX, int slotY, IClickableMenu? context = null)
    {
        DrawFace(b, slotX + FaceX, slotY);

        var nameAt = new Vector2(slotX + NameX, slotY + 22);
        Utility.drawTextWithShadow(b, Fit(person.Name, PlaceX - NameX - 12), Game1.smallFont, nameAt, Game1.textColor, 1f, 0.1f);

        int room = slotWidth - PlaceX - 24 - (close is null ? 0 : GoWidth + 16);
        bool twoLines = person.Detail.Length > 0;
        Utility.drawTextWithShadow(b, Fit(person.Place, room), Game1.smallFont, new Vector2(slotX + PlaceX, slotY + (twoLines ? 6 : 22)), Game1.textColor, 1f, 0.1f);
        if (twoLines)
            b.DrawString(Game1.smallFont, Fit(person.Detail, room), new Vector2(slotX + PlaceX, slotY + 38), Game1.textColor * 0.6f, 0f, Vector2.Zero, 1f, SpriteEffects.None, 0.1f);

        if (close is null)
            return;
        var button = new Rectangle(slotX + GoBounds.X, slotY + GoBounds.Y, GoBounds.Width, GoBounds.Height);
        bool hover = CanGo && button.Contains(Game1.getMouseX(ui_scale: true), Game1.getMouseY(ui_scale: true));
        // (The menu draws its rows sorted by depth, front over back: the button's face goes under its label.)
        IClickableMenu.drawTextureBox(b, Game1.mouseCursors, new Rectangle(432, 439, 9, 9), button.X, button.Y, button.Width, button.Height,
            (hover ? Color.Wheat : Color.White) * (CanGo ? 1f : 0.4f), 4f, drawShadow: false, draw_layer: 0.05f);
        Vector2 size = Game1.smallFont.MeasureString("Go");
        Utility.drawTextWithShadow(b, "Go", Game1.smallFont, new Vector2(button.X + (button.Width - size.X) / 2f, button.Y + (button.Height - size.Y) / 2f + 2f),
            Game1.textColor * (CanGo ? 1f : 0.4f), 1f, 0.1f);
    }

    private void DrawFace(SpriteBatch b, int x, int y)
    {
        try
        {
            if (person.Player is Farmer farmer)
            {
                farmer.FarmerRenderer.drawMiniPortrat(b, new Vector2(x - 8, y + 4), 0.1f, 4f, 2, farmer);
                return;
            }
            if (person.Npc?.Sprite?.Texture is Texture2D sheet)
                b.Draw(sheet, new Vector2(x, y), person.Npc.getMugShotSourceRect(), Color.White, 0f, Vector2.Zero, 3f, SpriteEffects.None, 0.1f);
        }
        catch (Exception)
        {
            // A face that can't be drawn isn't worth losing the list over.
        }
    }

    /// <summary>Cut text to a width, with "..." when it doesn't fit.</summary>
    private static string Fit(string text, int width)
    {
        if (Game1.smallFont.MeasureString(text).X <= width)
            return text;
        while (text.Length > 1 && Game1.smallFont.MeasureString(text + "...").X > width)
            text = text.Substring(0, text.Length - 1);
        return text + "...";
    }
}
