using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.Menus;

namespace Junimotone.Menu;

/// <summary>
/// The mod's settings menu. Built like the game's own menu (<see cref="GameMenu"/> frame and tabs,
/// <see cref="OptionsPage"/> list, scrolling and controller navigation), from the game's own sprites and
/// option rows, so it looks and behaves like part of the game.
/// </summary>
internal sealed class AssistMenu : IClickableMenu
{
    /*********
    ** Layout (same numbers as GameMenu and OptionsPage)
    *********/
    private const int MenuWidth = 800 + 40 * 2;
    private const int MenuHeight = 600 + 40 * 2;
    private const int VisibleSlots = 7;
    private const int TabIdBase = 12340;
    private const int CloseButtonId = 12360;
    private const string Title = "Junimotone";

    /*********
    ** Fields (public lists and components are found by populateClickableComponentList for controller navigation)
    *********/
    public readonly List<ClickableComponent> tabs = new();
    public readonly List<ClickableComponent> optionSlots = new();
    public ClickableTextureComponent upArrow = null!;
    public ClickableTextureComponent downArrow = null!;
    public ClickableTextureComponent scrollBar = null!;

    private readonly bool titleMode;
    private readonly IReadOnlyList<PageInfo> pages;
    private readonly List<OptionsElement> rows = new();
    private readonly Dictionary<OptionsElement, string> tooltips = new();
    private Rectangle scrollBarRunner;
    private int currentTab;
    private int currentItemIndex;
    private int rowHeld = -1;
    private bool scrolling;
    private string hoverText = "";
    private int hoveredRow = -1;
    private int hoverMs;
    private int sinceRefreshMs;

    /// <summary>The settings menu that's open on this screen, if any (in game or on the title screen).</summary>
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
    /// <param name="startTab">Index of the tab to show first.</param>
    public AssistMenu(bool titleMode, int startTab = 0)
        : base(Game1.uiViewport.Width / 2 - MenuWidth / 2, Game1.uiViewport.Height / 2 - MenuHeight / 2, MenuWidth, MenuHeight, showUpperRightCloseButton: !titleMode)
    {
        this.titleMode = titleMode;
        pages = Pages.ForContext(titleMode);
        currentTab = Math.Clamp(startTab, 0, pages.Count - 1);
        Layout();
        BuildRows();
        if (Game1.options.SnappyMenus)
            snapToDefaultClickableComponent();
    }

    /// <summary>The current tab's rows, top to bottom.</summary>
    internal IReadOnlyList<OptionsElement> Rows => rows;

    /// <summary>Where a row is on screen right now, or null if it's scrolled out of view.</summary>
    internal Rectangle? SlotOf(OptionsElement row)
    {
        int slot = rows.IndexOf(row) - currentItemIndex;
        return slot >= 0 && slot < optionSlots.Count ? optionSlots[slot].bounds : null;
    }

    /// <summary>Whether a key-binding row is waiting for a button.</summary>
    public bool IsListening => Listening() is not null;

    /// <summary>The current tab's index.</summary>
    public int CurrentTab => currentTab;

    /// <summary>Shown on the title screen (which has its own Back button, so there's no close button).</summary>
    public bool IsTitleMode => titleMode;

    /// <summary>Give a SMAPI button press to a key-binding row that's waiting for one. Returns true if it was used.</summary>
    public bool TryReceiveBinding(SButton button) => Listening()?.ReceiveButton(button) ?? false;

    /// <summary>Rebuild the current tab's rows (after something they depend on changed).</summary>
    public void Refresh() => BuildRows();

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
        tabs.Clear();
        for (int i = 0; i < pages.Count; i++)
        {
            tabs.Add(new ClickableComponent(new Rectangle(xPositionOnScreen + 64 * (i + 1), yPositionOnScreen + tabYPositionRelativeToMenuY + 64, 64, 64), pages[i].Name, pages[i].Label)
            {
                myID = TabIdBase + i,
                downNeighborID = 0,
                leftNeighborID = i > 0 ? TabIdBase + i - 1 : -1,
                rightNeighborID = i < pages.Count - 1 ? TabIdBase + i + 1 : (titleMode ? -1 : CloseButtonId),
                tryDefaultIfNoDownNeighborExists = true,
                fullyImmutable = true,
            });
        }

        upArrow = new ClickableTextureComponent(new Rectangle(xPositionOnScreen + width + 16, yPositionOnScreen + 64, 44, 48), Game1.mouseCursors, new Rectangle(421, 459, 11, 12), 4f);
        downArrow = new ClickableTextureComponent(new Rectangle(xPositionOnScreen + width + 16, yPositionOnScreen + height - 64, 44, 48), Game1.mouseCursors, new Rectangle(421, 472, 11, 12), 4f);
        scrollBar = new ClickableTextureComponent(new Rectangle(upArrow.bounds.X + 12, upArrow.bounds.Y + upArrow.bounds.Height + 4, 24, 40), Game1.mouseCursors, new Rectangle(435, 463, 6, 10), 4f);
        scrollBarRunner = new Rectangle(scrollBar.bounds.X, upArrow.bounds.Y + upArrow.bounds.Height + 4, scrollBar.bounds.Width, height - 128 - upArrow.bounds.Height - 8);

        optionSlots.Clear();
        int slotHeight = (height - 128) / VisibleSlots;
        for (int i = 0; i < VisibleSlots; i++)
        {
            optionSlots.Add(new ClickableComponent(new Rectangle(xPositionOnScreen + 16, yPositionOnScreen + 80 + 4 + i * slotHeight + 16, width - 32, slotHeight + 4), i.ToString())
            {
                myID = i,
                downNeighborID = i < VisibleSlots - 1 ? i + 1 : -7777,
                upNeighborID = i > 0 ? i - 1 : -7777,
                fullyImmutable = true,
            });
        }

        if (upperRightCloseButton is not null)
        {
            upperRightCloseButton.myID = CloseButtonId;
            upperRightCloseButton.leftNeighborID = TabIdBase + pages.Count - 1;
            upperRightCloseButton.downNeighborID = 0;
        }
        populateClickableComponentList();
    }

    private void BuildRows()
    {
        foreach (OptionsElement row in rows)
            (row as KeybindRow)?.Cancel();
        rows.Clear();
        tooltips.Clear();
        var builder = new PageBuilder(rows, tooltips, optionSlots[0].bounds.Width, this);
        pages[currentTab].Build(builder);
        currentItemIndex = Math.Clamp(currentItemIndex, 0, Math.Max(0, rows.Count - VisibleSlots));
        SetScrollBarToCurrentIndex();
    }

    public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds)
    {
        base.gameWindowSizeChanged(oldBounds, newBounds);
        xPositionOnScreen = Game1.uiViewport.Width / 2 - MenuWidth / 2;
        yPositionOnScreen = Game1.uiViewport.Height / 2 - MenuHeight / 2;
        if (!titleMode)
            initializeUpperRightCloseButton();
        int index = currentItemIndex;
        Layout();
        BuildRows();
        currentItemIndex = Math.Clamp(index, 0, Math.Max(0, rows.Count - VisibleSlots));
        SetScrollBarToCurrentIndex();
        if (Game1.options.SnappyMenus)
            snapToDefaultClickableComponent();
    }

    /*********
    ** Tabs and scrolling
    *********/
    private void ChangeTab(int tab, bool playSound = true)
    {
        tab = (tab + pages.Count) % pages.Count;
        if (tab == currentTab)
            return;
        currentTab = tab;
        currentItemIndex = 0;
        ItemsPage.Leave();
        BuildRows();
        if (playSound)
            Game1.playSound("smallSelect");
        if (Game1.options.SnappyMenus)
        {
            currentlySnappedComponent = getComponentWithID(TabIdBase + currentTab);
            snapCursorToCurrentSnappedComponent();
        }
    }

    private bool DropDownOpen() => rowHeld >= 0 && rowHeld + currentItemIndex < rows.Count && rows[rowHeld + currentItemIndex] is DropDownRow;

    private KeybindRow? Listening()
    {
        foreach (OptionsElement row in rows)
        {
            if (row is KeybindRow { Listening: true } keybind)
                return keybind;
        }
        return null;
    }

    private void Scroll(int delta)
    {
        int max = Math.Max(0, rows.Count - VisibleSlots);
        int next = Math.Clamp(currentItemIndex + delta, 0, max);
        if (next == currentItemIndex)
            return;
        currentItemIndex = next;
        SetScrollBarToCurrentIndex();
    }

    private void SetScrollBarToCurrentIndex()
    {
        if (rows.Count <= 0)
            return;
        scrollBar.bounds.Y = scrollBarRunner.Height / Math.Max(1, rows.Count - VisibleSlots + 1) * currentItemIndex + upArrow.bounds.Bottom + 4;
        if (scrollBar.bounds.Y > downArrow.bounds.Y - scrollBar.bounds.Height - 4)
            scrollBar.bounds.Y = downArrow.bounds.Y - scrollBar.bounds.Height - 4;
    }

    /*********
    ** Input
    *********/
    public override bool readyToClose() => Listening() is null && !DropDownOpen();

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        if (Listening() is not null)
            return;

        if (upperRightCloseButton is not null && upperRightCloseButton.containsPoint(x, y) && readyToClose())
        {
            exitThisMenu();
            return;
        }

        for (int i = 0; i < tabs.Count; i++)
        {
            if (tabs[i].containsPoint(x, y))
            {
                ChangeTab(i);
                return;
            }
        }
        // (A click anywhere but on the search box lets go of the keyboard.)
        if (ItemsPage.Typing)
            ItemsPage.For(this).Box.Selected = false;

        if (downArrow.containsPoint(x, y) && currentItemIndex < Math.Max(0, rows.Count - VisibleSlots))
        {
            Scroll(1);
            Game1.playSound("shwip");
        }
        else if (upArrow.containsPoint(x, y) && currentItemIndex > 0)
        {
            Scroll(-1);
            Game1.playSound("shwip");
        }
        else if (scrollBar.containsPoint(x, y))
            scrolling = true;
        else if (!downArrow.containsPoint(x, y) && x > xPositionOnScreen + width && x < xPositionOnScreen + width + 128 && y > yPositionOnScreen && y < yPositionOnScreen + height)
        {
            scrolling = true;
            leftClickHeld(x, y);
            releaseLeftClick(x, y);
        }

        for (int i = 0; i < optionSlots.Count; i++)
        {
            int index = currentItemIndex + i;
            if (optionSlots[i].bounds.Contains(x, y) && index < rows.Count && rows[index].bounds.Contains(x - optionSlots[i].bounds.X, y - optionSlots[i].bounds.Y))
            {
                rows[index].receiveLeftClick(x - optionSlots[i].bounds.X, y - optionSlots[i].bounds.Y);
                rowHeld = i;
                break;
            }
        }
    }

    public override void leftClickHeld(int x, int y)
    {
        if (Listening() is not null)
            return;
        base.leftClickHeld(x, y);
        if (scrolling)
        {
            int oldY = scrollBar.bounds.Y;
            scrollBar.bounds.Y = Math.Min(yPositionOnScreen + height - 64 - 12 - scrollBar.bounds.Height, Math.Max(y, yPositionOnScreen + upArrow.bounds.Height + 20));
            float share = (float)(y - scrollBarRunner.Y) / scrollBarRunner.Height;
            currentItemIndex = Math.Min(rows.Count - VisibleSlots, Math.Max(0, (int)(rows.Count * share)));
            currentItemIndex = Math.Max(0, currentItemIndex);
            SetScrollBarToCurrentIndex();
            if (oldY != scrollBar.bounds.Y)
                Game1.playSound("shiny4");
        }
        else if (rowHeld != -1 && rowHeld + currentItemIndex < rows.Count)
            rows[currentItemIndex + rowHeld].leftClickHeld(x - optionSlots[rowHeld].bounds.X, y - optionSlots[rowHeld].bounds.Y);
    }

    public override void releaseLeftClick(int x, int y)
    {
        if (Listening() is not null)
            return;
        base.releaseLeftClick(x, y);
        if (rowHeld != -1 && rowHeld + currentItemIndex < rows.Count)
            rows[currentItemIndex + rowHeld].leftClickReleased(x - optionSlots[rowHeld].bounds.X, y - optionSlots[rowHeld].bounds.Y);
        rowHeld = -1;
        scrolling = false;
    }

    public override void receiveScrollWheelAction(int direction)
    {
        if (Listening() is not null || DropDownOpen())
            return;
        base.receiveScrollWheelAction(direction);
        if (direction > 0 && currentItemIndex > 0)
        {
            Scroll(-1);
            Game1.playSound("shiny4");
        }
        else if (direction < 0 && currentItemIndex < Math.Max(0, rows.Count - VisibleSlots))
        {
            Scroll(1);
            Game1.playSound("shiny4");
        }
        if (Game1.options.SnappyMenus)
            snapCursorToCurrentSnappedComponent();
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

        // Controller left/right (sent as movement keys) adjust the selected row, like the Options tab.
        if ((rowHeld != -1 && rowHeld + currentItemIndex < rows.Count) || (Game1.options.snappyMenus && Game1.options.gamepadControls))
        {
            if (currentlySnappedComponent is { myID: >= 0 and < VisibleSlots } && Game1.options.snappyMenus && Game1.options.gamepadControls && currentItemIndex + currentlySnappedComponent.myID < rows.Count)
                rows[currentItemIndex + currentlySnappedComponent.myID].receiveKeyPress(key);
            else if (rowHeld != -1 && rowHeld + currentItemIndex < rows.Count)
                rows[currentItemIndex + rowHeld].receiveKeyPress(key);
        }

        // The title screen handles its own back/menu keys; in game, Esc or the menu key closes this like any menu.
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

    public override void applyMovementKey(int direction)
    {
        if (!DropDownOpen())
            base.applyMovementKey(direction);
    }

    /*********
    ** Controller navigation
    *********/
    public override void snapToDefaultClickableComponent()
    {
        currentlySnappedComponent = getComponentWithID(rows.Count > 0 ? FirstInteractiveSlot() : TabIdBase + currentTab);
        snapCursorToCurrentSnappedComponent();
    }

    public override void setCurrentlySnappedComponentTo(int id)
    {
        currentlySnappedComponent = getComponentWithID(id);
        snapCursorToCurrentSnappedComponent();
    }

    protected override void customSnapBehavior(int direction, int oldRegion, int oldID)
    {
        base.customSnapBehavior(direction, oldRegion, oldID);
        if (oldID == VisibleSlots - 1 && direction == 2 && currentItemIndex < Math.Max(0, rows.Count - VisibleSlots))
        {
            Scroll(1);
            Game1.playSound("shiny4");
        }
        else if (oldID == 0 && direction == 0)
        {
            if (currentItemIndex > 0)
            {
                Scroll(-1);
                Game1.playSound("shiny4");
                return;
            }
            currentlySnappedComponent = getComponentWithID(TabIdBase + currentTab);
            snapCursorToCurrentSnappedComponent();
        }
    }

    public override void snapCursorToCurrentSnappedComponent()
    {
        ClickableComponent? snapped = currentlySnappedComponent;
        if (snapped is { myID: >= 0 and < VisibleSlots } && snapped.myID + currentItemIndex < rows.Count)
        {
            OptionsElement row = rows[snapped.myID + currentItemIndex];
            switch (row)
            {
                case DropDownRow dropDown:
                    Game1.setMousePosition(snapped.bounds.Left + dropDown.bounds.Right - 32, snapped.bounds.Center.Y - 4);
                    break;
                case KeybindRow keybind:
                    Game1.setMousePosition(snapped.bounds.Left + keybind.SetButtonBounds.Center.X, snapped.bounds.Top + keybind.SetButtonBounds.Center.Y);
                    break;
                case ItemRow item:
                    Game1.setMousePosition(snapped.bounds.Left + item.GetBounds.Center.X, snapped.bounds.Top + item.GetBounds.Center.Y);
                    break;
                case SearchRow search:
                    Game1.setMousePosition(snapped.bounds.Left + search.BoxBounds.X + 48, snapped.bounds.Top + search.BoxBounds.Center.Y);
                    break;
                case ButtonRow button:
                    Game1.setMousePosition(snapped.bounds.Left + button.bounds.Center.X, snapped.bounds.Top + button.bounds.Center.Y);
                    break;
                default:
                    Game1.setMousePosition(snapped.bounds.Left + 48, snapped.bounds.Center.Y - 12);
                    break;
            }
        }
        else if (snapped is not null)
            base.snapCursorToCurrentSnappedComponent();
    }

    private int FirstInteractiveSlot()
    {
        for (int i = 0; i < VisibleSlots && currentItemIndex + i < rows.Count; i++)
        {
            OptionsElement row = rows[currentItemIndex + i];
            if (row.whichOption != -1 && row is not NoteRow)
                return i;
        }
        return 0;
    }

    /*********
    ** Hover and update
    *********/
    public override void performHoverAction(int x, int y)
    {
        base.performHoverAction(x, y);
        hoverText = "";
        if (Listening() is not null)
            return;

        foreach (ClickableComponent tab in tabs)
        {
            if (tab.containsPoint(x, y))
            {
                hoverText = tab.label;
                break;
            }
        }

        int hovered = -1;
        for (int i = 0; i < optionSlots.Count; i++)
        {
            int index = currentItemIndex + i;
            if (index >= rows.Count)
                break;
            if (rows[index].bounds.Contains(x - optionSlots[i].bounds.X, y - optionSlots[i].bounds.Y))
                Game1.SetFreeCursorDrag();
            if (optionSlots[i].containsPoint(x, y) && !DropDownOpen())
                hovered = index;
        }
        if (scrollBarRunner.Contains(x, y))
            Game1.SetFreeCursorDrag();

        if (hovered != hoveredRow)
        {
            hoveredRow = hovered;
            hoverMs = 0;
        }
        if (hoverText.Length == 0 && hoveredRow >= 0 && hoverMs >= 500 && tooltips.TryGetValue(rows[hoveredRow], out string? tip))
            hoverText = Game1.parseText(tip, Game1.smallFont, 600);

        upArrow.tryHover(x, y);
        downArrow.tryHover(x, y);
        scrollBar.tryHover(x, y);
    }

    public override void update(GameTime time)
    {
        base.update(time);
        if (hoveredRow >= 0)
            hoverMs += time.ElapsedGameTime.Milliseconds;

        if (pages[currentTab].Name == Pages.ItemsTab && rowHeld < 0 && !scrolling && ItemsPage.For(this).Update(time))
            BuildRows();

        // The list of where everyone is keeps itself up to date.
        if (pages[currentTab].Name == Pages.PeopleTab && rowHeld < 0 && !scrolling)
        {
            sinceRefreshMs += time.ElapsedGameTime.Milliseconds;
            if (sinceRefreshMs >= 1000)
            {
                sinceRefreshMs = 0;
                BuildRows();
            }
        }
    }

    /// <summary>Show a tab by its internal name. Returns false if this menu doesn't have it.</summary>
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

    /// <summary>The internal name of the tab that's showing.</summary>
    public string CurrentTabName => pages[currentTab].Name;

    protected override void cleanupBeforeExit()
    {
        foreach (OptionsElement row in rows)
            (row as KeybindRow)?.Cancel();
        ItemsPage.Leave();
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

        Game1.drawDialogueBox(xPositionOnScreen, yPositionOnScreen, width, height, speaker: false, drawOnlyBox: true);

        // Title on a scroll, in the empty space right of the tabs; or, when the tabs leave no room for it
        // (an add-on has added several), above them, if the screen has room there.
        int room = width - 64 * (pages.Count + 1) - 64;
        if (room >= SpriteText.getWidthOfString(Title) + 64)
            SpriteText.drawStringWithScrollCenteredAt(b, Title, xPositionOnScreen + 64 * (pages.Count + 1) + room / 2 + 16, yPositionOnScreen + 4);
        else if (yPositionOnScreen >= 72)
            SpriteText.drawStringWithScrollCenteredAt(b, Title, xPositionOnScreen + width / 2, yPositionOnScreen - 60);

        b.End();
        b.Begin(SpriteSortMode.FrontToBack, BlendState.AlphaBlend, SamplerState.PointClamp);
        for (int i = 0; i < tabs.Count; i++)
        {
            int lift = i == currentTab ? 8 : 0;
            pages[i].DrawIcon(b, new Vector2(tabs[i].bounds.X, tabs[i].bounds.Y + lift));
        }
        for (int i = 0; i < optionSlots.Count; i++)
        {
            int index = currentItemIndex + i;
            if (index >= 0 && index < rows.Count)
                rows[index].draw(b, optionSlots[i].bounds.X, optionSlots[i].bounds.Y, this);
        }
        b.End();
        b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp);

        if (rows.Count > VisibleSlots)
        {
            upArrow.draw(b);
            downArrow.draw(b);
            drawTextureBox(b, Game1.mouseCursors, new Rectangle(403, 383, 6, 6), scrollBarRunner.X, scrollBarRunner.Y, scrollBarRunner.Width, scrollBarRunner.Height, Color.White, 4f, drawShadow: false);
            scrollBar.draw(b);
        }

        if (Listening() is KeybindRow listening)
            listening.DrawOverlay(b);
        else
        {
            base.draw(b); // close button
            if (hoverText.Length > 0)
                drawHoverText(b, hoverText, Game1.smallFont);
        }

        // On the title screen the title menu draws the cursor.
        if (!titleMode)
            drawMouse(b);
    }
}
