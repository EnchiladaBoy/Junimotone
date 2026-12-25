using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;

namespace Junimotone.Menu;

/// <summary>
/// One line of a page. What it does is on its right-hand side, so that everything on a page lines up. Points
/// and rectangles are counted from the row's own top left corner.
/// </summary>
internal abstract class MenuRow
{
    /// <summary>From the row's edges to what's in it.</summary>
    protected const int Edge = 12;

    protected MenuRow(string label, int width, bool sub = false)
    {
        Label = label;
        Width = width;
        Sub = sub;
    }

    public string Label { get; protected set; }

    /// <summary>What it does, for the panel on the right.</summary>
    public string Help { get; set; } = "";

    /// <summary>Belongs to the setting above it: drawn a step in.</summary>
    public bool Sub { get; }

    public int Width { get; }

    public virtual int Height => 44;

    /// <summary>The spots a controller can stand on, left to right. None: the row is only to be read.</summary>
    public virtual IReadOnlyList<Rectangle> Spots => Array.Empty<Rectangle>();

    /// <summary>Whether the whole line lights up when it's pointed at.</summary>
    public virtual bool Glows => Spots.Count > 0;

    /// <summary>The spot a controller comes to first.</summary>
    public virtual int FirstSpot => 0;

    /// <summary>How much room the label has. (More than it needs, or it's cut off.)</summary>
    public virtual int LabelRoom => Width - LabelX - Edge;

    /// <summary>Its name, if that's one from outside (another mod's, or another language's) that's too long for the line. Empty if it isn't cut off.</summary>
    public virtual string NameInFull => "";

    protected int LabelX => Edge + (Sub ? 28 : 0);

    /// <param name="at">Where on the row.</param>
    /// <param name="byPad">It was a controller's button, on the spot it was on (and not a pointer that happened to be there).</param>
    public virtual void Click(Point at, bool byPad)
    {
    }

    /// <summary>Each tick that the button stays down after a click on this row.</summary>
    public virtual void Hold(Point at)
    {
    }

    /// <summary>A controller's left (-1) or right (1) on a value. Returns false if there's no value to change here.</summary>
    public virtual bool Nudge(int by) => false;

    /// <summary>The title and the text to show about what's at a point of the row.</summary>
    public virtual (string Title, string Text) About(Point at) => (Label, Help);

    /// <summary>Draw something else than text about it in the panel on the right. Returns false for just the text.</summary>
    public virtual bool DrawAbout(SpriteBatch b, Rectangle panel) => false;

    public abstract void Draw(SpriteBatch b, Rectangle at, bool hot);

    protected void DrawLabel(SpriteBatch b, Rectangle at, bool on = true) => DrawLabel(b, at, at.Center.Y, on);

    protected void DrawLabel(SpriteBatch b, Rectangle at, int middle, bool on) =>
        Look.Line(b, Look.Fit(Label, LabelRoom), at.X + LabelX, middle, Look.Ink * (on ? 1f : 0.4f));

    /// <summary>A part of the row, where it is on screen.</summary>
    protected static Rectangle On(Rectangle at, Rectangle part) => new(at.X + part.X, at.Y + part.Y, part.Width, part.Height);

    protected static bool Hot(Rectangle at, Rectangle part) => On(at, part).Contains(Look.Pointer);
}

/// <summary>The name of a group of settings, with a line behind it.</summary>
internal sealed class HeaderRow : MenuRow
{
    public HeaderRow(string label, int width)
        : base(label, width)
    {
    }

    public override int Height => 48;

    public override void Draw(SpriteBatch b, Rectangle at, bool hot)
    {
        Look.Bold(b, Label, at.X + Edge, at.Y + 14, Look.Accent);
        int x = at.X + Edge + Look.Wide(Label) + 16;
        Look.Rule(b, x, at.Y + 28, at.Right - Edge - x);
    }
}

/// <summary>A paragraph.</summary>
internal sealed class NoteRow : MenuRow
{
    public NoteRow(string text, int width)
        : base(text, width)
    {
    }

    public override int Height => Look.ParagraphsHeight(Label, Width - Edge * 2) + 16;

    public override void Draw(SpriteBatch b, Rectangle at, bool hot) =>
        Look.Paragraphs(b, Label, at.X + Edge, at.Y + 8, Width - Edge * 2, Look.Faint);
}

/// <summary>An on/off setting. A click anywhere on the line changes it.</summary>
internal sealed class CheckboxRow : MenuRow
{
    private readonly Func<bool> get;
    private readonly Action<bool> set;
    private readonly Func<bool>? enabled;
    private readonly Rectangle box;

    public CheckboxRow(string label, int width, Func<bool> get, Action<bool> set, Func<bool>? enabled = null, bool sub = false)
        : base(label, width, sub)
    {
        this.get = get;
        this.set = set;
        this.enabled = enabled;
        box = new Rectangle(width - Edge - 36, 4, 36, 36);
        Spots = new[] { box };
    }

    private bool IsOn => enabled?.Invoke() ?? true;

    public bool Ticked => get();

    public override IReadOnlyList<Rectangle> Spots { get; }

    public override int LabelRoom => box.X - 16 - LabelX;

    public override void Click(Point at, bool byPad)
    {
        if (!IsOn)
            return;
        Game1.playSound("drumkit6");
        set(!get());
    }

    public override void Draw(SpriteBatch b, Rectangle at, bool hot)
    {
        DrawLabel(b, at, IsOn);
        Look.Tick(b, On(at, box), get(), IsOn);
    }
}

/// <summary>A number, on a slider, with what it stands for next to it.</summary>
internal sealed class SliderRow : MenuRow
{
    private const int KnobWidth = 40;
    private static readonly Rectangle Track = new(403, 383, 6, 6);
    private static readonly Rectangle Knob = new(420, 441, 10, 6);

    private readonly int min, max, step;
    private readonly Func<int> get;
    private readonly Action<int> set;
    private readonly Func<int, string> format;
    private readonly Func<bool>? enabled;
    private readonly Rectangle track;
    private bool sliding;

    public SliderRow(string label, int width, int min, int max, int step, Func<int> get, Action<int> set, Func<int, string> format, Func<bool>? enabled = null, bool sub = false)
        : base(label, width, sub)
    {
        this.min = min;
        this.max = Math.Max(min + 1, max);
        this.step = Math.Max(1, step);
        this.get = get;
        this.set = set;
        this.format = format;
        this.enabled = enabled;
        int length = width >= 500 ? 144 : 104;
        track = new Rectangle(width - Edge - length, 10, length, 24);
        int valueRoom = Enumerable.Range(0, (this.max - min) / this.step + 1).Max(i => Look.Wide(format(min + i * this.step)));
        // (A controller stands on the value: pressing A on the slider itself would move it.)
        valueRoom = Math.Max(valueRoom, 48);
        Spots = new[] { new Rectangle(track.X - 16 - valueRoom, 4, valueRoom, 36) };
    }

    private bool IsOn => enabled?.Invoke() ?? true;

    private int Value => Math.Clamp(get(), min, max);

    /// <summary>Where the slider is on the line.</summary>
    public Rectangle TrackBounds => track;

    public override IReadOnlyList<Rectangle> Spots { get; }

    public override int LabelRoom => track.X - 32 - Look.Wide(format(Value)) - LabelX;

    public override void Click(Point at, bool byPad)
    {
        sliding = at.X >= track.X - 8;
        Hold(at);
    }

    public override void Hold(Point at)
    {
        if (!sliding || !IsOn)
            return;
        float share = Math.Clamp((at.X - track.X - KnobWidth / 2f) / (track.Width - KnobWidth), 0f, 1f);
        Set(min + (int)Math.Round(share * (max - min) / step) * step);
    }

    public override bool Nudge(int by)
    {
        // (A long slider goes in tenths, so that it isn't a hundred presses.)
        if (IsOn)
            Set(Value + by * step * Math.Max(1, (max - min) / step / 20));
        return true;
    }

    private void Set(int value)
    {
        value = Math.Clamp(value, min, max);
        if (value != get())
            set(value);
    }

    public override void Draw(SpriteBatch b, Rectangle at, bool hot)
    {
        bool on = IsOn;
        DrawLabel(b, at, on);
        string value = format(Value);
        Rectangle bar = On(at, track);
        Look.Line(b, value, bar.X - 16 - Look.Wide(value), at.Center.Y, Look.Accent * (on ? 1f : 0.4f));
        StardewValley.Menus.IClickableMenu.drawTextureBox(b, Game1.mouseCursors, Track, bar.X, bar.Y, bar.Width, bar.Height, Color.White * (on ? 1f : 0.4f), 4f, drawShadow: false);
        b.Draw(Game1.mouseCursors, new Vector2(bar.X + (int)((bar.Width - KnobWidth) * (float)(Value - min) / (max - min)), bar.Y), Knob, Color.White * (on ? 1f : 0.4f), 0f, Vector2.Zero, 4f, SpriteEffects.None, 0.5f);
    }
}

/// <summary>
/// One of several. When they fit they're all there to click, side by side; when they don't, there are arrows
/// to step through them (kept down, they go on stepping), and a click on the one that's showing takes the next.
/// Where there isn't even room for that, they go on a line of their own under the label.
/// </summary>
internal sealed class ChoiceRow : MenuRow
{
    private const int ArrowWidth = 40;

    private readonly IReadOnlyList<(string Value, string Label)> choices;
    private readonly Func<string> get;
    private readonly Action<string> set;
    private readonly Func<bool>? enabled;
    private readonly Rectangle[] parts;
    private readonly bool sideBySide, below;
    private int held;

    public ChoiceRow(string label, int width, IReadOnlyList<(string Value, string Label)> choices, Func<string> get, Action<string> set, Func<bool>? enabled = null, bool sub = false)
        : base(label, width, sub)
    {
        this.choices = choices;
        this.get = get;
        this.set = set;
        this.enabled = enabled;
        int room = width - LabelX - Look.Wide(label) - 24 - Edge;
        int[] widths = choices.Select(choice => Look.Wide(choice.Label) + 20).ToArray();
        sideBySide = choices.Count <= 4 && widths.Sum() <= room;
        if (sideBySide)
        {
            parts = new Rectangle[choices.Count];
            int x = width - Edge - widths.Sum();
            for (int i = 0; i < parts.Length; i++)
            {
                parts[i] = new Rectangle(x, 4, widths[i], 40);
                x += widths[i];
            }
        }
        else
        {
            // (The widest choice sets the width, so that the arrows stay put.)
            int middle = Math.Max(80, widths.Max());
            below = middle + ArrowWidth * 2 > room;
            middle = Math.Min(middle, width - Edge * 2 - ArrowWidth * 2);
            int x = width - Edge - middle - ArrowWidth * 2, y = below ? 40 : 4;
            parts = new[] { new Rectangle(x, y, ArrowWidth, 40), new Rectangle(x + ArrowWidth, y, middle, 40), new Rectangle(x + ArrowWidth + middle, y, ArrowWidth, 40) };
        }
    }

    private bool IsOn => enabled?.Invoke() ?? true;

    public int Chosen
    {
        get
        {
            string value = get();
            for (int i = 0; i < choices.Count; i++)
            {
                if (choices[i].Value == value)
                    return i;
            }
            return 0;
        }
    }

    public override int Height => below ? 84 : 48;

    /// <summary>What there is to click, left to right: the choices, or an arrow, the choice that's showing and an arrow.</summary>
    public IReadOnlyList<Rectangle> Parts => parts;

    public bool SideBySide => sideBySide;

    public override IReadOnlyList<Rectangle> Spots => new[] { sideBySide ? parts[Chosen] : parts[1] };

    public override int LabelRoom => (below ? Width : parts[0].X) - 16 - LabelX;

    public override void Click(Point at, bool byPad)
    {
        held = 0;
        if (!IsOn)
            return;
        int part = Array.FindIndex(parts, p => p.Contains(at));
        if (part < 0)
            return;
        if (sideBySide)
            Take(part == Chosen && byPad ? (part + 1) % choices.Count : part);
        else
            Take(part == 1 ? (Chosen + 1) % choices.Count : Chosen + (part == 0 ? -1 : 1));
    }

    public override void Hold(Point at)
    {
        if (sideBySide || !IsOn || ++held < 30 || held % 5 != 0)
            return;
        if (parts[0].Contains(at))
            Take(Chosen - 1);
        else if (parts[2].Contains(at))
            Take(Chosen + 1);
    }

    public override bool Nudge(int by)
    {
        if (IsOn)
            Take(Chosen + by);
        return true;
    }

    private void Take(int index)
    {
        if (index < 0 || index >= choices.Count || index == Chosen)
            return;
        Game1.playSound("smallSelect");
        set(choices[index].Value);
    }

    public override void Draw(SpriteBatch b, Rectangle at, bool hot)
    {
        bool on = IsOn;
        DrawLabel(b, at, at.Y + 24, on);
        int chosen = Chosen;
        if (sideBySide)
        {
            for (int i = 0; i < parts.Length; i++)
                Look.Button(b, On(at, parts[i]), choices[i].Label, on, i != chosen && Hot(at, parts[i]), plain: i != chosen);
            return;
        }
        Look.Arrow(b, On(at, parts[0]), right: false, on && chosen > 0, Hot(at, parts[0]));
        Look.Button(b, On(at, parts[1]), choices.Count > 0 ? choices[chosen].Label : "", on, Hot(at, parts[1]));
        Look.Arrow(b, On(at, parts[2]), right: true, on && chosen < choices.Count - 1, Hot(at, parts[2]));
    }
}

/// <summary>One or more buttons, in columns.</summary>
internal sealed class ButtonsRow : MenuRow
{
    private const int Tall = 48;
    private const int Gap = 12;

    private readonly List<(string Label, Action Action, string Help)> buttons = new();
    private Rectangle[] spots = Array.Empty<Rectangle>();

    public ButtonsRow(int width)
        : base("", width)
    {
    }

    public void Add(string label, Action action, string help)
    {
        buttons.Add((label, action, help));
        Label = buttons[0].Label;
        Help = buttons[0].Help;
        int widest = buttons.Max(button => Look.Wide(button.Label)) + 32, room = Width - Edge * 2;
        int columns = Math.Clamp((room + Gap) / (widest + Gap), 1, 3);
        // (Four of them as two and two, not three and one.)
        if (columns == 3 && buttons.Count == 4)
            columns = 2;
        int each = buttons.Count == 1 ? Math.Min(room, Math.Max(widest, 200)) : (room - Gap * (columns - 1)) / columns;
        spots = buttons.Select((_, i) => new Rectangle(Edge + i % columns * (each + Gap), 6 + i / columns * (Tall + Gap), each, Tall)).ToArray();
    }

    public override bool Glows => false;

    public IEnumerable<string> Labels => buttons.Select(button => button.Label);

    public override int Height => spots.Length == 0 ? 0 : spots[^1].Bottom + 6;

    public override IReadOnlyList<Rectangle> Spots => spots;

    private int At(Point at) => Array.FindIndex(spots, spot => spot.Contains(at));

    public override void Click(Point at, bool byPad)
    {
        int index = At(at);
        if (index < 0)
            return;
        Game1.playSound("bigSelect");
        buttons[index].Action();
    }

    public override (string Title, string Text) About(Point at)
    {
        var (label, _, help) = buttons[Math.Max(0, At(at))];
        return (label, help);
    }

    public override void Draw(SpriteBatch b, Rectangle at, bool hot)
    {
        for (int i = 0; i < spots.Length; i++)
            Look.Button(b, On(at, spots[i]), buttons[i].Label, hot: Hot(at, spots[i]));
    }
}

/// <summary>
/// A key binding: click the key, then press the new one. It takes any button SMAPI knows (keyboard, mouse side
/// buttons, controller), so the menu feeds it SMAPI's button presses while it's waiting.
/// </summary>
internal sealed class KeybindRow : MenuRow
{

    private readonly Func<KeybindList> get;
    private readonly Action<KeybindList> set;
    private readonly Func<SButton, string?> usedBy;
    private SButton taken;
    private string takenBy = "";

    /// <param name="usedBy">Which other action of the mod's already has a button, or null.</param>
    public KeybindRow(string label, int width, Func<KeybindList> get, Action<KeybindList> set, Func<SButton, string?> usedBy)
        : base(label, width)
    {
        this.get = get;
        this.set = set;
        this.usedBy = usedBy;
    }

    /// <summary>Waiting for the player to press the new button.</summary>
    public bool Listening { get; private set; }

    public override int Height => 48;

    private string Shown => Listening ? takenBy.Length > 0 ? $"{taken} is taken" : "Press a key..." : get().IsBound ? get().ToString() : "Not set";

    public Rectangle KeyBounds
    {
        get
        {
            int width = Math.Min(Width * 2 / 3, Look.KeyWidth(Shown));
            return new Rectangle(Width - Edge - width, 4, width, 40);
        }
    }

    public override IReadOnlyList<Rectangle> Spots => new[] { KeyBounds };

    public override int LabelRoom => KeyBounds.X - 16 - LabelX;

    public override void Click(Point at, bool byPad)
    {
        if (Listening || !KeyBounds.Contains(at))
            return;
        Listening = true;
        takenBy = "";
        Game1.playSound("breathin");
    }

    /// <summary>Handle a button press while listening. Returns true if it was used.</summary>
    public bool ReceiveButton(SButton button)
    {
        if (!Listening)
            return false;
        if (button is SButton.Escape or SButton.ControllerB or SButton.ControllerBack or SButton.MouseLeft or SButton.MouseRight)
        {
            // (Left or right click would make the menu unusable if bound: a click is "never mind".)
            Listening = false;
            Game1.playSound("bigDeSelect");
            return true;
        }
        if (usedBy(button) is string other)
        {
            (taken, takenBy) = (button, other);
            Game1.playSound("cancel");
            return true;
        }
        if (get().Keybinds is not { Length: 1 } binds || binds[0].Buttons.Length != 1 || binds[0].Buttons[0] != button)
            set(KeybindList.ForSingle(button));
        Listening = false;
        Game1.playSound("coin");
        return true;
    }

    /// <summary>Stop listening without changing anything.</summary>
    public void Cancel() => Listening = false;

    public override (string Title, string Text) About(Point at) => Listening
        ? (Label, takenBy.Length == 0 ? "Press the key or the controller button you want for this. Esc leaves it as it was." : $"{taken} is already the key for \"{takenBy}\". Press another one, or Esc to leave it as it was.")
        : (Label, Help);

    public override void Draw(SpriteBatch b, Rectangle at, bool hot)
    {
        DrawLabel(b, at);
        Look.Key(b, On(at, KeyBounds), Shown, Listening || Hot(at, KeyBounds));
    }
}
