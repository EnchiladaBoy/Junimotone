using System;
using System.Collections.Generic;
using System.Linq;
using Junimotone.Farming;
using Junimotone.Items;
using Junimotone.Mining;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Menus;

namespace Junimotone.Menu;

/// <summary>
/// The Find items page: what the quests, the orders and the Community Center ask for, a box to look any other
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

        page.Add(new SearchRow(this, page.Width), "Type part of an item's name to find out where to get it.");
        if (Text.Length > 0)
        {
            List<string> found = WantList.Search(Text, MostFound);
            if (found.Count == 0)
            {
                page.Note($"Nothing is called \"{Text}\".");
                return;
            }
            page.Choice("How many", Amounts.Select(count => (count.ToString(), count.ToString())).ToList(), () => more.ToString(), value =>
            {
                more = int.Parse(value);
                sources.Clear();
                menu.Refresh();
            }, "How many more to get than you have now.");
            foreach (string id in found)
            {
                if (WantList.Of(id, more, player) is Want want)
                    page.Add(new ItemRow(want, SourcesOf(want), page.Width, this));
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
            page.Add(new ItemRow(want, found, page.Width, this));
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
internal sealed class SearchRow : MenuRow
{
    private readonly ItemsPage page;

    public SearchRow(ItemsPage page, int width)
        : base("Find an item", width)
    {
        this.page = page;
        page.Box.Width = width - Edge * 2 - 52;
        BoxBounds = new Rectangle(Edge, 6, page.Box.Width, 48);
        ClearBounds = new Rectangle(BoxBounds.Right + 10, 9, 42, 42);
        Spots = new[] { BoxBounds };
    }

    /// <summary>Where the box is on the line, and the button that empties it.</summary>
    public Rectangle BoxBounds { get; }
    public Rectangle ClearBounds { get; }

    public override int Height => 64;

    public override IReadOnlyList<Rectangle> Spots { get; }

    public override void Click(Point at, bool byPad)
    {
        if (page.Box.Text.Length > 0 && ClearBounds.Contains(at))
        {
            page.Box.Text = "";
            Game1.playSound("smallSelect");
            return;
        }
        if (!BoxBounds.Contains(at))
            return;
        page.Box.Selected = true;
        // Without a keyboard, the game's own on-screen one.
        if (byPad)
            Game1.showTextEntry(page.Box);
    }

    public override void Draw(SpriteBatch b, Rectangle at, bool hot)
    {
        TextBox box = page.Box;
        box.X = at.X + BoxBounds.X;
        box.Y = at.Y + BoxBounds.Y;
        // (The game's own drawing of one puts a shadow of the letters over it: drawn here instead.)
        var sheet = Game1.content.Load<Texture2D>("LooseSprites\\textBox");
        b.Draw(sheet, new Rectangle(box.X, box.Y, 16, 48), new Rectangle(0, 0, 16, 48), Color.White);
        b.Draw(sheet, new Rectangle(box.X + 16, box.Y, box.Width - 32, 48), new Rectangle(16, 0, 4, 48), Color.White);
        b.Draw(sheet, new Rectangle(box.X + box.Width - 16, box.Y, 16, 48), new Rectangle(sheet.Bounds.Width - 16, 0, 16, 48), Color.White);
        if (box.Text.Length > 0)
            Look.Text(b, box.Text, box.X + 16, box.Y + 11, Look.Ink, shadow: false);
        else if (!box.Selected)
            Look.Text(b, "Find an item: click here and type", box.X + 16, box.Y + 11, Look.Ink * 0.45f, shadow: false);
        if (box.Selected && Game1.currentGameTime.TotalGameTime.TotalMilliseconds % 1000.0 < 500.0)
            b.Draw(Game1.staminaRect, new Rectangle(box.X + 18 + Look.Wide(box.Text), box.Y + 8, 4, 32), Look.Ink);
        if (box.Text.Length > 0)
            b.Draw(Game1.mouseCursors, new Vector2(at.X + ClearBounds.X, at.Y + ClearBounds.Y), new Rectangle(337, 494, 12, 12), Color.White, 0f, Vector2.Zero, 3.5f, SpriteEffects.None, 0.1f);
    }
}

/// <summary>One line of the page: the thing, how many of how many, what for, where it is, and a button that gets it.</summary>
internal sealed class ItemRow : MenuRow
{
    private const int TextX = 80;
    private const int ButtonWidth = 104;

    private readonly Want want;
    private readonly List<Source> sources;
    private readonly ItemsPage page;
    private readonly string count, where, button, hint;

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

    public ItemRow(Want want, List<Source> sources, int width, ItemsPage page)
        : base(want.Title, width)
    {
        this.want = want;
        this.sources = sources;
        this.page = page;
        Farmer player = Game1.player;
        State = StandingOf(want, sources);
        int missing = want.Missing(player);
        int held = want.Held(player);
        count = want.By == AskedBy.Player ? held > 0 ? $"have {held}" : ""
            : want.StillToCome is not null ? missing > 0 ? $"{missing} to go" : "all found"
            : $"{Math.Min(held, want.Need)}/{want.Need}";
        hint = Hints.For(want);
        where = State switch
        {
            Standing.Have => want.To switch
            {
                HandOver.Person => $"You have it. For {Game1.getCharacterFromName(want.Person)?.displayName ?? want.Person}",
                HandOver.Box or HandOver.Bundle => $"You have it. For {want.Box}",
                _ => "You have it",
            },
            Standing.Nowhere => hint.Length > 0 ? hint : "Nowhere to be had right now",
            _ => Words(sources[0]),
        };
        CanGet = State == Standing.Ready || (State == Standing.Have && want.To != HandOver.Nobody);
        button = State == Standing.Have ? "Take it" : "Get it";
        GetBounds = new Rectangle(width - ButtonWidth - Edge, 14, ButtonWidth, 44);
        var text = new Rectangle(TextX, 8, LabelRoom, 56);
        Spots = State == Standing.Have ? new[] { GetBounds } : new[] { text, GetBounds };
    }

    public static Standing StandingOf(Want want, List<Source> sources) =>
        want.Missing(Game1.player) == 0 ? Standing.Have : sources.Count == 0 ? Standing.Nowhere : sources[0].Problem.Length == 0 ? Standing.Ready : Standing.Waits;

    private static string Words(Source source) => source.Problem.Length > 0 ? $"{source.Label}: {source.Problem}" : source.Label;

    public Standing State { get; }

    public Want Want => want;

    public string Where => where;

    public IReadOnlyList<Source> Sources => sources;

    /// <summary>Where the button is on the line, and whether it does anything.</summary>
    public Rectangle GetBounds { get; }
    public bool CanGet { get; }

    public override int Height => 72;

    /// <summary>For a controller: the button first, and left of it the line, which shows every place.</summary>
    public override IReadOnlyList<Rectangle> Spots { get; }

    public override int FirstSpot => Spots.Count - 1;

    public override int LabelRoom => Width - Edge - ButtonWidth - 16 - TextX;

    public override void Click(Point at, bool byPad)
    {
        // The button gets it; anywhere else on the line shows every place it can be got from.
        if (GetBounds.Contains(at))
        {
            if (CanGet)
                page.Get(want);
            else
                Game1.playSound("cancel");
        }
        else if (State != Standing.Have)
            page.Places(want, sources);
    }

    private string Name => want.Title + want.Quality switch { 1 => " (silver)", 2 => " (gold)", 4 => " (iridium)", _ => "" };

    private string Rest => string.Join("  ·  ", new[] { count, want.For }.Where(part => part.Length > 0));

    public override (string Title, string Text) About(Point at)
    {
        var parts = new List<string>();
        if (Rest.Length > 0)
            parts.Add(Rest);
        parts.Add(State is Standing.Have or Standing.Nowhere ? where : "Where to get it:");
        if (State is Standing.Ready or Standing.Waits)
        {
            parts.AddRange(sources.Take(3).Select(Words));
            parts.Add(sources.Count > 3 ? $"Click the line for all {sources.Count} places." : "Click the line to pick a place.");
        }
        return (Name, string.Join("\n\n", parts));
    }

    public override bool DrawAbout(SpriteBatch b, Rectangle panel)
    {
        int y = panel.Y;
        try
        {
            want.Icon?.drawInMenu(b, new Vector2(panel.Center.X - 32, y + 16), 1.6f, 1f, 0.9f, StackDrawType.Hide, Color.White, drawShadow: false);
        }
        catch (Exception)
        {
            // (As below.)
        }
        y += 108;
        (string title, string text) = About(Point.Zero);
        foreach (string line in Look.Wrap(title, panel.Width))
        {
            Look.Bold(b, line, panel.X, y, Look.Accent);
            y += Look.LineHeight;
        }
        Look.Rule(b, panel.X, y + 6, panel.Width);
        Look.Paragraphs(b, text, panel.X, y + 20, panel.Width, Look.Ink);
        return true;
    }

    public override void Draw(SpriteBatch b, Rectangle at, bool hot)
    {
        float strength = CanGet ? 1f : 0.6f;
        try
        {
            want.Icon?.drawInMenu(b, new Vector2(at.X + 8, at.Y + 4), 0.85f, strength, 0.1f, StackDrawType.Hide, Color.White, drawShadow: false);
        }
        catch (Exception)
        {
            // A picture that can't be drawn isn't worth losing the list over.
        }
        string name = Look.Fit(Name, LabelRoom);
        Look.Text(b, name, at.X + TextX, at.Y + 9, Look.Ink * strength);
        int x = Look.Wide(name) + 16;
        if (Rest.Length > 0 && LabelRoom - x > 60)
            Look.Text(b, Look.Fit(Rest, LabelRoom - x), at.X + TextX + x, at.Y + 9, Look.Faint, shadow: false);
        Look.Text(b, Look.Fit(where, LabelRoom), at.X + TextX, at.Y + 37, Look.Faint, shadow: false);
        Look.Button(b, On(at, GetBounds), button, CanGet, Hot(at, GetBounds));
    }
}
