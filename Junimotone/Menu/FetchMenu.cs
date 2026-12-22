using System;
using System.Collections.Generic;
using Junimotone.Core;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.Menus;

namespace Junimotone.Menu;

/// <summary>What the player said to being asked about the chests.</summary>
internal enum FetchAnswer
{
    /// <summary>Nothing yet.</summary>
    None,

    /// <summary>Fetch what's ticked, then start.</summary>
    Take,

    /// <summary>Leave the chests alone, and start.</summary>
    Without,

    /// <summary>Don't start.</summary>
    Cancel,
}

/// <summary>
/// The question before anything is taken out of a chest: a line for each thing the farm work could use,
/// with a tick box and how many it would take, and a button for yes and one for no. Closing it any other
/// way (Esc, the close button) starts nothing. Works with a mouse, the keyboard and a controller.
/// </summary>
internal sealed class FetchMenu : IClickableMenu
{
    private const string Title = "Fetch these from your chests?";
    private const string Hint = "Only what's ticked is taken.";
    private const int MenuWidth = 840;
    private const int Pad = 40;
    private const int Head = 132;
    private const int Foot = 124;
    private const int RowHeight = 64;
    private const int MostRows = 7;
    private const int TakeId = 1000;
    private const int WithoutId = 1001;
    private const int CloseId = 1002;

    /// <summary>The lines that are showing, and the buttons. (Public: the game finds them for the controller.)</summary>
    public readonly List<ClickableComponent> slots = new();
    public ClickableComponent takeButton = null!;
    public ClickableComponent withoutButton = null!;

    private readonly FetchList list;
    private readonly IReadOnlyDictionary<string, Item> items;
    private int first;
    private int shown;

    public FetchAnswer Answer { get; private set; }

    /// <param name="list">What's on offer; the ticks are changed in it.</param>
    /// <param name="items">An item to draw for each line, by its ID.</param>
    public FetchMenu(FetchList list, IReadOnlyDictionary<string, Item> items)
        : base(0, 0, MenuWidth, Head + RowHeight + Foot, showUpperRightCloseButton: true)
    {
        this.list = list;
        this.items = items;
        Layout();
        if (Game1.options.SnappyMenus)
            snapToDefaultClickableComponent();
    }

    /// <summary>What's on offer.</summary>
    public FetchList List => list;

    private void Layout()
    {
        int room = (Game1.uiViewport.Height - 64 - Head - Foot) / RowHeight;
        shown = Math.Min(list.Rows.Count, Math.Clamp(room, 2, MostRows));
        first = Math.Clamp(first, 0, list.Rows.Count - shown);
        width = Math.Min(MenuWidth, Game1.uiViewport.Width - 32);
        height = Head + shown * RowHeight + Foot;
        xPositionOnScreen = (Game1.uiViewport.Width - width) / 2;
        yPositionOnScreen = Math.Max(0, (Game1.uiViewport.Height - height) / 2);
        initializeUpperRightCloseButton();
        upperRightCloseButton.myID = CloseId;
        upperRightCloseButton.downNeighborID = 0;
        upperRightCloseButton.leftNeighborID = 0;

        slots.Clear();
        for (int i = 0; i < shown; i++)
        {
            slots.Add(new ClickableComponent(new Rectangle(xPositionOnScreen + Pad, yPositionOnScreen + Head + i * RowHeight, width - Pad * 2, RowHeight), i.ToString())
            {
                myID = i,
                // (At either end the list may have more to show: see customSnapBehavior.)
                upNeighborID = i > 0 ? i - 1 : ClickableComponent.CUSTOM_SNAP_BEHAVIOR,
                downNeighborID = i < shown - 1 ? i + 1 : ClickableComponent.CUSTOM_SNAP_BEHAVIOR,
                rightNeighborID = CloseId,
            });
        }

        int takeWidth = ButtonWidth("Fetch and start"), withoutWidth = ButtonWidth("Start without");
        int y = yPositionOnScreen + height - 100;
        int x = xPositionOnScreen + (width - takeWidth - withoutWidth - 24) / 2;
        takeButton = new ClickableComponent(new Rectangle(x, y, takeWidth, 64), "Fetch and start")
        {
            myID = TakeId, rightNeighborID = WithoutId, upNeighborID = shown - 1,
        };
        withoutButton = new ClickableComponent(new Rectangle(x + takeWidth + 24, y, withoutWidth, 64), "Start without")
        {
            myID = WithoutId, leftNeighborID = TakeId, upNeighborID = shown - 1,
        };
        populateClickableComponentList();
    }

    private static int ButtonWidth(string label) => (int)Game1.smallFont.MeasureString(label).X + 56;

    public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds)
    {
        Layout();
        if (Game1.options.SnappyMenus)
            snapToDefaultClickableComponent();
    }

    /*********
    ** Answering
    *********/
    private void Say(FetchAnswer answer)
    {
        if (answer == FetchAnswer.Take && !list.TakesAnything)
        {
            Game1.playSound("cancel");
            return;
        }
        Answer = answer;
        exitThisMenu();
    }

    protected override void cleanupBeforeExit()
    {
        if (Answer == FetchAnswer.None)
            Answer = FetchAnswer.Cancel;
        base.cleanupBeforeExit();
    }

    private void Toggle(int index)
    {
        if (index < 0 || index >= list.Rows.Count)
            return;
        list.Rows[index].Ticked = !list.Rows[index].Ticked;
        list.Recount();
        Game1.playSound("drumkit6");
    }

    private void Scroll(int by)
    {
        int next = Math.Clamp(first + by, 0, list.Rows.Count - shown);
        if (next == first)
            return;
        first = next;
        Game1.playSound("shiny4");
    }

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        if (upperRightCloseButton is not null && upperRightCloseButton.containsPoint(x, y))
        {
            exitThisMenu();
            return;
        }
        if (takeButton.containsPoint(x, y))
            Say(FetchAnswer.Take);
        else if (withoutButton.containsPoint(x, y))
            Say(FetchAnswer.Without);
        else
        {
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].containsPoint(x, y))
                {
                    Toggle(first + i);
                    break;
                }
            }
        }
    }

    public override void receiveScrollWheelAction(int direction) => Scroll(direction > 0 ? -1 : 1);

    public override void receiveKeyPress(Keys key)
    {
        if (key == Keys.Enter)
            Say(FetchAnswer.Take);
        else
            base.receiveKeyPress(key);   // (Esc and the menu key close it, and the movement keys move a controller's pointer.)
    }

    public override void snapToDefaultClickableComponent()
    {
        currentlySnappedComponent = getComponentWithID(TakeId);
        snapCursorToCurrentSnappedComponent();
    }

    protected override void customSnapBehavior(int direction, int oldRegion, int oldID)
    {
        if (direction == Game1.down && oldID == shown - 1)
        {
            if (first + shown < list.Rows.Count)
                Scroll(1);
            else
                currentlySnappedComponent = takeButton;
        }
        else if (direction == Game1.up && oldID == 0)
        {
            if (first > 0)
                Scroll(-1);
            else
                currentlySnappedComponent = upperRightCloseButton;
        }
        snapCursorToCurrentSnappedComponent();
    }

    /*********
    ** Drawing
    *********/
    public override void draw(SpriteBatch b)
    {
        if (!Game1.options.showClearBackgrounds)
            b.Draw(Game1.fadeToBlackRect, Game1.graphics.GraphicsDevice.Viewport.Bounds, Color.Black * 0.4f);
        drawTextureBox(b, xPositionOnScreen, yPositionOnScreen, width, height, Color.White);

        SpriteText.drawString(b, Title, xPositionOnScreen + Pad, yPositionOnScreen + 32);
        b.DrawString(Game1.smallFont, Hint, new Vector2(xPositionOnScreen + Pad, yPositionOnScreen + 88), Game1.textColor * 0.7f);
        if (list.Rows.Count > shown)
        {
            string more = $"{first + 1} to {first + shown} of {list.Rows.Count}";
            Vector2 size = Game1.smallFont.MeasureString(more);
            b.DrawString(Game1.smallFont, more, new Vector2(xPositionOnScreen + width - Pad - size.X, yPositionOnScreen + 88), Game1.textColor * 0.7f);
        }

        for (int i = 0; i < shown; i++)
            DrawRow(b, list.Rows[first + i], slots[i].bounds);
        DrawButton(b, takeButton, list.TakesAnything);
        DrawButton(b, withoutButton, true);

        base.draw(b);
        drawMouse(b);
    }

    private void DrawRow(SpriteBatch b, FetchRow row, Rectangle at)
    {
        if (at.Contains(Game1.getMouseX(ui_scale: true), Game1.getMouseY(ui_scale: true)))
            b.Draw(Game1.staminaRect, at, Color.Wheat * 0.5f);
        float strength = row.Ticked ? 1f : 0.55f;
        b.Draw(Game1.mouseCursors, new Vector2(at.X + 8, at.Y + 14), row.Ticked ? OptionsCheckbox.sourceRectChecked : OptionsCheckbox.sourceRectUnchecked, Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, 0.4f);
        if (items.TryGetValue(row.Id, out Item? item))
            item.drawInMenu(b, new Vector2(at.X + 56, at.Y), 0.75f, 1f, 0.9f, StackDrawType.Hide);

        string much = row.NoSlot ? "no room in your backpack" : row.Kind == FetchKind.Tool ? (row.Take > 0 ? "1" : "") : $"{row.Take} of {row.Available}";
        Vector2 muchSize = Game1.smallFont.MeasureString(much);
        b.DrawString(Game1.smallFont, much, new Vector2(at.Right - 12 - muchSize.X, at.Y + 18), Game1.textColor * strength);

        int textX = at.X + 128, room = (int)(at.Right - 12 - muchSize.X) - 16 - textX;
        string note = row.Late ? "may not ripen in time" : "";
        Utility.drawTextWithShadow(b, Fit(row.Name, room), Game1.smallFont, new Vector2(textX, at.Y + (note.Length > 0 ? 4 : 18)), Game1.textColor * strength);
        if (note.Length > 0)
            b.DrawString(Game1.smallFont, Fit(note, room), new Vector2(textX, at.Y + 32), Color.Firebrick * 0.85f);
    }

    private static void DrawButton(SpriteBatch b, ClickableComponent button, bool on)
    {
        Rectangle at = button.bounds;
        bool hover = on && at.Contains(Game1.getMouseX(ui_scale: true), Game1.getMouseY(ui_scale: true));
        drawTextureBox(b, Game1.mouseCursors, new Rectangle(432, 439, 9, 9), at.X, at.Y, at.Width, at.Height, (hover ? Color.Wheat : Color.White) * (on ? 1f : 0.5f), 4f, drawShadow: false);
        Vector2 size = Game1.smallFont.MeasureString(button.name);
        Utility.drawTextWithShadow(b, button.name, Game1.smallFont, new Vector2(at.X + (at.Width - size.X) / 2f, at.Y + (at.Height - size.Y) / 2f + 2f), Game1.textColor * (on ? 1f : 0.5f));
    }

    /// <summary>Cut text to a width, with "..." when it doesn't fit.</summary>
    private static string Fit(string text, int room)
    {
        if (Game1.smallFont.MeasureString(text).X <= room)
            return text;
        while (text.Length > 1 && Game1.smallFont.MeasureString(text + "...").X > room)
            text = text.Substring(0, text.Length - 1);
        return text + "...";
    }
}
