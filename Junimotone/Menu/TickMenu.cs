using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.Menus;

namespace Junimotone.Menu;

/// <summary>What the player said to being asked about their things.</summary>
internal enum FetchAnswer
{
    /// <summary>Nothing yet.</summary>
    None,

    /// <summary>Use what's ticked, and start.</summary>
    Take,

    /// <summary>Leave all of it alone, and start.</summary>
    Without,

    /// <summary>Don't start.</summary>
    Cancel,
}

/// <summary>
/// A question with a line for each thing it's about, a tick box on every line, and a button for yes and one
/// for no. Closing it any other way (Esc, the close button) starts nothing. Works with a mouse, the keyboard
/// and a controller.
/// </summary>
internal abstract class TickMenu : IClickableMenu
{
    private const int MenuWidth = 840;
    protected const int Pad = 40;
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

    private readonly string title, yes, no;
    private int first;
    private int shown;

    public FetchAnswer Answer { get; private set; }

    protected TickMenu(string title, string yes, string no)
        : base(0, 0, MenuWidth, Head + RowHeight + Foot, showUpperRightCloseButton: true)
    {
        this.title = title;
        this.yes = yes;
        this.no = no;
    }

    /// <summary>How many lines there are.</summary>
    protected abstract int Count { get; }

    /// <summary>What's said under the title.</summary>
    protected abstract string Hint { get; }

    /// <summary>Whether yes would come to anything, with what's ticked.</summary>
    protected abstract bool TakesAnything { get; }

    /// <summary>Tick a line, or untick it.</summary>
    protected abstract void Flip(int index);

    protected abstract void DrawRow(SpriteBatch b, int index, Rectangle at);

    /// <summary>To be called once the lines are known.</summary>
    protected void Open()
    {
        Layout();
        if (Game1.options.SnappyMenus)
            snapToDefaultClickableComponent();
    }

    private void Layout()
    {
        int room = (Game1.uiViewport.Height - 64 - Head - Foot) / RowHeight;
        shown = Math.Min(Count, Math.Clamp(room, 2, MostRows));
        first = Math.Clamp(first, 0, Count - shown);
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

        int takeWidth = ButtonWidth(yes), withoutWidth = ButtonWidth(no);
        int y = yPositionOnScreen + height - 100;
        int x = xPositionOnScreen + (width - takeWidth - withoutWidth - 24) / 2;
        takeButton = new ClickableComponent(new Rectangle(x, y, takeWidth, 64), yes)
        {
            myID = TakeId, rightNeighborID = WithoutId, upNeighborID = shown - 1,
        };
        withoutButton = new ClickableComponent(new Rectangle(x + takeWidth + 24, y, withoutWidth, 64), no)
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
        if (answer == FetchAnswer.Take && !TakesAnything)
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
        if (index < 0 || index >= Count)
            return;
        Flip(index);
        Game1.playSound("drumkit6");
    }

    private void Scroll(int by)
    {
        int next = Math.Clamp(first + by, 0, Count - shown);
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
            if (first + shown < Count)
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
        Look.Window(b, new Rectangle(xPositionOnScreen, yPositionOnScreen, width, height));

        SpriteText.drawString(b, title, xPositionOnScreen + Pad, yPositionOnScreen + 32);
        b.DrawString(Game1.smallFont, Hint, new Vector2(xPositionOnScreen + Pad, yPositionOnScreen + 88), Game1.textColor * 0.7f);
        if (Count > shown)
        {
            string more = $"{first + 1} to {first + shown} of {Count}";
            Vector2 size = Game1.smallFont.MeasureString(more);
            b.DrawString(Game1.smallFont, more, new Vector2(xPositionOnScreen + width - Pad - size.X, yPositionOnScreen + 88), Game1.textColor * 0.7f);
        }

        for (int i = 0; i < shown; i++)
        {
            if (slots[i].bounds.Contains(Game1.getMouseX(ui_scale: true), Game1.getMouseY(ui_scale: true)))
                Look.Glow(b, slots[i].bounds);
            DrawRow(b, first + i, slots[i].bounds);
        }
        DrawButton(b, takeButton, TakesAnything);
        DrawButton(b, withoutButton, true);

        base.draw(b);
        drawMouse(b);
    }

    /// <summary>A line's tick box, the thing's picture, what's said on the right, what it's called, and a smaller line under that.</summary>
    protected static void DrawLine(SpriteBatch b, Rectangle at, bool ticked, Item? item, string name, string right, string note, Color noteColor)
    {
        float strength = ticked ? 1f : 0.55f;
        b.Draw(Game1.mouseCursors, new Vector2(at.X + 8, at.Y + 14), ticked ? OptionsCheckbox.sourceRectChecked : OptionsCheckbox.sourceRectUnchecked, Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, 0.4f);
        item?.drawInMenu(b, new Vector2(at.X + 56, at.Y), 0.75f, 1f, 0.9f, StackDrawType.Hide);

        Vector2 rightSize = Game1.smallFont.MeasureString(right);
        b.DrawString(Game1.smallFont, right, new Vector2(at.Right - 12 - rightSize.X, at.Y + 18), Game1.textColor * strength);

        int textX = at.X + 128, room = (int)(at.Right - 12 - rightSize.X) - 16 - textX;
        Utility.drawTextWithShadow(b, Look.Fit(name, room), Game1.smallFont, new Vector2(textX, at.Y + (note.Length > 0 ? 4 : 18)), Game1.textColor * strength);
        if (note.Length > 0)
            b.DrawString(Game1.smallFont, Look.Fit(note, room), new Vector2(textX, at.Y + 32), noteColor);
    }

    private static void DrawButton(SpriteBatch b, ClickableComponent button, bool on) =>
        Look.Button(b, button.bounds, button.name, on, button.bounds.Contains(Look.Pointer));
}
