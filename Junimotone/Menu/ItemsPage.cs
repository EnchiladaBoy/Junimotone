using System;
using System.Collections.Generic;
using System.Linq;
using Junimotone.Farming;
using Junimotone.Items;
using Junimotone.Mining;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Menus;

namespace Junimotone.Menu;

/// <summary>
/// The Items tab: what the quests, the orders and the Community Center ask for, a box to look any other
/// item up in, and for each of them the best place to get it. What was typed stays for as long as the menu
/// is only away for the list of places (<see cref="SourceMenu"/>).
/// </summary>
internal sealed class ItemsPage
{
    /// <summary>How many of the items that fit what's typed are listed.</summary>
    private const int MostFound = 12;

    /// <summary>How long after the last letter the list is made again (milliseconds).</summary>
    private const int TypingPause = 200;

    private static readonly int[] Amounts = { 1, 2, 3, 4, 5, 10, 15, 20, 25, 50, 75, 100, 150, 200, 300, 500, 999 };

    private static readonly PerScreen<ItemsPage?> kept = new();

    public readonly TextBox Box;
    private readonly AssistMenu menu;
    private Finder? finder;
    private List<Want>? wants;
    private readonly Dictionary<string, List<Source>> sources = new();
    private string shownFor = "";
    private int more = 1, sinceTyped;
    private bool settled;

    private ItemsPage(AssistMenu menu, ItemsPage? before)
    {
        this.menu = menu;
        Box = new TextBox(Game1.content.Load<Texture2D>("LooseSprites\\textBox"), null, Game1.smallFont, Game1.textColor) { Width = 420, Height = 48, TitleText = "Find an item" };
        Box.OnEnterPressed += box => box.Selected = false;
        if (before is not null)
        {
            Box.Text = before.Box.Text;
            more = before.more;
        }
        shownFor = Box.Text;
    }

    /// <summary>The page belonging to a menu, made the first time it's asked for.</summary>
    public static ItemsPage For(AssistMenu menu)
    {
        if (kept.Value is ItemsPage page && ReferenceEquals(page.menu, menu))
            return page;
        return kept.Value = new ItemsPage(menu, KeepTyped ? kept.Value : null);
    }

    /// <summary>The menu is coming back from the list of places: with what was typed still there.</summary>
    public static bool KeepTyped { get; set; }

    /// <summary>Whether what's typed goes to the search box (and to nothing else).</summary>
    public static bool Typing => kept.Value is { Box.Selected: true } && (AssistMenu.Current is not null || Game1.textEntry is not null);

    /// <summary>Let go of the keyboard and of what was read.</summary>
    public static void Leave()
    {
        if (kept.Value is not ItemsPage page)
            return;
        page.Box.Selected = false;
        page.finder = null;
        page.wants = null;
        page.sources.Clear();
    }

    public static void Forget() => kept.Value = null;

    public string Text => Box.Text.Trim();

    /*********
    ** Rows
    *********/
    public static void Build(PageBuilder page) => For(page.Menu).Fill(page);

    private void Fill(PageBuilder page)
    {
        Farmer player = Game1.player;
        finder ??= new Finder(player);
        wants ??= WantList.Read(player);

        page.Add(new SearchRow(this), "Type part of an item's name to find out where to get it.");
        if (Text.Length > 0)
        {
            List<string> found = WantList.Search(Text, MostFound);
            if (found.Count == 0)
            {
                page.Note($"Nothing is called \"{Text}\".");
                return;
            }
            page.Add(new SelectorRow("How many", Amounts.Select(count => (count.ToString(), count.ToString())).ToList(), () => more.ToString(), value =>
            {
                more = int.Parse(value);
                sources.Clear();
                menu.Refresh();
            }), "How many more to get than you have now.");
            foreach (string id in found)
            {
                if (WantList.Of(id, more, player) is Want want)
                    page.Add(new ItemRow(want, SourcesOf(want), page.SlotWidth, this));
            }
            return;
        }

        Section(page, "Quests", AskedBy.Quest);
        Section(page, "Special Orders", AskedBy.Order);
        Section(page, "Community Center", AskedBy.Bundle);
        if (wants.Count == 0)
            page.Note("No quest, order or bundle is asking for an item right now. Type a name above to find anything else.");
    }

    private void Section(PageBuilder page, string title, AskedBy by)
    {
        // What can be got now goes first, then what's there already, then what has to wait.
        var lines = wants!.Where(want => want.By == by).Select(want => (Want: want, Sources: SourcesOf(want))).ToList();
        if (lines.Count == 0)
            return;
        page.Header(title);
        foreach ((Want want, List<Source> found) in lines.OrderBy(line => ItemRow.StandingOf(line.Want, line.Sources)))
            page.Add(new ItemRow(want, found, page.SlotWidth, this));
    }

    private List<Source> SourcesOf(Want want)
    {
        if (!sources.TryGetValue(want.Key, out List<Source>? found))
            sources[want.Key] = found = finder!.For(want);
        return found;
    }

    /*********
    ** Each tick
    *********/
    /// <summary>Whether the rows are to be made again: something was typed, or a closer look at the places found that a thing can't be got to.</summary>
    public bool Update(GameTime time)
    {
        if (Box.Text != shownFor)
        {
            sinceTyped += time.ElapsedGameTime.Milliseconds;
            if (sinceTyped < TypingPause)
                return false;
            sinceTyped = 0;
            shownFor = Box.Text;
            return true;
        }
        sinceTyped = 0;
        // (A place a tick, so that opening the tab doesn't hold the game up.)
        if (settled || finder is null)
            return false;
        if (finder.SettleNext())
            return false;
        settled = true;
        sources.Clear();
        return true;
    }

    /*********
    ** Doing it
    *********/
    /// <summary>Close the menu and set off.</summary>
    public void Get(Want want, string? only = null)
    {
        Game1.playSound("smallSelect");
        menu.Close(playSound: false);
        SetOff(want, only);
    }

    public static void SetOff(Want want, string? only)
    {
        MinePilot.Instance?.Stop("Mine descent stopped");
        FarmPilot.Instance?.Stop("Farming stopped");
        ErrandPilot.Instance?.Start(want, only);
    }

    /// <summary>Show every place a thing can be got from.</summary>
    public void Places(Want want, List<Source> found)
    {
        if (!menu.readyToClose())
            return;
        Game1.playSound("bigSelect");
        Box.Selected = false;
        Game1.activeClickableMenu = new SourceMenu(want, found);
    }
}

/// <summary>The box an item's name is typed into.</summary>
internal sealed class SearchRow : OptionsElement
{
    private const int BoxX = 220;
    private readonly ItemsPage page;

    public SearchRow(ItemsPage page)
        : base("Find an item", 32, 8, 800, 60, Rows.CustomOption)
    {
        this.page = page;
        BoxBounds = new Rectangle(BoxX, 12, page.Box.Width, 48);
        ClearBounds = new Rectangle(BoxX + page.Box.Width + 12, 14, 44, 44);
    }

    /// <summary>Where the box is on the line, and the button that empties it.</summary>
    public Rectangle BoxBounds { get; }
    public Rectangle ClearBounds { get; }

    public override void receiveLeftClick(int x, int y)
    {
        if (page.Box.Text.Length > 0 && ClearBounds.Contains(x, y))
        {
            page.Box.Text = "";
            Game1.playSound("smallSelect");
            return;
        }
        page.Box.Selected = true;
        // Without a keyboard, the game's own on-screen one.
        if (Game1.options.gamepadControls && !Game1.lastCursorMotionWasMouse)
            Game1.showTextEntry(page.Box);
    }

    public override void draw(SpriteBatch b, int slotX, int slotY, IClickableMenu? context = null)
    {
        Utility.drawTextWithShadow(b, label, Game1.smallFont, new Vector2(slotX + 32, slotY + 22), Game1.textColor, 1f, 0.1f);
        TextBox box = page.Box;
        box.X = slotX + BoxBounds.X;
        box.Y = slotY + BoxBounds.Y;
        // (The game's own drawing of one puts everything at one depth, and this menu sorts by it: drawn here instead.)
        var sheet = Game1.content.Load<Texture2D>("LooseSprites\\textBox");
        b.Draw(sheet, new Rectangle(box.X, box.Y, 16, 48), new Rectangle(0, 0, 16, 48), Color.White, 0f, Vector2.Zero, SpriteEffects.None, 0.05f);
        b.Draw(sheet, new Rectangle(box.X + 16, box.Y, box.Width - 32, 48), new Rectangle(16, 0, 4, 48), Color.White, 0f, Vector2.Zero, SpriteEffects.None, 0.05f);
        b.Draw(sheet, new Rectangle(box.X + box.Width - 16, box.Y, 16, 48), new Rectangle(sheet.Bounds.Width - 16, 0, 16, 48), Color.White, 0f, Vector2.Zero, SpriteEffects.None, 0.05f);
        if (box.Text.Length > 0)
            b.DrawString(Game1.smallFont, box.Text, new Vector2(box.X + 16, box.Y + 12), Game1.textColor, 0f, Vector2.Zero, 1f, SpriteEffects.None, 0.1f);
        else if (!box.Selected)
            b.DrawString(Game1.smallFont, "Click here and type", new Vector2(box.X + 16, box.Y + 12), Game1.textColor * 0.45f, 0f, Vector2.Zero, 1f, SpriteEffects.None, 0.1f);
        if (box.Selected && Game1.currentGameTime.TotalGameTime.TotalMilliseconds % 1000.0 < 500.0)
            b.Draw(Game1.staminaRect, new Rectangle(box.X + 18 + (int)Game1.smallFont.MeasureString(box.Text).X, box.Y + 8, 4, 32), null, Game1.textColor, 0f, Vector2.Zero, SpriteEffects.None, 0.11f);
        if (box.Text.Length > 0)
            b.Draw(Game1.mouseCursors, new Vector2(slotX + ClearBounds.X, slotY + ClearBounds.Y), new Rectangle(337, 494, 12, 12), Color.White, 0f, Vector2.Zero, 3.5f, SpriteEffects.None, 0.1f);
    }
}

/// <summary>One line of the Items tab: the thing, how many of how many, what for, where it is, and a button that gets it.</summary>
internal sealed class ItemRow : OptionsElement
{
    private const int TextX = 92;
    private const int ButtonWidth = 104;

    private readonly Want want;
    private readonly List<Source> sources;
    private readonly ItemsPage page;
    private readonly string count, where, button;
    private readonly int slotWidth;

    /// <summary>How a wanted thing stands.</summary>
    public enum Standing
    {
        /// <summary>It can be got now.</summary>
        Ready,

        /// <summary>There's enough, to be taken to who it's for.</summary>
        Have,

        /// <summary>There's a place for it, but not now.</summary>
        Waits,

        /// <summary>There's nowhere known to get it.</summary>
        Nowhere,
    }

    public ItemRow(Want want, List<Source> sources, int slotWidth, ItemsPage page)
        : base(want.Title, 0, 0, slotWidth, 72, Rows.CustomOption)
    {
        this.want = want;
        this.sources = sources;
        this.page = page;
        this.slotWidth = slotWidth;
        Farmer player = Game1.player;
        State = StandingOf(want, sources);
        int missing = want.Missing(player);
        int held = want.Held(player);
        count = want.By == AskedBy.Player ? held > 0 ? $"have {held}" : ""
            : want.StillToCome is not null ? missing > 0 ? $"{missing} to go" : "all found"
            : $"{Math.Min(held, want.Need)}/{want.Need}";
        string hint = Hints.For(want);
        where = State switch
        {
            Standing.Have => want.To switch
            {
                HandOver.Person => $"You have it. For {Game1.getCharacterFromName(want.Person)?.displayName ?? want.Person}",
                HandOver.Box or HandOver.Bundle => $"You have it. For {want.Box}",
                _ => "You have it",
            },
            Standing.Nowhere => hint.Length > 0 ? hint : "Nowhere to be had right now",
            _ => sources[0].Problem.Length > 0 ? $"{sources[0].Label}: {sources[0].Problem}" : sources[0].Label,
        };
        CanGet = State == Standing.Ready || (State == Standing.Have && want.To != HandOver.Nobody);
        button = State == Standing.Have ? "Take it" : "Get it";
        GetBounds = new Rectangle(slotWidth - ButtonWidth - 20, 10, ButtonWidth, 52);
    }

    public static Standing StandingOf(Want want, List<Source> sources) =>
        want.Missing(Game1.player) == 0 ? Standing.Have : sources.Count == 0 ? Standing.Nowhere : sources[0].Problem.Length == 0 ? Standing.Ready : Standing.Waits;

    public Standing State { get; }

    public Want Want => want;

    public string Where => where;

    public IReadOnlyList<Source> Sources => sources;

    /// <summary>Where the button is on the line, and whether it does anything.</summary>
    public Rectangle GetBounds { get; }
    public bool CanGet { get; }

    public override void receiveLeftClick(int x, int y)
    {
        // The button gets it; anywhere else on the line shows every place it can be got from.
        if (GetBounds.Contains(x, y))
        {
            if (CanGet)
                page.Get(want);
            else
                Game1.playSound("cancel");
        }
        else if (State != Standing.Have)
            page.Places(want, sources);
    }

    public override void receiveKeyPress(Microsoft.Xna.Framework.Input.Keys key)
    {
        // On a controller: A is the button, and right shows the places.
        if (State != Standing.Have && Game1.options.doesInputListContain(Game1.options.moveRightButton, key))
            page.Places(want, sources);
    }

    public override void draw(SpriteBatch b, int slotX, int slotY, IClickableMenu? context = null)
    {
        float strength = CanGet ? 1f : 0.6f;
        try
        {
            want.Icon?.drawInMenu(b, new Vector2(slotX + 20, slotY + 4), 0.85f, strength, 0.1f, StackDrawType.Hide, Color.White, drawShadow: false);
        }
        catch (Exception)
        {
            // A picture that can't be drawn isn't worth losing the list over.
        }
        int room = slotWidth - TextX - ButtonWidth - 40;
        string stars = want.Quality switch { 1 => " (silver)", 2 => " (gold)", 4 => " (iridium)", _ => "" };
        string name = Fit(want.Title + stars, room);
        var at = new Vector2(slotX + TextX, slotY + 6);
        Utility.drawTextWithShadow(b, name, Game1.smallFont, at, Game1.textColor * strength, 1f, 0.1f);
        float x = Game1.smallFont.MeasureString(name).X + 16;
        string rest = string.Join("  ·  ", new[] { count, want.For }.Where(part => part.Length > 0));
        if (rest.Length > 0 && room - x > 60)
            b.DrawString(Game1.smallFont, Fit(rest, (int)(room - x)), at + new Vector2(x, 0), Game1.textColor * 0.6f, 0f, Vector2.Zero, 1f, SpriteEffects.None, 0.1f);
        b.DrawString(Game1.smallFont, Fit(where, room), new Vector2(slotX + TextX, slotY + 38), Game1.textColor * 0.6f, 0f, Vector2.Zero, 1f, SpriteEffects.None, 0.1f);

        var box = new Rectangle(slotX + GetBounds.X, slotY + GetBounds.Y, GetBounds.Width, GetBounds.Height);
        bool hover = CanGet && box.Contains(Game1.getMouseX(ui_scale: true), Game1.getMouseY(ui_scale: true));
        IClickableMenu.drawTextureBox(b, Game1.mouseCursors, new Rectangle(432, 439, 9, 9), box.X, box.Y, box.Width, box.Height,
            (hover ? Color.Wheat : Color.White) * (CanGet ? 1f : 0.4f), 4f, drawShadow: false, draw_layer: 0.05f);
        Vector2 size = Game1.smallFont.MeasureString(button);
        Utility.drawTextWithShadow(b, button, Game1.smallFont, new Vector2(box.X + (box.Width - size.X) / 2f, box.Y + (box.Height - size.Y) / 2f + 2f),
            Game1.textColor * (CanGet ? 1f : 0.4f), 1f, 0.1f);
    }

    /// <summary>Cut text to a width, with "..." when it doesn't fit.</summary>
    internal static string Fit(string text, int width)
    {
        if (Game1.smallFont.MeasureString(text).X <= width)
            return text;
        while (text.Length > 1 && Game1.smallFont.MeasureString(text + "...").X > width)
            text = text.Substring(0, text.Length - 1);
        return text + "...";
    }
}
