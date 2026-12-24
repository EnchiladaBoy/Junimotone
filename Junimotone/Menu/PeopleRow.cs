using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Junimotone.Farming;
using Junimotone.Mining;
using Junimotone.People;
using Junimotone.Walking;
using StardewValley;

namespace Junimotone.Menu;

/// <summary>One line of the People page: a face, a name, where they are, and a button that walks the farmer to them.</summary>
internal sealed class PeopleRow : MenuRow
{
    private const int TextX = 80;
    private const int GoWidth = 76;
    private const int BesideGap = 16;

    private readonly Person person;
    private readonly Action close;

    /// <param name="close">Closes the menu (the walk starts once it's shut).</param>
    public PeopleRow(Person person, int width, Action close)
        : base(person.Name, width)
    {
        this.person = person;
        this.close = close;
        GoBounds = new Rectangle(width - GoWidth - Edge, 12, GoWidth, 44);
        // Someone who's away, or whose place can't be told, can't be walked to.
        CanGo = (person.Player is not null || person.Npc is not null) && person.Place is not ("Away" or "Can't tell");
        Spots = new[] { GoBounds };
    }

    /// <summary>Who this line is about (the name shown).</summary>
    public string PersonName => person.Name;

    /// <summary>Where the Go button is on the line.</summary>
    public Rectangle GoBounds { get; }

    /// <summary>Whether this person can be walked to.</summary>
    public bool CanGo { get; }

    public override int Height => 68;

    public override IReadOnlyList<Rectangle> Spots { get; }

    public override int LabelRoom => GoBounds.X - 16 - TextX;

    public override void Click(Point at, bool byPad)
    {
        if (!CanGo || !GoBounds.Contains(at))
            return;
        Game1.playSound("smallSelect");
        close();
        MinePilot.Instance?.Stop("Mine descent stopped");
        FarmPilot.Instance?.Stop("Farming stopped");
        WalkPilot.Instance?.Start(person);
    }

    public override (string Title, string Text) About(Point at) => (person.Name, Words);

    /// <summary>The two lines of text: the name, and the place under it. What else is known goes after the place if there's room, or else beside the name.</summary>
    private (string Name, string Beside, string Under) Lines
    {
        get
        {
            string name = Look.Fit(person.Name, LabelRoom), both = $"{person.Place}  ·  {person.Detail}";
            if (person.Detail.Length == 0)
                return (name, "", Look.Fit(person.Place, LabelRoom));
            // (Always in the same spot down the list, for those that are only worked out.)
            if (!person.Estimated && Look.Wide(both) <= LabelRoom)
                return (name, "", both);
            return (name, Look.Fit(person.Detail, LabelRoom - Look.Wide(name) - BesideGap), Look.Fit(person.Place, LabelRoom));
        }
    }

    private string Words => (person.Detail.Length > 0 ? $"{person.Place}. {person.Detail}." : $"{person.Place}.") + "\n\n" + (CanGo
        ? "Go walks you to them, and keeps up if they move on. A door that's shut stops it, and so does Esc."
        : "They can't be walked to right now.");

    public override void Draw(SpriteBatch b, Rectangle at, bool hot)
    {
        DrawFace(b, at.X + 16, at.Y + 4);
        (string name, string beside, string under) = Lines;
        Look.Text(b, name, at.X + TextX, at.Y + 7, Look.Ink);
        Look.Text(b, beside, at.X + TextX + Look.Wide(name) + BesideGap, at.Y + 7, Look.Faint, shadow: false);
        Look.Text(b, under, at.X + TextX, at.Y + 35, Look.Faint, shadow: false);
        Look.Button(b, On(at, GoBounds), "Go", CanGo, Hot(at, GoBounds));
    }

    /// <summary>In the panel: their portrait, and the whole of what the line may have cut short.</summary>
    public override bool DrawAbout(SpriteBatch b, Rectangle panel)
    {
        Texture2D? portrait = null;
        try
        {
            portrait = person.Npc?.Portrait;
        }
        catch (Exception)
        {
            // (Some have none, and the game says so by throwing.)
        }
        if (portrait is null)
            return false;
        int y = Look.Portrait(b, portrait, panel.Center.X, panel.Y, panel.Height >= 480 ? 3 : 2) + 14;
        Look.Bold(b, Look.Fit(person.Name, panel.Width), panel.X, y, Look.Accent);
        Look.Rule(b, panel.X, y + 34, panel.Width);
        Look.Paragraphs(b, Words, panel.X, y + 46, panel.Width, Look.Ink);
        return true;
    }

    private void DrawFace(SpriteBatch b, int x, int y)
    {
        try
        {
            if (person.Player is Farmer farmer)
            {
                farmer.FarmerRenderer.drawMiniPortrat(b, new Vector2(x - 8, y), 0.1f, 4f, 2, farmer);
                return;
            }
            if (person.Npc?.Sprite?.Texture is Texture2D sheet)
            {
                Rectangle head = person.Npc.getMugShotSourceRect();
                head.Height = Math.Min(head.Height, 20);
                b.Draw(sheet, new Vector2(x, y), head, Color.White, 0f, Vector2.Zero, 3f, SpriteEffects.None, 0.1f);
            }
        }
        catch (Exception)
        {
            // A face that can't be drawn isn't worth losing the list over.
        }
    }
}
