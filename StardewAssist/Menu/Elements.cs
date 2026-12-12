using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Menus;

namespace StardewAssist.Menu;

/// <summary>
/// The menu's rows. Each one is the game's own options element (so it looks, sounds and handles input
/// exactly like the Options tab), with <see cref="CustomOption"/> as its option ID so the game's
/// <see cref="Options"/> ignores it, and a getter/setter that reads and writes our settings instead.
/// </summary>
internal static class Rows
{
    /// <summary>
    /// Option ID for our rows. The game's option methods do nothing for IDs they don't know. Never -1: the
    /// game draws -1 as a section header.
    /// </summary>
    public const int CustomOption = -999;
}

/// <summary>A row that shows a setting and re-reads it each time it's drawn (a hotkey may have changed it).</summary>
internal interface ISyncedRow
{
    void Sync();
}

/// <summary>An on/off setting.</summary>
internal sealed class CheckboxRow : OptionsCheckbox, ISyncedRow
{
    private readonly Func<bool> get;
    private readonly Action<bool> set;
    private readonly Func<bool>? enabled;

    public CheckboxRow(string label, Func<bool> get, Action<bool> set, Func<bool>? enabled = null)
        : base(label, Rows.CustomOption)
    {
        this.get = get;
        this.set = set;
        this.enabled = enabled;
        Sync();
    }

    public void Sync()
    {
        isChecked = get();
        greyedOut = enabled is not null && !enabled();
    }

    public override void receiveLeftClick(int x, int y)
    {
        if (greyedOut)
            return;
        base.receiveLeftClick(x, y); // plays the click and flips isChecked
        set(isChecked);
    }

    public override void draw(SpriteBatch b, int slotX, int slotY, IClickableMenu? context = null)
    {
        Sync();
        base.draw(b, slotX, slotY, context);
    }
}

/// <summary>A number setting on the game's slider, with the value shown in the label.</summary>
internal sealed class SliderRow : OptionsSlider, ISyncedRow
{
    private readonly string name;
    private readonly int min;
    private readonly int max;
    private readonly int step;
    private readonly Func<int> get;
    private readonly Action<int> set;
    private readonly Func<int, string> format;
    private readonly Func<bool>? enabled;

    public SliderRow(string name, int min, int max, int step, Func<int> get, Action<int> set, Func<int, string> format, Func<bool>? enabled = null)
        : base(name, Rows.CustomOption)
    {
        this.name = name;
        this.min = min;
        this.max = Math.Max(min + 1, max);
        this.step = Math.Max(1, step);
        this.get = get;
        this.set = set;
        this.format = format;
        this.enabled = enabled;
        Sync();
    }

    public void Sync()
    {
        int current = Math.Clamp(get(), min, max);
        value = (int)Math.Round((current - min) * 100.0 / (max - min));
        label = $"{name}: {format(current)}";
        greyedOut = enabled is not null && !enabled();
    }

    public override void leftClickHeld(int x, int y)
    {
        if (greyedOut)
            return;
        base.leftClickHeld(x, y);
        Apply();
    }

    public override void receiveKeyPress(Keys key)
    {
        if (greyedOut)
            return;
        int before = value;
        base.receiveKeyPress(key); // gamepad left/right moves the knob by 10
        if (value != before)
        {
            // Make sure each press changes the setting by at least one step.
            int current = get();
            int next = Apply();
            if (next == current)
                Set(current + Math.Sign(value - before) * step);
        }
    }

    public override void draw(SpriteBatch b, int slotX, int slotY, IClickableMenu? context = null)
    {
        Sync(); // also snaps the knob to whole steps while dragging
        base.draw(b, slotX, slotY, context);
    }

    private int Apply()
    {
        double raw = min + value / 100.0 * (max - min);
        int snapped = min + (int)Math.Round((raw - min) / step) * step;
        return Set(snapped);
    }

    private int Set(int newValue)
    {
        newValue = Math.Clamp(newValue, min, max);
        if (newValue != get())
            set(newValue);
        label = $"{name}: {format(newValue)}";
        return newValue;
    }
}

/// <summary>A choice from a short list, as the game's drop-down.</summary>
internal sealed class DropDownRow : OptionsDropDown, ISyncedRow
{
    private readonly Func<string> get;
    private readonly Action<string> set;
    private readonly Func<bool>? enabled;

    public DropDownRow(string label, IReadOnlyList<(string Value, string Label)> choices, Func<string> get, Action<string> set, Func<bool>? enabled = null)
        : base(label, Rows.CustomOption)
    {
        this.get = get;
        this.set = set;
        this.enabled = enabled;
        foreach ((string value, string text) in choices)
        {
            dropDownOptions.Add(value);
            dropDownDisplayOptions.Add(text);
        }
        RecalculateBounds();
        Sync();
    }

    public bool IsOpen => selected == this;

    public void Sync()
    {
        if (!IsOpen)
            selectedOption = Math.Max(0, dropDownOptions.IndexOf(get()));
        greyedOut = enabled is not null && !enabled();
    }

    public override void leftClickReleased(int x, int y)
    {
        if (greyedOut)
            return;
        base.leftClickReleased(x, y); // commits or reverts selectedOption
        Commit();
    }

    public override void receiveKeyPress(Keys key)
    {
        if (greyedOut)
            return;
        bool wasOpen = IsOpen;
        base.receiveKeyPress(key);
        if (!wasOpen)
            Commit(); // gamepad left/right cycles the choice directly
    }

    public override void draw(SpriteBatch b, int slotX, int slotY, IClickableMenu? context = null)
    {
        Sync();
        base.draw(b, slotX, slotY, context);
    }

    private void Commit()
    {
        if (selectedOption >= 0 && selectedOption < dropDownOptions.Count && dropDownOptions[selectedOption] != get())
            set(dropDownOptions[selectedOption]);
    }
}

/// <summary>A choice from a long list, as the game's &lt; value &gt; selector (a drop-down that long wouldn't fit on screen).</summary>
internal sealed class SelectorRow : OptionsPlusMinus, ISyncedRow
{
    private readonly Func<string> get;
    private readonly Action<string> set;

    public SelectorRow(string label, IReadOnlyList<(string Value, string Label)> choices, Func<string> get, Action<string> set)
        : base(label, Rows.CustomOption, Values(choices, false), Values(choices, true))
    {
        this.get = get;
        this.set = set;
        Sync();
    }

    public void Sync() => selected = Math.Max(0, options.IndexOf(get()));

    public override void receiveLeftClick(int x, int y)
    {
        int before = selected;
        base.receiveLeftClick(x, y);
        if (selected != before && selected >= 0 && selected < options.Count)
            set(options[selected]);
    }

    public override void draw(SpriteBatch b, int slotX, int slotY, IClickableMenu? context = null)
    {
        Sync();
        base.draw(b, slotX, slotY, context);
    }

    private static List<string> Values(IReadOnlyList<(string Value, string Label)> choices, bool labels)
    {
        var list = new List<string>(choices.Count);
        foreach ((string value, string label) in choices)
            list.Add(labels ? label : value);
        return list;
    }
}

/// <summary>A button that runs an action.</summary>
internal sealed class ButtonRow : OptionsButton
{
    public ButtonRow(string label, Action action)
        : base(label, action)
    {
    }
}

/// <summary>A paragraph of explanation (one or two lines; longer text is split over several rows by the page builder).</summary>
internal sealed class NoteRow : OptionsElement
{
    public NoteRow(string text)
        : base(text, 32, 8, 0, 0, Rows.CustomOption)
    {
    }

    public override void draw(SpriteBatch b, int slotX, int slotY, IClickableMenu? context = null)
    {
        Utility.drawTextWithShadow(b, label, Game1.smallFont, new Vector2(slotX + bounds.X, slotY + bounds.Y), Game1.textColor, 1f, 0.1f);
    }
}

/// <summary>
/// A key binding, drawn like the game's control rows ("Label: key" with the Set button on the right).
/// Unlike the game's, it accepts any button SMAPI knows (keyboard, mouse side buttons, controller), so
/// the menu feeds it SMAPI button presses while it's listening.
/// </summary>
internal sealed class KeybindRow : OptionsElement
{
    private static readonly Rectangle SetButtonSource = new(294, 428, 21, 11);

    private readonly string name;
    private readonly Func<KeybindList> get;
    private readonly Action<KeybindList> set;
    private readonly Func<SButton, bool> inUse;
    private readonly Rectangle setButtonBounds;
    private string message = "";

    /// <param name="inUse">Whether a button is already bound to one of the mod's other actions.</param>
    public KeybindRow(string name, int slotWidth, Func<KeybindList> get, Action<KeybindList> set, Func<SButton, bool> inUse)
        : base(name, -1, -1, slotWidth + 1, 44, Rows.CustomOption)
    {
        this.name = name;
        this.get = get;
        this.set = set;
        this.inUse = inUse;
        setButtonBounds = new Rectangle(slotWidth - 112, 11, 84, 44);
    }

    /// <summary>Waiting for the player to press the new button.</summary>
    public bool Listening { get; private set; }

    public override void receiveLeftClick(int x, int y)
    {
        if (greyedOut || Listening || !setButtonBounds.Contains(x, y))
            return;
        Listening = true;
        message = Game1.content.LoadString("Strings\\StringsFromCSFiles:OptionsElement.cs.11225");
        Game1.playSound("breathin");
    }

    /// <summary>Handle a button press while listening. Returns true if it was used.</summary>
    public bool ReceiveButton(SButton button)
    {
        if (!Listening)
            return false;
        if (button is SButton.Escape or SButton.ControllerB or SButton.ControllerBack)
        {
            Listening = false;
            Game1.playSound("bigDeSelect");
            return true;
        }
        // Left/right click would make the menu unusable if bound.
        if (button is SButton.MouseLeft or SButton.MouseRight)
            return true;
        if (get().Keybinds.Length == 1 && get().Keybinds[0].Buttons.Length == 1 && get().Keybinds[0].Buttons[0] == button)
        {
            Listening = false;
            Game1.playSound("coin");
            return true;
        }
        if (inUse(button))
        {
            message = Game1.content.LoadString("Strings\\StringsFromCSFiles:OptionsElement.cs.11228");
            Game1.playSound("cancel");
            return true;
        }
        set(KeybindList.ForSingle(button));
        Listening = false;
        Game1.playSound("coin");
        return true;
    }

    /// <summary>Stop listening without changing anything.</summary>
    public void Cancel() => Listening = false;

    public override void draw(SpriteBatch b, int slotX, int slotY, IClickableMenu? context = null)
    {
        string keys = get().IsBound ? get().ToString() : "-";
        Utility.drawTextWithShadow(b, $"{name}: {keys}", Game1.dialogueFont, new Vector2(bounds.X + slotX, bounds.Y + slotY), Game1.textColor * (greyedOut ? 0.33f : 1f), 1f, 0.15f);
        Utility.drawWithShadow(b, Game1.mouseCursors, new Vector2(setButtonBounds.X + slotX, setButtonBounds.Y + slotY), SetButtonSource, Color.White * (greyedOut ? 0.33f : 1f), 0f, Vector2.Zero, 4f, flipped: false, 0.15f);
    }

    /// <summary>While listening: dim the screen and show "Press a key..." (the menu draws this last, over everything).</summary>
    public void DrawOverlay(SpriteBatch b)
    {
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height), new Rectangle(0, 0, 1, 1), Color.Black * 0.75f, 0f, Vector2.Zero, SpriteEffects.None, 0.999f);
        b.DrawString(Game1.dialogueFont, message, Utility.getTopLeftPositionForCenteringOnScreen(192, 64), Color.White, 0f, Vector2.Zero, 1f, SpriteEffects.None, 0.9999f);
    }

    public Rectangle SetButtonBounds => setButtonBounds;
}
