using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Junimotone.Core;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Menus;

namespace Junimotone.Farming;

/// <summary>What marking is for.</summary>
internal enum MarkMode
{
    /// <summary>Fields to farm: kept with the save, cleared and dug whenever the chores run.</summary>
    Fields,

    /// <summary>An area to clear once: as soon as it's marked it's cleared, and it isn't kept.</summary>
    ClearOnce,
}

/// <summary>
/// The fields the player has marked for farming, and the mode they're marked in. A rectangle is marked by
/// dragging over the ground, by clicking two corners, or by holding Control while the pointer slides
/// (<see cref="FieldGesture"/> has the rules); a bar at the top of the screen says so and has buttons for
/// what comes next. The same mode marks an area to clear once. The marks are kept in the player's own data
/// (as the test save's flag is), so they're saved with the save file and a farmhand has their own.
/// </summary>
internal sealed class FieldMarker
{
    /// <summary>Where the marks are kept on the player.</summary>
    public const string DataKey = "EnchiladaBoy.Junimotone/Fields";

    private sealed class State
    {
        public FieldMarks? Marks;
        public long Owner;
        public bool Marking;
        public MarkMode Mode;
        public readonly FieldGesture Gesture = new();

        /// <summary>The button or key that's being held to mark, or None.</summary>
        public SButton Held = SButton.None;

        /// <summary>Whether that button was kept from the game (which changes how its letting go is seen).</summary>
        public bool HeldSwallowed;

        /// <summary>Whether letting it go where it went down is a click (a button's is; Control's isn't).</summary>
        public bool HeldClicks;

        /// <summary>Whether the farmer is the pointer for this hold (a controller has none on the ground).</summary>
        public bool HeldByFarmer;

        /// <summary>The field the bar's "Clear it now" and "Remove" are about.</summary>
        public TileRect? Selected;
    }

    /// <summary>A button on the bar.</summary>
    private sealed class BarButton
    {
        public string Label = "";
        public string Key = "";
        public Action Press = () => { };
        public Rectangle Bounds;

        public string Text => Key.Length > 0 ? $"{Label}  ({Key})" : Label;
    }

    /// <summary>The bar at the top of the screen, laid out in the pixels the HUD is drawn in.</summary>
    private sealed class Bar
    {
        public Rectangle Panel;
        public string Title = "";
        public readonly List<string> Lines = new();
        public readonly List<BarButton> Buttons = new();
    }

    /// <summary>The colour of an area that's to be cleared. (Red: it shows on dirt and on grass, and says what it's for.)</summary>
    private static readonly Color ClearColour = new(235, 40, 40);

    private readonly PerScreen<State> states = new(() => new State());
    private readonly IModHelper helper;
    private readonly Func<ModConfig> getConfig;

    public FieldMarker(IModHelper helper, Func<ModConfig> getConfig)
    {
        this.helper = helper;
        this.getConfig = getConfig;
        Instance = this;
    }

    public static FieldMarker? Instance { get; private set; }

    /// <summary>This player's marks (read from their data the first time they're asked for).</summary>
    public FieldMarks Marks
    {
        get
        {
            State state = states.Value;
            long owner = Game1.player?.UniqueMultiplayerID ?? 0;
            if (state.Marks is null || state.Owner != owner)
            {
                string? saved = null;
                Game1.player?.modData.TryGetValue(DataKey, out saved);
                state.Marks = FieldMarks.Load(saved);
                state.Owner = owner;
            }
            return state.Marks;
        }
    }

    /// <summary>The name fields are filed under for a place.</summary>
    public static string NameOf(GameLocation place) => place.NameOrUniqueName;

    /// <summary>The fields marked where the player is.</summary>
    public IReadOnlyList<TileRect> Here =>
        Context.IsWorldReady && Game1.currentLocation is { } place ? Marks.In(NameOf(place)) : Array.Empty<TileRect>();

    /// <summary>Whether marking mode is on, on this screen.</summary>
    public bool Marking => states.Value.Marking;

    /// <summary>Whether what's being marked is an area to clear once (not a field to keep).</summary>
    public bool MarkingToClear => states.Value.Marking && states.Value.Mode == MarkMode.ClearOnce;

    /// <summary>The field the bar's buttons are about, if one is chosen.</summary>
    public TileRect? Selected => states.Value.Selected;

    /// <summary>Write the marks to the player's data, to be saved with the game.</summary>
    public void Save()
    {
        if (Game1.player is null)
            return;
        string text = Marks.Save();
        if (text.Length > 0)
            Game1.player.modData[DataKey] = text;
        else
            Game1.player.modData.Remove(DataKey);
    }

    /// <summary>Back at the title screen: these marks belonged to that save.</summary>
    public void Forget()
    {
        foreach (var pair in states.GetActiveValues())
        {
            pair.Value.Marks = null;
            Quit(pair.Value);
        }
    }

    /// <summary>Start marking fields. Returns false if this isn't a place or a moment for it.</summary>
    public bool Begin() => Begin(MarkMode.Fields);

    /// <summary>Start marking an area to clear once. Returns false if this isn't a place or a moment for it.</summary>
    public bool BeginClearing() => Begin(MarkMode.ClearOnce);

    private bool Begin(MarkMode mode)
    {
        if (!Context.IsWorldReady || !Context.IsPlayerFree)
            return false;
        State state = states.Value;
        Quit(state);
        state.Marking = true;
        state.Mode = mode;
        Game1.playSound("smallSelect");
        return true;
    }

    /// <summary>Stop marking.</summary>
    /// <param name="quiet">Say nothing (something else is about to speak: the chores starting).</param>
    public void End(bool quiet = false)
    {
        State state = states.Value;
        if (!state.Marking)
            return;
        MarkMode mode = state.Mode;
        Quit(state);
        if (quiet || mode == MarkMode.ClearOnce)
            return;
        int fields = Here.Count;
        Game1.addHUDMessage(new HUDMessage(fields == 0 ? "No field marked here" : fields == 1 ? "1 field marked here" : $"{fields} fields marked here") { noIcon = true });
    }

    /// <summary>The farming key while marking: fields are done with, and the chores start. (For an area to clear, it just backs out.)</summary>
    public void FinishAndStart()
    {
        State state = states.Value;
        if (!state.Marking)
            return;
        if (state.Mode == MarkMode.ClearOnce)
        {
            End();
            return;
        }
        End(quiet: true);
        FarmPilot.Instance?.Start();
    }

    private static void Quit(State state)
    {
        state.Marking = false;
        state.Gesture.Cancel();
        state.Held = SButton.None;
        state.Selected = null;
    }

    /// <summary>Unmark every field in the place the player is in.</summary>
    public void ForgetHere()
    {
        if (Game1.currentLocation is not { } place)
            return;
        Marks.Clear(NameOf(place));
        states.Value.Selected = null;
        Save();
    }

    /*********
    ** Input
    *********/
    /// <summary>A button went down. Returns true if marking mode took it (the game then doesn't get it).</summary>
    public bool OnButtonPressed(ButtonPressedEventArgs e)
    {
        State state = states.Value;
        if (!state.Marking)
            return false;
        if (!Context.IsWorldReady || Game1.activeClickableMenu is not null || Game1.currentLocation is null)
        {
            Quit(state);
            return false;
        }

        // Esc (or the menu key, or a controller's B): take back what's half marked, or else be done.
        if (e.Button is SButton.Escape or SButton.ControllerB or SButton.ControllerStart or SButton.ControllerBack
            || (e.Button.TryGetKeyboard(out Microsoft.Xna.Framework.Input.Keys key) && Game1.options.doesInputListContain(Game1.options.menuButton, key)))
        {
            helper.Input.Suppress(e.Button);
            if (!Cancel())
                End();
            return true;
        }

        // A click on the bar is for the bar, never for the ground behind it.
        if (e.Button == SButton.MouseLeft)
        {
            // (The bar is drawn in the interface's pixels, which aren't the world's when Zoom and UI Scale differ.)
            var at = new Vector2(Game1.getMouseX(ui_scale: true), Game1.getMouseY(ui_scale: true));
            Bar bar = Layout(state);
            if (bar.Panel.Contains((int)at.X, (int)at.Y))
            {
                helper.Input.Suppress(e.Button);
                foreach (BarButton button in bar.Buttons)
                {
                    if (button.Bounds.Contains((int)at.X, (int)at.Y))
                    {
                        Game1.playSound("smallSelect");
                        button.Press();
                        break;
                    }
                }
                return true;
            }
        }

        if (e.Button.IsUseToolButton())
        {
            // Kept from the game, so the farmer doesn't swing what's in hand at every field.
            helper.Input.Suppress(e.Button);
            Hold(state, e.Button, swallowed: true, clicks: true);
            return true;
        }
        if (e.Button is SButton.LeftControl or SButton.RightControl)
        {
            // Control held while the pointer slides: marking with nothing clicked.
            if (state.Held == SButton.None)
                Hold(state, e.Button, swallowed: false, clicks: false);
            return true;
        }
        if (e.Button.IsActionButton())
        {
            helper.Input.Suppress(e.Button);
            RemoveAt(e.Button.TryGetController(out _) ? Game1.player.TilePoint : MouseTile());
            return true;
        }
        return false;
    }

    private void Hold(State state, SButton button, bool swallowed, bool clicks)
    {
        state.Held = button;
        state.HeldSwallowed = swallowed;
        state.HeldClicks = clicks;
        state.HeldByFarmer = button.TryGetController(out _);
        HoldStart(state.HeldByFarmer ? Game1.player.TilePoint : MouseTile());
    }

    /// <summary>
    /// Once a tick: see whether what's held to mark has been let go.
    /// <para>
    /// This can't be left to SMAPI's "button released" event. A button kept from the game is reported as
    /// released on the very next tick, while it's still down (SMAPI works out what mods see after taking
    /// out what's been kept from the game). 1.11.0 went by that event, so every drag ended on the tile it
    /// began on. What does say when the button is really let go is <c>IsSuppressed</c>: SMAPI keeps a
    /// button suppressed for exactly as long as it's physically held.
    /// </para>
    /// </summary>
    public void Update()
    {
        State state = states.Value;
        if (!state.Marking)
            return;
        if (!Context.IsWorldReady || Game1.activeClickableMenu is not null || Game1.currentLocation is null)
        {
            Quit(state);
            return;
        }
        if (state.Held == SButton.None)
            return;
        bool down = state.HeldSwallowed ? helper.Input.IsSuppressed(state.Held) : helper.Input.IsDown(state.Held);
        if (down)
            return;
        bool clicks = state.HeldClicks;
        Point tile = state.HeldByFarmer ? Game1.player.TilePoint : MouseTile();
        state.Held = SButton.None;
        HoldEnd(tile, clicks);
    }

    private Point MouseTile()
    {
        Vector2 tile = helper.Input.GetCursorPosition().Tile;
        return new Point((int)tile.X, (int)tile.Y);
    }

    /// <summary>The tile being pointed at now: the mouse's, or the farmer's own while a controller is in use.</summary>
    private Point Pointer(State state) =>
        (state.Held != SButton.None ? state.HeldByFarmer : Game1.options.gamepadControls) ? Game1.player.TilePoint : MouseTile();

    /*********
    ** What the buttons do
    *********/
    /// <summary>Something was pressed with the pointer on a tile.</summary>
    public void HoldStart(Point tile)
    {
        State state = states.Value;
        if (state.Marking)
            state.Gesture.Press(tile.X, tile.Y);
    }

    /// <summary>What was pressed was let go with the pointer on a tile. Returns what that came to.</summary>
    public GestureKind HoldEnd(Point tile, bool clicks)
    {
        State state = states.Value;
        if (!state.Marking || Game1.currentLocation is not { } place)
            return GestureKind.None;
        string name = NameOf(place);
        FieldMarks marks = Marks;
        Func<int, int, TileRect?>? fieldAt = state.Mode == MarkMode.Fields ? (x, y) => marks.At(name, x, y) : null;
        GestureResult result = state.Gesture.Release(tile.X, tile.Y, fieldAt, clicks);
        switch (result.Kind)
        {
            case GestureKind.Corner:
                state.Selected = null;
                Game1.playSound("smallSelect");
                break;

            case GestureKind.Select:
                state.Selected = result.Rect;
                Game1.playSound("smallSelect");
                break;

            case GestureKind.Field when state.Mode == MarkMode.ClearOnce:
                // An area to clear once: it isn't kept, and the clearing starts now.
                End(quiet: true);
                FarmPilot.Instance?.StartClearing(result.Rect);
                break;

            case GestureKind.Field:
                if (marks.Add(name, result.Rect))
                {
                    Save();
                    Game1.playSound("coin");
                }
                // The field it's now part of (itself, or one that was there and holds it) is the chosen one.
                state.Selected = marks.At(name, result.Rect.X, result.Rect.Y);
                break;
        }
        return result.Kind;
    }

    /// <summary>A click on a tile: pressed and let go in the same place.</summary>
    public GestureKind Click(Point tile)
    {
        HoldStart(tile);
        return HoldEnd(tile, clicks: true);
    }

    /// <summary>Take back what's half marked (a corner, a hold). Returns whether there was anything.</summary>
    public bool Cancel()
    {
        State state = states.Value;
        state.Held = SButton.None;
        if (!state.Gesture.Cancel())
            return false;
        Game1.playSound("cancel");
        return true;
    }

    /// <summary>
    /// The action button on a tile: a corner that's waiting is taken back; otherwise the field there (the
    /// newest, if several overlap) is unmarked. Returns whether a field was.
    /// </summary>
    public bool RemoveAt(Point tile)
    {
        State state = states.Value;
        if (!state.Marking || Game1.currentLocation is not { } place)
            return false;
        if (Cancel() || state.Mode != MarkMode.Fields)
            return false;
        if (Marks.At(NameOf(place), tile.X, tile.Y) is not TileRect field)
            return false;
        return Remove(state, place, field);
    }

    private bool Remove(State state, GameLocation place, TileRect field)
    {
        if (!Marks.Remove(NameOf(place), field))
            return false;
        if (state.Selected == field)
            state.Selected = null;
        Save();
        Game1.playSound("trashcan");
        return true;
    }

    /// <summary>Press a button on the bar by its label (what a click on it does). Returns false if there's no such button now.</summary>
    public bool PressBar(string label)
    {
        State state = states.Value;
        if (!state.Marking)
            return false;
        foreach (BarButton button in Layout(state).Buttons)
        {
            if (button.Label == label)
            {
                button.Press();
                return true;
            }
        }
        return false;
    }

    /// <summary>Where a button on the bar is on screen (its middle, in the HUD's pixels), or null if it isn't there now.</summary>
    public Point? ButtonCentre(string label)
    {
        State state = states.Value;
        if (!state.Marking)
            return null;
        foreach (BarButton button in Layout(state).Buttons)
        {
            if (button.Label == label)
                return button.Bounds.Center;
        }
        return null;
    }

    /*********
    ** The bar
    *********/
    private Bar Layout(State state)
    {
        var bar = new Bar();
        GameLocation? place = Game1.currentLocation;
        // (A field that's gone can't stay chosen.)
        if (state.Selected is TileRect chosen && (place is null || !Contains(Marks.In(NameOf(place)), chosen)))
            state.Selected = null;

        bool pad = Game1.options.gamepadControls;
        string rightClick = Constants.TargetPlatform == GamePlatform.Mac ? "Right-click (two fingers on a trackpad)" : "Right-click";
        bar.Title = state.Mode == MarkMode.ClearOnce ? "Clear an area" : "Mark a field";
        if (state.Gesture.Corner is not null)
        {
            // One corner is set: the only things to do are to set the other, or to take this one back.
            bar.Lines.Add(state.Mode == MarkMode.ClearOnce ? "Now click the opposite corner. It starts clearing at once." : "Now click the opposite corner.");
            bar.Buttons.Add(new BarButton { Label = "Take the corner back", Key = pad ? "B" : "Esc", Press = () => Cancel() });
        }
        else if (state.Mode == MarkMode.ClearOnce)
        {
            if (pad)
                bar.Lines.Add("Hold the tool button and walk from one corner to the other. It starts when you let go.");
            else
                bar.Lines.Add("Drag over the area, or click two of its corners. It starts clearing at once.");
            bar.Buttons.Add(new BarButton { Label = "Cancel", Key = pad ? "B" : "Esc", Press = () => End() });
        }
        else
        {
            if (pad)
                bar.Lines.Add("Hold the tool button and walk from one corner to the other. The action button removes the field you stand in.");
            else
            {
                bar.Lines.Add("Drag over the ground, or click two corners.");
                bar.Lines.Add($"Click a field to choose it. {rightClick} removes one.");
            }
            string farmKey = getConfig().FarmKey.IsBound ? getConfig().FarmKey.ToString() : "";
            bar.Buttons.Add(new BarButton { Label = "Start farming", Key = farmKey, Press = FinishAndStart });
            if (state.Selected is TileRect field && place is not null)
            {
                bar.Buttons.Add(new BarButton
                {
                    Label = "Clear it now",
                    Press = () =>
                    {
                        End(quiet: true);
                        FarmPilot.Instance?.StartClearing(field);
                    },
                });
                bar.Buttons.Add(new BarButton { Label = "Remove", Press = () => Remove(state, place, field) });
            }
            bar.Buttons.Add(new BarButton { Label = "Done", Key = pad ? "B" : "Esc", Press = () => End() });
        }

        // Sizes: the text, then a row of buttons under it, in a box in the middle of the top edge.
        SpriteFont font = Game1.smallFont;
        const int edge = 28, gap = 12, buttonPadX = 18, buttonPadY = 10;
        float lineHeight = font.MeasureString("Xg").Y;
        float textWidth = font.MeasureString(bar.Title).X;
        foreach (string line in bar.Lines)
            textWidth = Math.Max(textWidth, font.MeasureString(line).X);
        int buttonsWidth = 0, buttonHeight = (int)lineHeight + buttonPadY * 2;
        foreach (BarButton button in bar.Buttons)
        {
            button.Bounds = new Rectangle(0, 0, (int)font.MeasureString(button.Text).X + buttonPadX * 2, buttonHeight);
            buttonsWidth += button.Bounds.Width + (buttonsWidth > 0 ? gap : 0);
        }
        int width = (int)Math.Max(textWidth, buttonsWidth) + edge * 2;
        int height = edge * 2 + (int)(lineHeight * (1 + bar.Lines.Count)) + gap + buttonHeight;
        // In the middle of the top edge, or as near it as the clock in the corner leaves room for.
        const int clock = 316;
        int middle = (Game1.uiViewport.Width - width) / 2;
        bar.Panel = new Rectangle(Math.Max(8, Math.Min(middle, Game1.uiViewport.Width - clock - width)), 12, width, height);

        int x = bar.Panel.X + (width - buttonsWidth) / 2, y = bar.Panel.Bottom - edge - buttonHeight;
        foreach (BarButton button in bar.Buttons)
        {
            button.Bounds = new Rectangle(x, y, button.Bounds.Width, buttonHeight);
            x += button.Bounds.Width + gap;
        }
        return bar;
    }

    private static bool Contains(IReadOnlyList<TileRect> fields, TileRect field)
    {
        foreach (TileRect other in fields)
        {
            if (other == field)
                return true;
        }
        return false;
    }

    /*********
    ** Drawing
    *********/
    /// <summary>Draw over the ground: the fields while marking (and, if the player wants, while the chores are done), and what's being marked or cleared.</summary>
    public void DrawWorld(SpriteBatch batch)
    {
        State state = states.Value;
        if (!Context.IsWorldReady || Game1.currentLocation is not { } place)
            return;
        bool working = FarmPilot.ActiveHere && getConfig().Farming.ShowFields;
        if (!state.Marking && !working)
            return;

        // An area being cleared once: just its outline.
        if (working && FarmPilot.ClearingHere is TileRect clearing)
        {
            Outline(batch, clearing, ClearColour * 0.8f, 4);
            return;
        }

        int left = Game1.viewport.X / 64, top = Game1.viewport.Y / 64;
        int right = (Game1.viewport.X + Game1.viewport.Width) / 64 + 1, bottom = (Game1.viewport.Y + Game1.viewport.Height) / 64 + 1;
        bool fields = state.Marking && state.Mode == MarkMode.Fields;
        foreach (TileRect field in Marks.In(NameOf(place)))
        {
            if (fields)
            {
                for (int y = Math.Max(top, field.Y); y < Math.Min(bottom, field.Bottom); y++)
                {
                    for (int x = Math.Max(left, field.X); x < Math.Min(right, field.Right); x++)
                    {
                        bool farmable = FarmScanner.Farmable(place, x, y) && place.getBuildingAt(new Vector2(x, y)) is null;
                        Fill(batch, x, y, 1, 1, (farmable ? Color.LimeGreen : Color.Red) * 0.28f);
                    }
                }
            }
            bool chosen = fields && state.Selected == field;
            Outline(batch, field, chosen ? Color.Gold : Color.White * (fields ? 0.9f : 0.45f), chosen ? 8 : 4);
        }

        // The rectangle being marked.
        if (state.Marking)
        {
            Point to = Pointer(state);
            if (state.Gesture.Preview(to.X, to.Y) is TileRect preview)
            {
                Color colour = state.Mode == MarkMode.ClearOnce ? ClearColour : Color.Yellow;
                Fill(batch, preview.X, preview.Y, preview.Width, preview.Height, colour * 0.3f);
                Outline(batch, preview, colour, 4);
            }
        }
    }

    /// <summary>While marking: the bar at the top of the screen that says how, with buttons for what comes next.</summary>
    public void DrawHud(SpriteBatch batch)
    {
        State state = states.Value;
        if (!state.Marking || !Context.IsWorldReady || Game1.activeClickableMenu is not null)
            return;
        Bar bar = Layout(state);
        SpriteFont font = Game1.smallFont;
        float lineHeight = font.MeasureString("Xg").Y;
        IClickableMenu.drawTextureBox(batch, bar.Panel.X, bar.Panel.Y, bar.Panel.Width, bar.Panel.Height, Color.White);

        float y = bar.Panel.Y + 28;
        Utility.drawBoldText(batch, bar.Title, font, new Vector2(bar.Panel.X + (bar.Panel.Width - font.MeasureString(bar.Title).X) / 2f, y), Game1.textColor);
        foreach (string line in bar.Lines)
        {
            y += lineHeight;
            Utility.drawTextWithShadow(batch, line, font, new Vector2(bar.Panel.X + (bar.Panel.Width - font.MeasureString(line).X) / 2f, y), Game1.textColor, 1f, 0.1f);
        }

        int mouseX = Game1.getMouseX(ui_scale: true), mouseY = Game1.getMouseY(ui_scale: true);
        foreach (BarButton button in bar.Buttons)
        {
            bool hover = button.Bounds.Contains(mouseX, mouseY);
            IClickableMenu.drawTextureBox(batch, Game1.mouseCursors, new Rectangle(432, 439, 9, 9), button.Bounds.X, button.Bounds.Y, button.Bounds.Width, button.Bounds.Height,
                hover ? Color.Wheat : Color.White, 4f, drawShadow: hover);
            Utility.drawTextWithShadow(batch, button.Text, font, new Vector2(button.Bounds.X + 18, button.Bounds.Y + 10), Game1.textColor, 1f, 0.1f);
        }
    }

    private static void Fill(SpriteBatch batch, int tileX, int tileY, int tilesWide, int tilesHigh, Color colour)
    {
        Vector2 corner = Game1.GlobalToLocal(Game1.viewport, new Vector2(tileX * 64, tileY * 64));
        batch.Draw(Game1.staminaRect, new Rectangle((int)corner.X, (int)corner.Y, tilesWide * 64, tilesHigh * 64), colour);
    }

    private static void Outline(SpriteBatch batch, TileRect field, Color colour, int line)
    {
        Vector2 corner = Game1.GlobalToLocal(Game1.viewport, new Vector2(field.X * 64, field.Y * 64));
        int x = (int)corner.X, y = (int)corner.Y, width = field.Width * 64, height = field.Height * 64;
        batch.Draw(Game1.staminaRect, new Rectangle(x, y, width, line), colour);
        batch.Draw(Game1.staminaRect, new Rectangle(x, y + height - line, width, line), colour);
        batch.Draw(Game1.staminaRect, new Rectangle(x, y, line, height), colour);
        batch.Draw(Game1.staminaRect, new Rectangle(x + width - line, y, line, height), colour);
    }
}
