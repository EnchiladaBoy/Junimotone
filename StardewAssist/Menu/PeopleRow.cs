using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewAssist.People;
using StardewValley;
using StardewValley.Menus;

namespace StardewAssist.Menu;

/// <summary>One line of the People tab: a face, a name, and where they are.</summary>
internal sealed class PeopleRow : OptionsElement
{
    private const int FaceX = 24;
    private const int NameX = 96;
    private const int PlaceX = 300;

    private readonly Person person;
    private readonly int slotWidth;

    public PeopleRow(Person person, int slotWidth)
        : base(person.Name, 0, 0, slotWidth, 72, Rows.CustomOption)
    {
        this.person = person;
        this.slotWidth = slotWidth;
    }

    public override void draw(SpriteBatch b, int slotX, int slotY, IClickableMenu? context = null)
    {
        DrawFace(b, slotX + FaceX, slotY);

        var nameAt = new Vector2(slotX + NameX, slotY + 22);
        Utility.drawTextWithShadow(b, Fit(person.Name, PlaceX - NameX - 12), Game1.smallFont, nameAt, Game1.textColor, 1f, 0.1f);

        int room = slotWidth - PlaceX - 24;
        bool twoLines = person.Detail.Length > 0;
        Utility.drawTextWithShadow(b, Fit(person.Place, room), Game1.smallFont, new Vector2(slotX + PlaceX, slotY + (twoLines ? 6 : 22)), Game1.textColor, 1f, 0.1f);
        if (twoLines)
            b.DrawString(Game1.smallFont, Fit(person.Detail, room), new Vector2(slotX + PlaceX, slotY + 38), Game1.textColor * 0.6f, 0f, Vector2.Zero, 1f, SpriteEffects.None, 0.1f);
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
