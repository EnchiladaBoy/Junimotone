using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Junimotone.Core;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewModdingAPI.Utilities;
using StardewValley;

namespace Junimotone.Farming;

/// <summary>
/// The fields the player has marked for farming, and the mode they're marked in: drag a rectangle over the
/// ground to add a field, press the action button on one to remove it, Esc when done. The marks are kept
/// in the player's own data (as the test save's flag is), so they're saved with the save file and a
/// farmhand has their own.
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
        public Point? DragFrom;
        public SButton DragButton;
    }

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
            pair.Value.Marking = false;
            pair.Value.DragFrom = null;
        }
    }

    /// <summary>Start marking. Returns false (with a message) if this isn't a place or a moment for it.</summary>
    public bool Begin()
    {
        if (!Context.IsWorldReady || !Context.IsPlayerFree)
            return false;
        State state = states.Value;
        state.Marking = true;
        state.DragFrom = null;
        Game1.playSound("smallSelect");
        return true;
    }

    /// <summary>Stop marking.</summary>
    public void End()
    {
        State state = states.Value;
        if (!state.Marking)
            return;
        state.Marking = false;
        state.DragFrom = null;
        int fields = Here.Count;
        Game1.addHUDMessage(new HUDMessage(fields == 0 ? "No field marked here" : fields == 1 ? "1 field marked here" : $"{fields} fields marked here") { noIcon = true });
    }

    /// <summary>Unmark every field in the place the player is in.</summary>
    public void ForgetHere()
    {
        if (Game1.currentLocation is not { } place)
            return;
        Marks.Clear(NameOf(place));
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
        if (!Context.IsWorldReady || Game1.activeClickableMenu is not null || Game1.currentLocation is not { } place)
        {
            state.Marking = false;
            state.DragFrom = null;
            return false;
        }

        if (e.Button is SButton.Escape or SButton.ControllerB or SButton.ControllerStart or SButton.ControllerBack
            || (e.Button.TryGetKeyboard(out Microsoft.Xna.Framework.Input.Keys key) && Game1.options.doesInputListContain(Game1.options.menuButton, key)))
        {
            helper.Input.Suppress(e.Button);
            End();
            return true;
        }
        Point tile = Pointer(e.Cursor);
        if (e.Button.IsUseToolButton())
        {
            helper.Input.Suppress(e.Button);
            state.DragButton = e.Button;
            DragStart(tile);
            return true;
        }
        if (e.Button.IsActionButton())
        {
            helper.Input.Suppress(e.Button);
            RemoveAt(tile);
            return true;
        }
        return false;
    }

    /// <summary>A button came up: the end of a drag marks the field.</summary>
    public void OnButtonReleased(ButtonReleasedEventArgs e)
    {
        State state = states.Value;
        if (state.Marking && state.DragFrom is not null && e.Button == state.DragButton)
            DragEnd(Pointer(e.Cursor));
    }

    /// <summary>
    /// The tile being pointed at: under the mouse, or, with a controller (which has no pointer on the
    /// ground), the one the farmer is standing on, so a field is marked by holding the button and walking
    /// from one corner to the other.
    /// </summary>
    private static Point Pointer(ICursorPosition cursor) =>
        Game1.options.gamepadControls ? Game1.player.TilePoint : new Point((int)cursor.Tile.X, (int)cursor.Tile.Y);

    /*********
    ** What the buttons do
    *********/
    /// <summary>The tool button went down on a tile: a field starts there.</summary>
    public void DragStart(Point tile)
    {
        if (states.Value.Marking)
            states.Value.DragFrom = tile;
    }

    /// <summary>The tool button came up on a tile: the rectangle from where it went down is a field. Returns whether one was added.</summary>
    public bool DragEnd(Point tile)
    {
        State state = states.Value;
        if (!state.Marking || state.DragFrom is not Point from || Game1.currentLocation is not { } place)
            return false;
        state.DragFrom = null;
        if (!Marks.Add(NameOf(place), TileRect.FromCorners(from.X, from.Y, tile.X, tile.Y)))
            return false;
        Save();
        Game1.playSound("coin");
        return true;
    }

    /// <summary>The action button on a tile: the field there (the newest, if several overlap) is unmarked. Returns whether one was.</summary>
    public bool RemoveAt(Point tile)
    {
        State state = states.Value;
        if (!state.Marking || Game1.currentLocation is not { } place)
            return false;
        state.DragFrom = null;
        if (!Marks.RemoveAt(NameOf(place), tile.X, tile.Y))
            return false;
        Save();
        Game1.playSound("trashcan");
        return true;
    }

    /*********
    ** Drawing
    *********/
    /// <summary>Draw the fields over the ground: while marking, and (if the player wants) while the chores are done.</summary>
    public void DrawWorld(SpriteBatch batch)
    {
        State state = states.Value;
        if (!Context.IsWorldReady || Game1.currentLocation is not { } place)
            return;
        bool working = FarmPilot.ActiveHere && getConfig().Farming.ShowFields;
        if (!state.Marking && !working)
            return;

        int left = Game1.viewport.X / 64, top = Game1.viewport.Y / 64;
        int right = (Game1.viewport.X + Game1.viewport.Width) / 64 + 1, bottom = (Game1.viewport.Y + Game1.viewport.Height) / 64 + 1;
        foreach (TileRect field in Marks.In(NameOf(place)))
        {
            if (state.Marking)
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
            Outline(batch, field, Color.White * (state.Marking ? 0.9f : 0.45f));
        }

        // The field being dragged out.
        if (state.Marking && state.DragFrom is Point from)
        {
            Point to = Pointer(helper.Input.GetCursorPosition());
            TileRect drag = TileRect.FromCorners(from.X, from.Y, to.X, to.Y);
            Fill(batch, drag.X, drag.Y, drag.Width, drag.Height, Color.Yellow * 0.3f);
            Outline(batch, drag, Color.Yellow);
        }
    }

    /// <summary>While marking: a line at the top of the screen saying how.</summary>
    public void DrawHud(SpriteBatch batch)
    {
        if (!states.Value.Marking)
            return;
        string text = Game1.options.gamepadControls
            ? "Marking fields: hold the tool button and walk from one corner to the other. The action button removes the field you stand in. B when done."
            : "Marking fields: drag over the ground to add one, press the action button on one to remove it. Esc when done.";
        Vector2 size = Game1.smallFont.MeasureString(text);
        var at = new Vector2(Math.Max(16f, (Game1.uiViewport.Width - size.X) / 2f), 24f);
        batch.Draw(Game1.staminaRect, new Rectangle((int)at.X - 12, (int)at.Y - 8, (int)size.X + 24, (int)size.Y + 16), Color.Black * 0.6f);
        batch.DrawString(Game1.smallFont, text, at, Color.White);
    }

    private static void Fill(SpriteBatch batch, int tileX, int tileY, int tilesWide, int tilesHigh, Color colour)
    {
        Vector2 corner = Game1.GlobalToLocal(Game1.viewport, new Vector2(tileX * 64, tileY * 64));
        batch.Draw(Game1.staminaRect, new Rectangle((int)corner.X, (int)corner.Y, tilesWide * 64, tilesHigh * 64), colour);
    }

    private static void Outline(SpriteBatch batch, TileRect field, Color colour)
    {
        Vector2 corner = Game1.GlobalToLocal(Game1.viewport, new Vector2(field.X * 64, field.Y * 64));
        int x = (int)corner.X, y = (int)corner.Y, width = field.Width * 64, height = field.Height * 64;
        const int line = 4;
        batch.Draw(Game1.staminaRect, new Rectangle(x, y, width, line), colour);
        batch.Draw(Game1.staminaRect, new Rectangle(x, y + height - line, width, line), colour);
        batch.Draw(Game1.staminaRect, new Rectangle(x, y, line, height), colour);
        batch.Draw(Game1.staminaRect, new Rectangle(x + width - line, y, line, height), colour);
    }
}
