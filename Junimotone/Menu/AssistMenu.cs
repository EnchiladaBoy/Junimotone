using System;
using System.Collections.Generic;
using System.Linq;
using Junimotone.Core;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;

namespace Junimotone.Menu;

/// <summary>
/// The mod's menu: the pages by name on the left, the page's rows in the middle, and on the right what the
/// row that's pointed at does. It takes the room the screen has. On a small one the panel on the right goes
/// (a row's description then pops up beside the pointer), and on a very small one the names on the left too,
/// leaving their pictures. Works with a mouse, the keyboard and a controller.
/// </summary>
internal sealed class AssistMenu : IClickableMenu
{
    /*********
    ** Layout
    *********/
    private const int MostWidth = 1240;
    private const int MostHeight = 840;
    private const int Frame = 28;
    private const int Gap = 16;
    private const int SideWidth = 232;
    private const int SideWidthSmall = 60;
    private const int AboutWidth = 340;
    private const int AboutPad = 22;
    private const int TitleHeight = 64;
    private const int ScrollWidth = 24;

    /// <summary>The name the menu gives the one spot a controller is on.</summary>
    private const int SpotId = 12340;

    /// <summary>How long the pointer rests on a row before its description pops up, where there's no panel for it (milliseconds).</summary>
    private const int PopUpAfter = 500;

    private const int PopUpPad = 20;

    /// <summary>What a controller is on. (Public: the game looks for a menu's parts among its public fields.)</summary>
    public readonly ClickableComponent spot = new(Rectangle.Empty, "spot") { myID = SpotId, fullyImmutable = true };

    private enum Zone
    {
        Tabs,
        Rows,
        Close,
    }

    private readonly bool titleMode;
    private readonly IReadOnlyList<PageInfo> pages;
    private readonly List<MenuRow> rows = new();
    private readonly RowWindow list = new(), side = new();
    private readonly int[] scrolledTo;
    private readonly List<Rectangle> places = new();
    private readonly List<(int Tab, Rectangle At)> tabs = new();

    private Rectangle sideBar, body, about, track;
    private bool sideNames;
    private int currentTab;

    private MenuRow? held;
    private bool scrolling;
    private int hovered = -1, hoveredTab = -1, hoverMs, sinceRefreshMs;

    private Zone zone = Zone.Rows;
    private int focusRow, focusSpot, snappedAt = -100;

    /// <summary>The menu that's open on this screen, if any (in game or on the title screen).</summary>
    public static AssistMenu? Current
    {
        get
        {
            if (Game1.activeClickableMenu is AssistMenu menu)
                return menu;
            if (Game1.activeClickableMenu is TitleMenu && TitleMenu.subMenu is AssistMenu titleMenu)
                return titleMenu;
            return null;
        }
    }

    /// <param name="titleMode">Opened from the title screen (no save loaded).</param>
    /// <param name="startTab">Index of the page to show first.</param>
    public AssistMenu(bool titleMode, int startTab = 0)
        : base(0, 0, MostWidth, MostHeight, showUpperRightCloseButton: !titleMode)
    {
        this.titleMode = titleMode;
        pages = Pages.ForContext(titleMode);
        scrolledTo = new int[pages.Count];
        currentTab = Math.Clamp(startTab, 0, pages.Count - 1);
        Layout();
        BuildRows();
        if (Game1.options.SnappyMenus)
            snapToDefaultClickableComponent();
    }

    /// <summary>The current page's rows, top to bottom.</summary>
    internal IReadOnlyList<MenuRow> Rows => rows;

    /// <summary>Where a row is on screen right now, or null if it's scrolled out of view.</summary>
    internal Rectangle? SlotOf(MenuRow row)
    {
        int index = rows.IndexOf(row);
        return index >= 0 && list.Shows(index) ? places[index - list.Top] : null;
    }

    /// <summary>Whether a key-binding row is waiting for a button.</summary>
    public bool IsListening => Listening() is not null;

    /// <summary>Shown on the title screen (which has its own Back button, so there's no close button).</summary>
    public bool IsTitleMode => titleMode;

    /// <summary>The internal name of the page that's showing.</summary>
    public string CurrentTabName => pages[currentTab].Name;

    /// <summary>Give a SMAPI button press to a key-binding row that's waiting for one. Returns true if it was used.</summary>
    public bool TryReceiveBinding(SButton button) => Listening()?.ReceiveButton(button) ?? false;

    /// <summary>Make the current page's rows again (after something they depend on changed).</summary>
    public void Refresh() => BuildRows();

    /// <summary>Show a page by its internal name. Returns false if this menu doesn't have it.</summary>
    public bool ShowTab(string name)
    {
        for (int i = 0; i < pages.Count; i++)
        {
            if (pages[i].Name == name)
            {
                ChangeTab(i);
                return true;
            }
        }
        return false;
    }

    /// <summary>Close the menu, wherever it's shown.</summary>
    /// <param name="playSound">Play the close sound (the title screen's Back always plays its own).</param>
    public void Close(bool playSound = true)
    {
        if (!readyToClose())
            return;
        if (titleMode)
        {
            // The title screen's own Back: slides the title buttons back in.
            if (Game1.activeClickableMenu is TitleMenu title)
                title.backButtonPressed();
        }
        else
            exitThisMenu(playSound);
    }

    /*********
    ** Layout
    *********/
    private void Layout()
    {
        int screenWidth = Game1.uiViewport.Width, screenHeight = Game1.uiViewport.Height;
        int margin = screenWidth >= 1000 ? 32 : 12;
        width = Math.Min(MostWidth, screenWidth - margin * 2);
        height = Math.Min(MostHeight, screenHeight - (screenHeight >= 640 ? 48 : 24));
        xPositionOnScreen = (screenWidth - width) / 2;
        yPositionOnScreen = (screenHeight - height) / 2;
        if (titleMode && xPositionOnScreen + width > screenWidth - 260)
        {
            // Clear of the title screen's Back button, in the bottom right corner.
            yPositionOnScreen = 12;
            height = Math.Min(height, screenHeight - 124 - yPositionOnScreen);
        }

        bool roomy = width >= 1080;
        sideNames = width >= 780;
        Rectangle inside = new(xPositionOnScreen + Frame, yPositionOnScreen + Frame, width - Frame * 2, height - Frame * 2);
        sideBar = new Rectangle(inside.X, inside.Y, sideNames ? SideWidth : SideWidthSmall, inside.Height);
        about = roomy ? new Rectangle(inside.Right - AboutWidth, inside.Y, AboutWidth, inside.Height) : Rectangle.Empty;
        int left = sideBar.Right + Gap, right = (roomy ? about.X - Gap : inside.Right) - ScrollWidth - 8;
        body = new Rectangle(left, inside.Y + TitleHeight, right - left, inside.Height - TitleHeight);
        track = new Rectangle(right + 8, body.Y, ScrollWidth, body.Height);

        if (!titleMode)
            initializeUpperRightCloseButton();
        LayoutTabs();
        allClickableComponents = new List<ClickableComponent> { spot };
    }

    /// <summary>Room between one group of pages and the next.</summary>
    private int TabGap(int tab) => tab > 0 && pages[tab].Group != pages[tab - 1].Group ? 12 : 0;

    private int SideHead => sideNames && sideBar.Height >= 480 ? TitleHeight : 0;

    private void LayoutTabs()
    {
        // As tall as there's room for, within reason; and if even the lowest don't all fit, the list scrolls.
        int room = sideBar.Height - SideHead, gaps = Enumerable.Range(0, pages.Count).Sum(TabGap);
        int tall = Math.Clamp((room - gaps) / pages.Count, 38, 50);
        side.Set(Enumerable.Range(0, pages.Count).Select(i => tall + TabGap(i)), room);
        PlaceTabs(tall);
    }

    private void PlaceTabs(int tall)
    {
        tabs.Clear();
        int y = sideBar.Y + SideHead;
        for (int i = side.Top; i < side.Top + side.Shown; i++)
        {
            y += i > side.Top ? TabGap(i) : 0;
            tabs.Add((i, new Rectangle(sideBar.X, y, sideBar.Width, tall)));
            y += tall;
        }
    }

    private void BuildRows()
    {
        Listening()?.Cancel();
        held = null;
        rows.Clear();
        var builder = new PageBuilder(rows, body.Width, this, pages[currentTab].Label);
        pages[currentTab].Build(builder);
        list.Set(rows.Select(row => row.Height), body.Height);
        Place();
    }

    /// <summary>Work out where the rows that are showing go.</summary>
    private void Place()
    {
        scrolledTo[currentTab] = list.Top;
        places.Clear();
        int y = body.Y;
        for (int i = list.Top; i < list.Top + list.Shown; i++)
        {
            places.Add(new Rectangle(body.X, y, body.Width, rows[i].Height));
            y += rows[i].Height;
        }
    }

    public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds)
    {
        Layout();
        BuildRows();
        if (Game1.options.SnappyMenus)
            snapCursorToCurrentSnappedComponent();
    }

    /*********
    ** Pages and scrolling
    *********/
    private void ChangeTab(int tab, bool playSound = true)
    {
        tab = (tab + pages.Count) % pages.Count;
        if (tab == currentTab)
            return;
        currentTab = tab;
        ItemsPage.Leave();
        QuestsPage.Leave();
        // (Where the page was scrolled to when it was last left.)
        int top = scrolledTo[tab];
        BuildRows();
        list.MoveTo(top);
        Place();
        hovered = -1;
        if (side.Reveal(tab))
            PlaceTabs(tabs[0].At.Height);
        if (playSound)
            Game1.playSound("smallSelect");
        if (Game1.options.SnappyMenus)
        {
            if (zone != Zone.Tabs)
                FocusFirstRow();
            snapCursorToCurrentSnappedComponent();
        }
    }

    private KeybindRow? Listening()
    {
        foreach (MenuRow row in rows)
        {
            if (row is KeybindRow { Listening: true } keybind)
                return keybind;
        }
        return null;
    }

    private bool ScrollTo(int top)
    {
        if (!list.MoveTo(top))
            return false;
        Place();
        return true;
    }

    /// <summary>The scroll bar's handle.</summary>
    private Rectangle Thumb => new(track.X, track.Y + (int)((track.Height - 40) * list.Share), ScrollWidth, 40);

    private void DragTo(int y)
    {
        if (!list.MoveToShare((float)(y - track.Y - 20) / Math.Max(1, track.Height - 40)))
            return;
        Place();
        Game1.playSound("shiny4");
    }

    /// <summary>The row at a point of the screen, or -1.</summary>
    private int RowAt(int x, int y)
    {
        for (int i = 0; i < places.Count; i++)
        {
            if (places[i].Contains(x, y))
                return list.Top + i;
        }
        return -1;
    }

    private Point Within(int row, int x, int y) => new(x - places[row - list.Top].X, y - places[row - list.Top].Y);

    /*********
    ** Input
    *********/
    public override bool readyToClose() => Listening() is null;

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        if (Listening() is not null)
            return;
        if (upperRightCloseButton is not null && upperRightCloseButton.containsPoint(x, y))
        {
            exitThisMenu();
            return;
        }
        // (A click anywhere but on the search box lets go of the keyboard.)
        if (ItemsPage.Typing)
            ItemsPage.For(this).Box.Selected = false;

        foreach ((int tab, Rectangle at) in tabs)
        {
            if (at.Contains(x, y))
            {
                zone = Zone.Tabs;
                ChangeTab(tab);
                return;
            }
        }
        if (!list.Fits && track.Contains(x, y))
        {
            scrolling = true;
            if (!Thumb.Contains(x, y))
                DragTo(y);
            return;
        }
        int index = RowAt(x, y);
        if (index < 0)
            return;
        MenuRow row = rows[index];
        held = row;
        row.Click(Within(index, x, y), OnSpot(x, y));
    }

    public override void leftClickHeld(int x, int y)
    {
        if (scrolling)
            DragTo(y);
        else if (held is not null && SlotOf(held) is Rectangle at)
            held.Hold(new Point(x - at.X, y - at.Y));
    }

    public override void releaseLeftClick(int x, int y)
    {
        held = null;
        scrolling = false;
    }

    public override void receiveScrollWheelAction(int direction)
    {
        if (Listening() is not null)
            return;
        int by = direction > 0 ? -1 : 1;
        if (sideBar.Contains(Look.Pointer) && !side.Fits)
        {
            if (side.MoveTo(side.Top + by))
                PlaceTabs(tabs[0].At.Height);
            return;
        }
        if (!ScrollTo(list.Top + by))
            return;
        Game1.playSound("shiny4");
        if (Game1.options.SnappyMenus && zone == Zone.Rows)
        {
            // (The controller's pointer stays on something that's showing.)
            if (!list.Shows(focusRow))
                FocusFirstRow();
            snapCursorToCurrentSnappedComponent();
        }
    }

    public override void receiveKeyPress(Keys key)
    {
        if (Listening() is not null)
            return; // the key-binding row gets SMAPI's button events instead
        if (ItemsPage.Typing)
        {
            // What's typed is for the search box. Esc lets go of it, and leaves the menu open.
            if (key == Keys.Escape)
                ItemsPage.For(this).Box.Selected = false;
            return;
        }
        switch (key)
        {
            case Keys.PageUp:
                ScrollTo(list.Top - Math.Max(1, list.Shown - 1));
                return;
            case Keys.PageDown:
                ScrollTo(list.Top + Math.Max(1, list.Shown - 1));
                return;
        }
        // The title screen handles its own back and menu keys; in game, Esc or the menu key closes this like any menu.
        if (titleMode && Game1.options.doesInputListContain(Game1.options.menuButton, key))
            return;
        base.receiveKeyPress(key);
    }

    public override void receiveGamePadButton(Buttons b)
    {
        if (Listening() is not null)
            return;
        switch (b)
        {
            case Buttons.LeftTrigger or Buttons.LeftShoulder:
                ChangeTab(currentTab - 1);
                break;
            case Buttons.RightTrigger or Buttons.RightShoulder:
                ChangeTab(currentTab + 1);
                break;
        }
    }

    /*********
    ** Controller navigation
    *********/
    /// <summary>Up and down go from row to row (or page to page), left and right change a value or go to what's beside it.</summary>
    public override void applyMovementKey(int direction)
    {
        if (Listening() is not null)
            return;
        FocusOnPointer();
        switch (zone)
        {
            case Zone.Tabs:
                if (direction is Game1.up or Game1.down)
                {
                    int tab = currentTab + (direction == Game1.up ? -1 : 1);
                    if (tab >= 0 && tab < pages.Count)
                        ChangeTab(tab);
                }
                else if (direction == Game1.right)
                    FocusFirstRow();
                break;

            case Zone.Close:
                if (direction == Game1.left || direction == Game1.down)
                    FocusFirstRow();
                break;

            default:
                MoveInRows(direction);
                break;
        }
        snapCursorToCurrentSnappedComponent();
    }

    private void MoveInRows(int direction)
    {
        if (focusRow < rows.Count && !list.Shows(focusRow))
        {
            // Scrolled out of sight, to read what's above the first thing there is to press, or below the last: back to
            // that, or further the same way.
            bool above = focusRow < list.Top;
            if (direction != (above ? Game1.down : Game1.up))
            {
                if (list.Reveal(focusRow))
                    Place();
            }
            else if (!above && !ScrollTo(0) && upperRightCloseButton is not null)
                zone = Zone.Close;
            return;
        }
        if (direction is Game1.left or Game1.right)
        {
            int by = direction == Game1.left ? -1 : 1;
            MenuRow? row = focusRow < rows.Count ? rows[focusRow] : null;
            int spots = row?.Spots.Count ?? 0;
            if (row is not null && row.Nudge(by))
                return;
            if (focusSpot + by >= 0 && focusSpot + by < spots)
                focusSpot += by;
            else if (by < 0)
                zone = Zone.Tabs;
            return;
        }
        int step = direction == Game1.up ? -1 : 1, next = focusRow + step;
        // (Within a row of buttons that's more than one line deep, to the line above or below first.)
        if (focusRow < rows.Count && NextLine(rows[focusRow].Spots, step) is int below)
        {
            focusSpot = below;
            return;
        }
        while (next >= 0 && next < rows.Count && rows[next].Spots.Count == 0)
            next += step;
        if (next < 0)
        {
            // Nothing above to stand on: show what there is to read, and then on to the close button.
            if (!ScrollTo(0) && upperRightCloseButton is not null)
                zone = Zone.Close;
        }
        else if (next >= rows.Count)
            ScrollTo(list.LastTop);
        else
            FocusRow(next, step);
    }

    /// <summary>The spot of a row on the line above or below the one the controller is on, or null.</summary>
    private int? NextLine(IReadOnlyList<Rectangle> spots, int step)
    {
        if (focusSpot >= spots.Count)
            return null;
        Rectangle from = spots[focusSpot];
        int? best = null;
        for (int i = 0; i < spots.Count; i++)
        {
            if ((step > 0 ? spots[i].Y >= from.Bottom : spots[i].Bottom <= from.Y) && (best is not int b || Off(spots[i]) < Off(spots[b])))
                best = i;
        }
        return best;

        int Off(Rectangle to) => Math.Abs(to.Center.X - from.Center.X) + Math.Abs(to.Center.Y - from.Center.Y) * 4;
    }

    private void FocusRow(int row, int step = 0)
    {
        zone = Zone.Rows;
        focusRow = row;
        IReadOnlyList<Rectangle> spots = rows[row].Spots;
        focusSpot = Math.Clamp(rows[row].FirstSpot, 0, Math.Max(0, spots.Count - 1));
        // (Coming from below, to a block of buttons' last line.)
        while (step < 0 && NextLine(spots, 1) is int lower)
            focusSpot = lower;
        // The headings just above come into view with it.
        int first = row;
        while (first > 0 && rows[first - 1].Spots.Count == 0)
            first--;
        bool moved = list.Reveal(first);
        if (list.Reveal(row) || moved)
            Place();
    }

    private void FocusFirstRow()
    {
        for (int i = list.Top; i < rows.Count; i++)
        {
            if (rows[i].Spots.Count > 0)
            {
                FocusRow(i);
                return;
            }
        }
        zone = Zone.Tabs;
    }

    /// <summary>Whether a click comes from a controller: that lands on the very spot the menu put the pointer on.</summary>
    private bool OnSpot(int x, int y) => Game1.options.SnappyMenus && Math.Abs(spot.bounds.Center.X - x) <= 2 && Math.Abs(spot.bounds.Center.Y - y) <= 2;

    /// <summary>The pointer may have been moved since: go on from what it's on now, if that's something else.</summary>
    private void FocusOnPointer()
    {
        // (Where the menu has only just put it, it may not have got to yet.)
        if (Game1.ticks - snappedAt < 6)
            return;
        Point at = Look.Pointer;
        if (Target() is Rectangle target && target.Contains(at))
            return;
        if (sideBar.Contains(at))
            zone = Zone.Tabs;
        else if (RowAt(at.X, at.Y) is >= 0 and int row && rows[row].Spots.Count > 0)
        {
            zone = Zone.Rows;
            if (row != focusRow)
                focusSpot = rows[row].FirstSpot;
            focusRow = row;
        }
    }

    /// <summary>Where on screen the controller is.</summary>
    private Rectangle? Target()
    {
        switch (zone)
        {
            case Zone.Close when upperRightCloseButton is not null:
                return upperRightCloseButton.bounds;
            case Zone.Rows when list.Shows(focusRow) && rows[focusRow].Spots is { Count: > 0 } spots:
                Rectangle place = places[focusRow - list.Top], part = spots[Math.Clamp(focusSpot, 0, spots.Count - 1)];
                part.Offset(place.X, place.Y);
                return part;
            case Zone.Tabs:
                foreach ((int tab, Rectangle at) in tabs)
                {
                    if (tab == currentTab)
                        return at;
                }
                break;
        }
        return null;
    }

    public override void snapToDefaultClickableComponent()
    {
        FocusFirstRow();
        snapCursorToCurrentSnappedComponent();
    }

    public override void setCurrentlySnappedComponentTo(int id) => snapCursorToCurrentSnappedComponent();

    public override void snapCursorToCurrentSnappedComponent()
    {
        if (Target() is not Rectangle target)
            return;
        spot.bounds = target;
        snappedAt = Game1.ticks;
        currentlySnappedComponent = spot;
        Game1.setMousePosition(target.Center.X, target.Center.Y, ui_scale: true);
    }

    /*********
    ** Hover and update
    *********/
    public override void performHoverAction(int x, int y)
    {
        base.performHoverAction(x, y);
        if (Listening() is not null)
            return;
        hoveredTab = -1;
        foreach ((int tab, Rectangle at) in tabs)
        {
            if (at.Contains(x, y))
                hoveredTab = tab;
        }
        int row = RowAt(x, y);
        if (row != hovered)
        {
            hovered = row;
            hoverMs = 0;
        }
        if (row >= 0 && rows[row].Spots.Count > 0)
            Game1.SetFreeCursorDrag();
    }

    public override void update(GameTime time)
    {
        base.update(time);
        if (hovered >= 0)
            hoverMs += time.ElapsedGameTime.Milliseconds;
        if (held is not null || scrolling)
            return;

        if ((CurrentTabName == Pages.ItemsTab && ItemsPage.For(this).Update(time)) || (CurrentTabName == Pages.QuestsTab && QuestsPage.For(this).Update()))
            BuildRows();
        // The list of where everyone is keeps itself up to date.
        if (CurrentTabName == Pages.PeopleTab && (sinceRefreshMs += time.ElapsedGameTime.Milliseconds) >= 1000)
        {
            sinceRefreshMs = 0;
            BuildRows();
        }
    }

    protected override void cleanupBeforeExit()
    {
        Listening()?.Cancel();
        ItemsPage.Leave();
        QuestsPage.Leave();
        Assist.SaveConfig();
        base.cleanupBeforeExit();
    }

    /*********
    ** Draw
    *********/
    public override void draw(SpriteBatch b)
    {
        if (!Game1.options.showMenuBackground && !Game1.options.showClearBackgrounds)
            b.Draw(Game1.fadeToBlackRect, Game1.graphics.GraphicsDevice.Viewport.Bounds, Color.Black * 0.4f);
        Look.Window(b, new Rectangle(xPositionOnScreen, yPositionOnScreen, width, height));
        DrawSide(b);

        StardewValley.BellsAndWhistles.SpriteText.drawString(b, pages[currentTab].Label, body.X + 8, body.Y - TitleHeight + 4);
        MenuRow? pointed = hovered >= 0 && hovered < rows.Count && list.Shows(hovered) ? rows[hovered] : null;
        for (int i = 0; i < places.Count; i++)
        {
            MenuRow row = rows[list.Top + i];
            bool hot = (row == pointed || row == held || row is KeybindRow { Listening: true }) && row.Spots.Count > 0;
            if (hot && row.Glows)
                Look.Glow(b, places[i]);
            row.Draw(b, places[i], hot);
        }
        if (!list.Fits)
        {
            drawTextureBox(b, Game1.mouseCursors, new Rectangle(403, 383, 6, 6), track.X, track.Y, track.Width, track.Height, Color.White, 4f, drawShadow: false);
            b.Draw(Game1.mouseCursors, new Vector2(Thumb.X, Thumb.Y), new Rectangle(435, 463, 6, 10), Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, 0.5f);
        }
        if (about != Rectangle.Empty)
            DrawAbout(b, Listening() ?? (pointed is { Spots.Count: > 0 } ? pointed : null));

        base.draw(b); // close button
        if (hoveredTab >= 0 && !sideNames)
            drawHoverText(b, pages[hoveredTab].Label, Game1.smallFont);
        else if (about == Rectangle.Empty && pointed is not null && hoverMs >= PopUpAfter && held is null && AboutRow(pointed).Text is { Length: > 0 } text)
        {
            // (The panel has the name over it. Here there's only the line's own, and that can be cut off.)
            if (pointed.NameInFull is { Length: > 0 } name)
                text = $"{name}\n\n{text}";
            Rectangle at = PopUp(text, places[hovered - list.Top], out string[] lines);
            drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), at.X, at.Y, at.Width, at.Height, Color.White);
            for (int i = 0; i < lines.Length; i++)
                Look.Line(b, lines[i], at.X + PopUpPad, at.Y + PopUpPad + i * Look.LineHeight + Look.LineHeight / 2, Look.Ink);
        }

        // On the title screen the title menu draws the cursor.
        if (!titleMode)
            drawMouse(b);
    }

    private void DrawSide(SpriteBatch b)
    {
        if (SideHead > 0)
        {
            // (The Junimo is drawn in the game's greys, to be coloured in.)
            b.Draw(Game1.content.Load<Texture2D>("Characters\\Junimo"), new Vector2(sideBar.X, sideBar.Y), new Rectangle(Game1.ticks / 12 % 8 * 16, 0, 16, 16), Color.LimeGreen, 0f, Vector2.Zero, 3f, SpriteEffects.None, 0.4f);
            Look.Bold(b, "Junimotone", sideBar.X + 56, sideBar.Y + 14, Look.Accent);
        }
        foreach ((int tab, Rectangle at) in tabs)
        {
            if (tab > side.Top && TabGap(tab) > 0)
                Look.Rule(b, at.X + 8, at.Y - 8, at.Width - 16);
            if (tab == currentTab)
                Look.Chosen(b, at);
            else if (tab == hoveredTab)
                Look.Glow(b, at);
            pages[tab].DrawIcon(b, new Rectangle(at.X + (sideNames ? 10 : (at.Width - 32) / 2), at.Center.Y - 16, 32, 32));
            if (sideNames)
                Look.Line(b, Look.Fit(pages[tab].Label, at.Width - 60), at.X + 52, at.Center.Y, Look.Ink);
        }
    }

    /// <summary>
    /// Where a row's description pops up on a screen with no room for the panel: under the row, or over it if
    /// there's more room there, and never on the row itself unless it fits nowhere else.
    /// </summary>
    internal static Rectangle PopUp(string text, Rectangle row, out string[] lines)
    {
        int screenWidth = Game1.uiViewport.Width, screenHeight = Game1.uiViewport.Height;
        lines = text.Split("\n\n").SelectMany(paragraph => Look.Wrap(paragraph, Math.Min(720, screenWidth - 24 - PopUpPad * 2))).ToArray();
        int wide = lines.Max(Look.Wide) + PopUpPad * 2, tall = lines.Length * Look.LineHeight + PopUpPad * 2;
        int below = screenHeight - row.Bottom, y = tall + 8 <= below || below >= row.Y ? row.Bottom + 4 : row.Y - 4 - tall;
        return new Rectangle(Math.Clamp(row.Right - wide, 12, Math.Max(12, screenWidth - 12 - wide)), Math.Clamp(y, 0, Math.Max(0, screenHeight - tall)), wide, tall);
    }

    /// <summary>What a row says about the spot the pointer is on.</summary>
    private (string Title, string Text) AboutRow(MenuRow row)
    {
        Rectangle at = SlotOf(row) ?? Rectangle.Empty;
        Point pointer = Look.Pointer;
        return row.About(new Point(pointer.X - at.X, pointer.Y - at.Y));
    }

    private void DrawAbout(SpriteBatch b, MenuRow? row)
    {
        Look.Panel(b, about);
        var inside = new Rectangle(about.X + AboutPad, about.Y + 20, about.Width - AboutPad * 2, about.Height - 40);
        if (row is not null && row.DrawAbout(b, inside))
            return;
        (string title, string text) = row is null ? (pages[currentTab].Label, pages[currentTab].About) : AboutRow(row);
        int y = inside.Y;
        foreach (string line in Look.Wrap(title, inside.Width))
        {
            Look.Bold(b, line, inside.X, y, Look.Accent);
            y += Look.LineHeight;
        }
        Look.Rule(b, inside.X, y + 6, inside.Width);
        Look.Paragraphs(b, text, inside.X, y + 20, inside.Width, Look.Ink);
    }

    /// <summary>For testing: how much room the panel on the right has for text under a title, in pixels.</summary>
    internal int AboutRoom(string title) => about == Rectangle.Empty ? 0 : about.Height - 40 - 20 - Look.Wrap(title, about.Width - AboutPad * 2).Length * Look.LineHeight;

    internal static int AboutTextWidth => AboutWidth - AboutPad * 2;
}
