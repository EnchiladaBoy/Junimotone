using System;
using System.Collections.Generic;
using System.Linq;
using Junimotone.Items;
using Junimotone.People;
using Junimotone.Quests;
using Junimotone.Walking;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Quests;

namespace Junimotone.Menu;

/// <summary>The Quests page: a button that does all of them, and a line for each with what's next for it and a button for only that one.</summary>
internal sealed class QuestsPage
{
    private static readonly PerScreen<QuestsPage?> kept = new();

    private readonly AssistMenu menu;
    private Finder? finder;
    private List<QuestJob>? jobs;
    private readonly List<Prospect> views = new();
    private int looked;
    private bool settled;

    private QuestsPage(AssistMenu menu) => this.menu = menu;

    /// <summary>The page belonging to a menu, made the first time it's asked for.</summary>
    public static QuestsPage For(AssistMenu menu)
    {
        if (kept.Value is QuestsPage page && ReferenceEquals(page.menu, menu))
            return page;
        return kept.Value = new QuestsPage(menu);
    }

    /// <summary>Let go of what was read.</summary>
    public static void Leave() => kept.Value = null;

    public static void Build(PageBuilder page) => For(page.Menu).Fill(page);

    private void Fill(PageBuilder page)
    {
        ModConfig c = Assist.Config;
        Farmer player = Game1.player;
        if (jobs is null)
        {
            finder = new Finder(player, pool: new Dictionary<string, GroundScanner>()) { Patient = true };
            jobs = QuestBook.Read(player);
            views.Clear();
            // (Where people are takes working out on a farmhand's game: until that's done, what the journal says.)
            views.AddRange(jobs.Select(job => job.People.All(Whereabouts.Placed) ? QuestBook.Look(job, finder, player) : new Prospect { Job = job, Next = job.Goal }));
            looked = 0;
            settled = false;
        }
        string key = Pages.Key(c.QuestKey);
        page.Button(QuestPilot.ActiveHere ? "Stop doing quests" : "Do my quests", () => Starts.Quests(menu),
            $"{key} does the same.\n\nIt does everything in your journal that can be done now, and hands things over itself. It never takes on new quests.\n\nWhat it would take out of your chests or buy, it asks about once, before it sets off.\n\nHold a movement key to steer. {key}, Esc or a menu stops it.");

        List<IQuest> finished = QuestBook.Finished(player);
        if (finished.Count > 0)
        {
            page.Header("Done");
            foreach (IQuest quest in finished)
                page.Add(new RewardRow(quest, page.Width, () => Do(pilot => pilot.CollectOnly())), "The reward is in your journal. Collect opens it there and takes it.");
        }
        // What can be done now goes first, then what has to wait, then what's the player's.
        foreach (IGrouping<bool, Prospect> part in views.GroupBy(view => view.Job.Order).OrderBy(part => part.Key))
        {
            page.Header(part.Key ? "Special Orders" : "Quests");
            foreach (Prospect view in part.OrderBy(view => view.Job.Yours ? 3 : view.Waits ? 2 : view.Usable ? 0 : 1))
                page.Add(new QuestRow(view, page.Width, this));
        }
        if (views.Count == 0)
            page.Note(finished.Count > 0 ? "Nothing else is open in your journal." : "Your journal is empty. There's a board in front of Pierre's with a new request on most days, and letters bring some.");
    }

    /*********
    ** Each tick
    *********/
    /// <summary>Take a closer look at a quest a tick, once the places it's about have been read (who can be got next to, what can be walked up to). Whether the rows are to be made again: once all of them have been.</summary>
    public bool Update()
    {
        if (settled || finder is null || jobs is null)
            return false;
        if (!finder.ReadOn(GroundScanner.After(4)))
            return false;
        if (looked < jobs.Count)
        {
            if (!jobs[looked].People.All(Whereabouts.Ready))
                return false;
            Prospect view = QuestBook.Look(jobs[looked], finder, Game1.player, settle: true);
            if (!finder.Waiting)
                views[looked++] = view;
            return false;
        }
        settled = true;
        return true;
    }

    /*********
    ** Doing it
    *********/
    /// <summary>Close the menu and do one of them.</summary>
    public void Do(QuestJob job) => Do(pilot => pilot.Start(job.Quest));

    private void Do(Action<QuestPilot> what)
    {
        Game1.playSound("smallSelect");
        menu.Close(playSound: false);
        Starts.MakeWay();
        if (QuestPilot.Instance is { } pilot)
            what(pilot);
    }

    /// <summary>Show every place a thing can be got from.</summary>
    public void Places(Want want, List<Source> found)
    {
        if (!menu.readyToClose())
            return;
        Game1.playSound("bigSelect");
        Game1.activeClickableMenu = new SourceMenu(want, found, Pages.QuestsTab);
    }
}

/// <summary>One quest, or one of the things an order asks for: what it's called, what's next for it, and a button that does it.</summary>
internal sealed class QuestRow : MenuRow
{
    private const int TextX = 80;
    private const int ButtonWidth = 104;

    private readonly Prospect view;
    private readonly QuestsPage page;
    private readonly string days, next;

    public QuestRow(Prospect view, int width, QuestsPage page)
        : base(view.Job.Title, width)
    {
        this.view = view;
        this.page = page;
        QuestJob job = view.Job;
        days = job.DaysLeft < 0 ? "" : job.DaysLeft <= 1 ? "last day" : $"{job.DaysLeft} days left";
        string what = job.Want is { Title.Length: > 0, JustDown: false } want && !view.Waits ? want.Title : "";
        next = view.Waits || job.Yours || what.Length == 0 || view.Next.Contains(what, StringComparison.Ordinal) ? view.Next : $"{what}  ·  {view.Next}";
        CanDo = view.Usable;
        DoBounds = new Rectangle(width - ButtonWidth - Edge, 14, ButtonWidth, 44);
        var text = new Rectangle(TextX, 8, LabelRoom, 56);
        bool places = view.Sources.Count > 0 && job.Want is { NoItem: false };
        HasPlaces = places;
        Spots = HasButton ? places ? new[] { text, DoBounds } : new[] { DoBounds } : new[] { text };
    }

    public Prospect View => view;

    /// <summary>What the line says is next, and the button.</summary>
    public string Next => next;
    public Rectangle DoBounds { get; }
    public bool CanDo { get; }

    /// <summary>Whether a click on the line shows where the thing can be got.</summary>
    public bool HasPlaces { get; }

    /// <summary>(There's no button on what only the player can do.)</summary>
    private bool HasButton => !view.Job.Yours && !view.Waits;

    public override int Height => 72;

    public override IReadOnlyList<Rectangle> Spots { get; }

    public override int FirstSpot => Spots.Count - 1;

    public override int LabelRoom => Width - Edge - ButtonWidth - 16 - TextX;

    public override string NameInFull => Look.Wide(Label) > LabelRoom ? Label : "";

    public override void Click(Point at, bool byPad)
    {
        if (HasButton && DoBounds.Contains(at))
        {
            if (CanDo)
                page.Do(view.Job);
            else
                Game1.playSound("cancel");
        }
        else if (HasPlaces)
            page.Places(view.Job.Want!, view.Sources);
    }

    public override (string Title, string Text) About(Point at)
    {
        QuestJob job = view.Job;
        var parts = new List<string>();
        if (job.Goal.Length > 0)
            parts.Add(job.Goal);
        if (days.Length > 0)
            parts.Add(char.ToUpperInvariant(days[0]) + days.Substring(1) + ".");
        if (job.Yours)
            parts.Add("This one is yours to do.");
        else if (next.Length > 0 && next != job.Goal)
            parts.Add(next);
        if (QuestPilot.Instance?.WhyLeft(job.Key) is { Length: > 0 } why && why != view.Next && !job.Yours)
            parts.Add($"Last time: {why}");
        if (HasPlaces)
            parts.Add("Click the line for every place to get it.");
        return (job.Title, string.Join("\n\n", parts));
    }

    public override void Draw(SpriteBatch b, Rectangle at, bool hot)
    {
        float strength = CanDo ? 1f : 0.6f;
        try
        {
            if (view.Job.Want?.Icon is Item icon)
                icon.drawInMenu(b, new Vector2(at.X + 8, at.Y + 4), 0.85f, strength, 0.1f, StackDrawType.Hide, Color.White, drawShadow: false);
            else
                Look.Icon(b, new Rectangle(at.X + 20, at.Y + 14, 40, 44), Game1.mouseCursors, Pages.JournalIcon);
        }
        catch (Exception)
        {
            // A picture that can't be drawn isn't worth losing the list over.
        }
        string name = Look.Fit(view.Job.Title, LabelRoom);
        Look.Text(b, name, at.X + TextX, at.Y + 9, Look.Ink * strength);
        int x = Look.Wide(name) + 16;
        if (days.Length > 0 && LabelRoom - x > 60)
            Look.Text(b, Look.Fit(days, LabelRoom - x), at.X + TextX + x, at.Y + 9, Look.Faint, shadow: false);
        Look.Text(b, Look.Fit(next, HasButton ? LabelRoom : Width - TextX - Edge), at.X + TextX, at.Y + 37, Look.Faint, shadow: false);
        if (HasButton)
            Look.Button(b, On(at, DoBounds), "Do it", CanDo, Hot(at, DoBounds));
    }
}

/// <summary>A finished quest with something to collect.</summary>
internal sealed class RewardRow : MenuRow
{
    private const int ButtonWidth = 116;

    private readonly string reward;
    private readonly Action collect;

    public RewardRow(IQuest quest, int width, Action collect)
        : base(WantList.Line(quest.GetName()), width)
    {
        this.collect = collect;
        reward = quest.HasMoneyReward() ? $"{ErrandPilot.Money(quest.GetMoneyReward())} to collect" : "";
        CollectBounds = new Rectangle(width - ButtonWidth - Edge, 6, ButtonWidth, 44);
        Spots = new[] { CollectBounds };
    }

    public Rectangle CollectBounds { get; }

    public override int Height => 56;

    public override IReadOnlyList<Rectangle> Spots { get; }

    public override int LabelRoom => Width - Edge * 2 - ButtonWidth - 16;

    public override string NameInFull => Look.Wide(Label) > LabelRoom ? Label : "";

    public override void Click(Point at, bool byPad)
    {
        if (CollectBounds.Contains(at))
            collect();
    }

    public override void Draw(SpriteBatch b, Rectangle at, bool hot)
    {
        string name = Look.Fit(Label, LabelRoom);
        Look.Text(b, name, at.X + Edge, at.Y + 14, Look.Ink);
        int x = Look.Wide(name) + 16;
        if (reward.Length > 0 && LabelRoom - x > 60)
            Look.Text(b, Look.Fit(reward, LabelRoom - x), at.X + Edge + x, at.Y + 14, Look.Faint, shadow: false);
        Look.Button(b, On(at, CollectBounds), "Collect", true, Hot(at, CollectBounds));
    }
}
