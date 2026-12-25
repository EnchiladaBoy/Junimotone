using System;
using System.Collections.Generic;
using Junimotone.Items;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.Menus;

namespace Junimotone.Menu;

/// <summary>
/// Every place one thing can be got from, best first: a line each, and clicking one goes there and nowhere
/// else. The ones that are no use right now say why. Closing it goes back to the Find items page. Works with a
/// mouse, the keyboard and a controller.
/// </summary>
internal sealed class SourceMenu : IClickableMenu
{
    private const int MenuWidth = 840;
    private const int Pad = 40;
    private const int Head = 132;
    private const int RowHeight = 64;
    private const int MostRows = 8;
    private const int CloseId = 1002;

    /// <summary>The lines that are showing. (Public: the game finds them for the controller.)</summary>
    public readonly List<ClickableComponent> slots = new();

    private readonly Want want;
    private readonly List<Source> sources;
    private readonly string hint, tab;
    private int first, shown;
    private bool going;

    /// <param name="tab">The page it was opened from, and goes back to.</param>
    public SourceMenu(Want want, List<Source> sources, string tab = Pages.ItemsTab)
        : base(0, 0, MenuWidth, Head + RowHeight, showUpperRightCloseButton: true)
    {
        this.want = want;
        this.sources = sources;
        this.tab = tab;
        hint = Hints.For(want);
        Layout();
        if (Game1.options.SnappyMenus)
            snapToDefaultClickableComponent();
    }

    public IReadOnlyList<Source> Sources => sources;

    private int HintLines => hint.Length == 0 ? 0 : Game1.parseText(hint, Game1.smallFont, width - Pad * 2).Split('\n').Length;

    private void Layout()
    {
        width = Math.Min(MenuWidth, Game1.uiViewport.Width - 32);
        int foot = 40 + HintLines * 32;
        int room = (Game1.uiViewport.Height - 64 - Head - foot) / RowHeight;
        shown = Math.Min(sources.Count, Math.Clamp(room, 2, MostRows));
        first = Math.Clamp(first, 0, sources.Count - shown);
        height = Head + shown * RowHeight + foot;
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
                upNeighborID = i > 0 ? i - 1 : ClickableComponent.CUSTOM_SNAP_BEHAVIOR,
                downNeighborID = i < shown - 1 ? i + 1 : ClickableComponent.CUSTOM_SNAP_BEHAVIOR,
                rightNeighborID = CloseId,
            });
        }
        populateClickableComponentList();
    }

    public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds)
    {
        Layout();
        if (Game1.options.SnappyMenus)
            snapToDefaultClickableComponent();
    }

    private void Scroll(int by)
    {
        int next = Math.Clamp(first + by, 0, sources.Count - shown);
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
        for (int i = 0; i < slots.Count; i++)
        {
            if (!slots[i].containsPoint(x, y))
                continue;
            Source source = sources[first + i];
            if (source.Problem.Length > 0)
            {
                Game1.playSound("cancel");
                return;
            }
            Game1.playSound("smallSelect");
            going = true;
            exitThisMenuNoSound();
            ItemsPage.SetOff(want, source.Key);
            return;
        }
    }

    public override void receiveScrollWheelAction(int direction) => Scroll(direction > 0 ? -1 : 1);

    /// <summary>Back to the list it came from.</summary>
    protected override void cleanupBeforeExit()
    {
        base.cleanupBeforeExit();
        if (going)
            return;
        exitFunction = () =>
        {
            ItemsPage.KeepTyped = true;
            try
            {
                Game1.activeClickableMenu = new AssistMenu(titleMode: false, Math.Max(0, Pages.IndexOf(tab, titleMode: false)));
            }
            finally
            {
                ItemsPage.KeepTyped = false;
            }
        };
    }

    public override void snapToDefaultClickableComponent()
    {
        currentlySnappedComponent = getComponentWithID(slots.Count > 0 ? 0 : CloseId);
        snapCursorToCurrentSnappedComponent();
    }

    protected override void customSnapBehavior(int direction, int oldRegion, int oldID)
    {
        if (direction == Game1.down && oldID == shown - 1 && first + shown < sources.Count)
            Scroll(1);
        else if (direction == Game1.up && oldID == 0)
        {
            if (first > 0)
                Scroll(-1);
            else
                currentlySnappedComponent = upperRightCloseButton;
        }
        snapCursorToCurrentSnappedComponent();
    }

    public override void draw(SpriteBatch b)
    {
        if (!Game1.options.showClearBackgrounds)
            b.Draw(Game1.fadeToBlackRect, Game1.graphics.GraphicsDevice.Viewport.Bounds, Color.Black * 0.4f);
        Look.Window(b, new Rectangle(xPositionOnScreen, yPositionOnScreen, width, height));
        string title = want.Title;
        while (title.Length > 1 && SpriteText.getWidthOfString(title) > width - Pad * 2)
            title = title.Substring(0, title.Length - 1);
        SpriteText.drawString(b, title, xPositionOnScreen + Pad, yPositionOnScreen + 32);
        string line = sources.Count == 0 ? "Nowhere to be had right now." : "Click a place to get it there.";
        b.DrawString(Game1.smallFont, line, new Vector2(xPositionOnScreen + Pad, yPositionOnScreen + 88), Game1.textColor * 0.7f);
        if (sources.Count > shown)
        {
            string more = $"{first + 1} to {first + shown} of {sources.Count}";
            b.DrawString(Game1.smallFont, more, new Vector2(xPositionOnScreen + width - Pad - Game1.smallFont.MeasureString(more).X, yPositionOnScreen + 88), Game1.textColor * 0.7f);
        }
        for (int i = 0; i < shown; i++)
        {
            Source source = sources[first + i];
            Rectangle at = slots[i].bounds;
            bool can = source.Problem.Length == 0;
            if (can && at.Contains(Game1.getMouseX(ui_scale: true), Game1.getMouseY(ui_scale: true)))
                Look.Glow(b, at);
            Utility.drawTextWithShadow(b, Look.Fit(source.Label, at.Width - 24), Game1.smallFont, new Vector2(at.X + 12, at.Y + (can ? 18 : 4)), Game1.textColor * (can ? 1f : 0.55f));
            if (!can)
                b.DrawString(Game1.smallFont, Look.Fit(source.Problem, at.Width - 24), new Vector2(at.X + 12, at.Y + 32), Color.Firebrick * 0.85f);
        }
        if (hint.Length > 0)
            b.DrawString(Game1.smallFont, Game1.parseText(hint, Game1.smallFont, width - Pad * 2), new Vector2(xPositionOnScreen + Pad, yPositionOnScreen + Head + shown * RowHeight + 8), Game1.textColor * 0.7f);
        base.draw(b);
        drawMouse(b);
    }
}
