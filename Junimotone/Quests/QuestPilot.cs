using System;
using System.Collections.Generic;
using System.Linq;
using Junimotone.Core;
using Junimotone.Farming;
using Junimotone.Foraging;
using Junimotone.Homing;
using Junimotone.Items;
using Junimotone.Menu;
using Junimotone.Mining;
using Junimotone.Walking;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Menus;

namespace Junimotone.Quests;

/// <summary>
/// Does the quests in the journal, one after another: gets what they ask for, takes it to who it's for and
/// hands it over, says hello to whoever is to be met, goes where there's somewhere to go, and collects the
/// rewards. What it would take out of chests or buy it asks about once, before it sets off
/// (<see cref="Plan"/>), and again only for what wasn't on that list. It takes on no new quests.
/// <para>
/// Like everything else here that acts for the player, it only presses buttons. Getting things is
/// <see cref="ErrandPilot"/>'s, and through that the walk's, the rod's and the mine descent's; this decides
/// what's next (<see cref="QuestRound"/>) and does the handing over.
/// </para>
/// </summary>
internal sealed partial class QuestPilot
{
    /*********
    ** Tuning
    *********/
    /// <summary>How long to keep trying to turn the toolbar back at the end, if the game won't have it yet (ticks).</summary>
    private const int RestoreWait = 180;

    /// <summary>After the player touches the movement keys, leave everything to them for this long (ticks).</summary>
    private const int YieldTicks = 60;

    /// <summary>How long one of the game's message boxes stays up before it's clicked away (ticks).</summary>
    private const int MessageWait = 90;

    /// <summary>How long after a menu, a question or a cutscene the keys can be missing without it meaning "stop" (ticks).</summary>
    private const int AfterInterruption = 45;

    /// <summary>A menu it has opened is looked at for this long before anything is clicked in it (ticks), and this long after each click.</summary>
    private const int LookTicks = 24, ClickTicks = 12;

    /// <summary>How long a box, or the bin, may take to open after the action button (ticks): in co-op someone else can be at it.</summary>
    private const int OpenWait = 240;

    /// <summary>How long the game gets to notice that something was handed over, or that the farmer is where they should be (ticks).</summary>
    private const int NoticeWait = 90;

    /// <summary>How much of a tick goes to reading what a place looks like (milliseconds).</summary>
    private const double ReadingBudget = 4;

    /// <summary>How often the same thing is tried before it's left.</summary>
    private const int Tries = 3;

    private enum Phase
    {
        /// <summary>Reading the journal, and where everything it asks for could come from.</summary>
        Read,

        /// <summary>The question about the player's own things is up.</summary>
        Ask,

        /// <summary>Deciding what's next, one job a tick.</summary>
        Weigh,

        /// <summary>The errand has the farmer.</summary>
        Errand,

        /// <summary>The walk has the farmer: to someone, or to a place.</summary>
        Walk,

        /// <summary>Beside whoever it's for: hand it over, or just talk to them.</summary>
        Give,

        /// <summary>Done that, and waiting for what comes of it.</summary>
        Notice,

        /// <summary>At the drop box, or the shipping bin.</summary>
        Box,

        /// <summary>At something else to press (the note in the Community Center).</summary>
        Press,

        /// <summary>In the journal, collecting.</summary>
        Journal,
    }

    /// <summary>How a round ended.</summary>
    public enum QuestEnd
    {
        None,

        /// <summary>There's nothing more to be done right now.</summary>
        Done,

        /// <summary>The player stopped it.</summary>
        ByPlayer,

        /// <summary>Something else did.</summary>
        Interrupted,
    }

    /// <summary>What happened, for testing.</summary>
    public sealed class Tally
    {
        /// <summary>The quests that were finished, by their names, in order.</summary>
        public readonly List<string> Done = new();

        /// <summary>What's left, and why.</summary>
        public readonly List<(string Title, string Why)> Left = new();

        /// <summary>Everything it set out to do, one line each.</summary>
        public readonly List<string> Steps = new();

        /// <summary>Every line of every question asked, and what was said to it.</summary>
        public readonly List<string> Asked = new();
        public string Ended = "";
        public QuestEnd How;
        public int Collected, Questions, Given, Greeted;

        /// <summary>The longest that any one tick of planning took, and at what.</summary>
        public double SlowestMs;
        public string SlowestAt = "";
    }

    private sealed class Run
    {
        public bool Active;
        public readonly PilotInput Input = new();
        public Phase Phase;
        public int Since;

        /// <summary>The one quest to do, or null for all of them.</summary>
        public string? Only;

        public List<QuestJob> Jobs = new();
        public readonly List<Prospect> Views = new();
        public int Looked;
        public Finder? Finder;
        public readonly Dictionary<string, GroundScanner> Grounds = new();

        /// <summary>What it's at.</summary>
        public QuestJob? Now;
        public Prospect? View;

        /// <summary>What was open at the beginning (or has turned up since) and what it's called, to tell what's been finished.</summary>
        public readonly Dictionary<string, (string Title, int Count)> Open = new();

        /// <summary>What the player has said yes to, and the jobs they've said no for.</summary>
        public Permit Permit = new();
        public readonly HashSet<string> SaidNo = new();

        /// <summary>Jobs that there isn't enough to be had for, and why.</summary>
        public readonly Dictionary<string, string> Short = new();

        /// <summary>The question that's up, and what it's about: one job, or null for all.</summary>
        public QuestAskMenu? Question;
        public string? AskAbout;
        public bool Asked;

        /// <summary>That it has begun is still to be said: only once it sets off, and so after the question.</summary>
        public bool Unsaid;

        /// <summary>Jobs nothing more is to be tried about on this round, and why; and how often each has been tried without getting anywhere.</summary>
        public readonly Dictionary<string, string> Left = new();
        public readonly Dictionary<string, int> Vain = new();

        /// <summary>People who couldn't be got next to, and where they were then: worth another try once they've moved.</summary>
        public readonly Dictionary<string, (string Place, Point At)> Unreached = new();

        /// <summary>How much was still to be done when the job was begun.</summary>
        public int TogoBefore;

        public int Attempts, NextClick, Interruptions;
        public bool Opened;

        /// <summary>In the shipping bin's menu: how many are still to go in. And clicks that came to nothing.</summary>
        public int ToShip, Misses;

        /// <summary>In the journal: which page it's on, whose page is open, and whether it's the last thing this round does.</summary>
        public int LogPage;
        public StardewValley.Quests.IQuest? Reading;
        public bool Collecting;

        public int YieldUntil, HeldAt, Health, MessageSince, HandBefore, RowsTurned, RestoreUntil;
        public Tally Tally = new();
    }

    private readonly IMonitor monitor;
    private readonly Func<ModConfig> getConfig;
    private readonly PerScreen<Run> runs = new(() => new Run());
    private bool loggedError;

    public QuestPilot(Func<ModConfig> getConfig, IMonitor monitor)
    {
        this.getConfig = getConfig;
        this.monitor = monitor;
        Instance = this;
    }

    /// <summary>Set by test tools to hear what the pilot decides, one line each. Unset in normal play.</summary>
    internal static Action<string>? Log { get; set; }

    public static QuestPilot? Instance { get; private set; }

    /// <summary>Whether it's at work on this screen.</summary>
    public static bool ActiveHere => Instance is not null && Instance.runs.Value.Active;

    /// <summary>What has happened on this screen's round (the last one, if none is on).</summary>
    public Tally Report => runs.Value.Tally;

    /// <summary>What was said about a quest at the end of the last round, or null.</summary>
    public string? WhyLeft(string job) => runs.Value.Left.GetValueOrDefault(job);

    /*********
    ** Starting and stopping
    *********/
    public void Toggle()
    {
        if (runs.Value.Active)
            Stop();
        else
            Start();
    }

    /// <summary>Set off. Returns false, with a message on screen, if it can't.</summary>
    /// <param name="only">The one quest to do (<see cref="QuestJob.Quest"/>), or null for all of them.</param>
    public bool Start(string? only = null)
    {
        Run run = runs.Value;
        if (run.Active)
            Finish(run, "", QuestEnd.ByPlayer, quiet: true);
        if (!Context.IsWorldReady || Game1.currentLocation is null)
            return false;
        if (HomePilot.GoingHere)
            return Refuse("You're on the way home");
        if (FarmPilot.ActiveHere)
            return Refuse("Stop the farm chores first");
        if (Game1.eventUp || Game1.isFestival())
            return Refuse("Not while something is going on");
        if (Game1.player.isRidingHorse())
            return Refuse("Get off your horse first");
        // (Whatever else is on gives way: this was asked for after it.)
        ForagePilot.Instance?.Stop(quiet: true);
        ErrandPilot.Instance?.Stop(quiet: true);
        WalkPilot.Instance?.Stop(quiet: true);
        if (MinePilot.ActiveHere)
            return Refuse("Stop the mine descent first");
        if (!PilotInput.Available || run.Input.SlotTaken)
            return Refuse("This version of the game doesn't let the mod walk for you");

        Farmer player = Game1.player;
        if (QuestBook.Read(player).Count == 0 && QuestBook.Finished(player).Count == 0)
            return Refuse("There's nothing in your journal");
        run.Active = true;
        run.Tally = new Tally();
        run.Only = only;
        run.Permit = new Permit();
        run.SaidNo.Clear();
        run.Short.Clear();
        run.Left.Clear();
        run.Vain.Clear();
        run.Unreached.Clear();
        run.Open.Clear();
        run.Grounds.Clear();
        run.Question = null;
        run.AskAbout = null;
        run.Asked = run.Opened = run.Collecting = run.Unsaid = false;
        run.Now = null;
        run.View = null;
        run.YieldUntil = run.MessageSince = run.Interruptions = 0;
        if (run.RestoreUntil == 0)
            run.RowsTurned = 0;
        run.RestoreUntil = 0;
        run.HeldAt = int.MinValue / 2;
        run.Health = player.health;
        run.HandBefore = player.CurrentToolIndex;
        run.Input.PlayerSteering = false;
        run.Input.Install();
        Log?.Invoke($"begin {only ?? "all"}");
        if (only is null && QuestBook.Finished(player).Count > 0)
            OpenJournal(run);
        else
            ReadAll(run);
        run.Unsaid = only != NoQuest;
        return true;
    }

    /// <summary>Only collect what there is to collect in the journal.</summary>
    public bool CollectOnly()
    {
        if (!Start(NoQuest))
            return false;
        runs.Value.Collecting = true;
        OpenJournal(runs.Value);
        return true;
    }

    /// <summary>(No quest is called this: with only this one to do, there's none.)</summary>
    private const string NoQuest = "-";

    /// <summary>Stop this screen's round, if one is on.</summary>
    public void Stop(string message = "Quests stopped", bool quiet = false)
    {
        if (runs.Value.Active)
            Finish(runs.Value, message, QuestEnd.ByPlayer, quiet);
    }

    /// <summary>Stop every screen's round without a word (back at the title screen, or the day is over).</summary>
    public void Reset()
    {
        foreach (var pair in runs.GetActiveValues())
        {
            Run run = pair.Value;
            run.Active = false;
            run.Input.Remove();
            run.Left.Clear();
            LetGo(run);
        }
    }

    private static void LetGo(Run run)
    {
        run.Finder = null;
        run.Grounds.Clear();
        run.Jobs = new List<QuestJob>();
        run.Views.Clear();
        run.Open.Clear();
        run.Now = null;
        run.View = null;
        run.Question = null;
    }

    private static bool Refuse(string message)
    {
        Game1.addHUDMessage(new HUDMessage(message) { noIcon = true });
        Log?.Invoke($"refused: {message}");
        if (Instance is not null)
            Instance.runs.Value.Tally = new Tally { Ended = message };
        return false;
    }

    private void Finish(Run run, string message, QuestEnd how, bool quiet = false)
    {
        run.Active = false;
        if (run.Phase == Phase.Errand)
            ErrandPilot.Instance?.Stop(quiet: true);
        if (run.Phase == Phase.Walk)
            WalkPilot.Instance?.Stop(quiet: true);
        run.Input.Remove();
        Tally t = run.Tally;
        if (Context.IsWorldReady)
        {
            Farmer player = Game1.player;
            NoteDone(run);
            run.RestoreUntil = MineActions.RestoreRows(player, ref run.RowsTurned) ? 0 : Game1.ticks + RestoreWait;
            if (!player.UsingTool)
            {
                if (run.HandBefore >= 0 && run.HandBefore < Math.Min(12, player.Items.Count))
                    player.CurrentToolIndex = run.HandBefore;
            }
        }
        string done = Summary(t);
        t.How = how;
        t.Ended = how == QuestEnd.Done ? done.Length > 0 ? done : "There's nothing to be done about your quests right now" : message;
        Log?.Invoke($"end: {how}, {t.Ended}");
        foreach ((string title, string why) in t.Left)
            Log?.Invoke($"left: {title}: {why}");
        LetGo(run);
        if (quiet)
            return;
        Say(t.Ended);
        if (how != QuestEnd.Done)
        {
            if (done.Length > 0)
                Say(done);
            return;
        }
        // (What was left matters when it's over by itself; the Quests page has all of it.)
        const int shown = 2;
        foreach ((string title, string why) in t.Left.Take(shown))
            Say($"{title}: {why}");
        if (t.Left.Count > shown)
            Say($"And {t.Left.Count - shown} more left: see the Quests page");
    }

    /// <summary>"Quests done: Jodi's Request, Knee Therapy. 550g collected".</summary>
    private static string Summary(Tally t)
    {
        const int named = 3;
        string done = t.Done.Count == 0 ? "" : $"Done: {string.Join(", ", t.Done.Take(named))}{(t.Done.Count > named ? $" and {t.Done.Count - named} more" : "")}";
        return t.Collected == 0 ? done : $"{done}{(done.Length > 0 ? ". " : "")}{ErrandPilot.Money(t.Collected)} collected";
    }

    private void Say(string message)
    {
        Game1.addHUDMessage(new HUDMessage(message) { noIcon = true });
        monitor.Log(message, LogLevel.Info);
    }

    private string Key() => getConfig().QuestKey.IsBound ? getConfig().QuestKey.ToString() : "";

    /*********
    ** Each tick
    *********/
    /// <summary>Once a tick, before the game reads its input.</summary>
    public void Update()
    {
        Run run = runs.Value;
        if (!run.Active)
        {
            if (run.RestoreUntil != 0 && (!Context.IsWorldReady || Game1.ticks > run.RestoreUntil || MineActions.RestoreRows(Game1.player, ref run.RowsTurned)))
                run.RestoreUntil = 0;
            return;
        }
        try
        {
            Step(run);
        }
        catch (Exception ex)
        {
            Finish(run, "Quests stopped: something went wrong", QuestEnd.Interrupted);
            if (!loggedError)
            {
                loggedError = true;
                monitor.Log($"Doing the quests hit an error and stopped. Please report this.\n{ex}", LogLevel.Error);
            }
        }
    }

    private void Step(Run run)
    {
        Farmer player = Game1.player;
        int tick = Game1.ticks;

        // An errand or a walk has the farmer, and watches for everything there is to watch for.
        if (run.Phase == Phase.Errand)
        {
            if (!ErrandPilot.ActiveHere)
                ErrandOver(run, player);
            return;
        }
        if (run.Phase == Phase.Walk)
        {
            if (!WalkPilot.ActiveHere)
                WalkOver(run, player);
            return;
        }
        if (!Context.IsWorldReady || Game1.currentLocation is not { } place)
            return;

        // A cutscene (some quests end in one), or a question: the player's. It goes on when that's over.
        if (Game1.isFestival())
        {
            Finish(run, "Quests stopped: there's a festival here", QuestEnd.Interrupted);
            return;
        }
        if (Game1.eventUp)
        {
            Hold(run, tick);
            return;
        }
        IClickableMenu? menu = Game1.activeClickableMenu;
        if (run.Phase == Phase.Ask)
        {
            HearAnswer(run, player, menu);
            return;
        }
        if (menu is DialogueBox box)
        {
            Hold(run, tick);
            if (box.isQuestion)
                return;
            if (run.MessageSince == 0)
            {
                run.MessageSince = tick;
                Log?.Invoke($"the game says: {WantList.Line(box.getCurrentString())}");
            }
            if (tick - run.MessageSince > MessageWait && !box.transitioning)
            {
                box.receiveLeftClick(0, 0);
                // (There may be another page to it.)
                run.MessageSince = 0;
            }
            return;
        }
        run.MessageSince = 0;
        if (menu is not null)
        {
            if (InOurMenu(run, menu, player, tick))
                Hold(run, tick);
            else
                Finish(run, run.Input.Installed ? "Quests stopped: a menu opened" : "Quests stopped", run.Input.Installed ? QuestEnd.Interrupted : QuestEnd.ByPlayer);
            return;
        }
        if (run.Opened)
        {
            // It was open and now it isn't, and it wasn't shut from here: the player did that.
            Finish(run, "Quests stopped", QuestEnd.ByPlayer);
            return;
        }
        if (Game1.fadeToBlack || Game1.globalFade || Game1.locationRequest is not null || Game1.dialogueUp || Game1.IsChatting)
        {
            Hold(run, tick);
            return;
        }

        // While Esc is down the game drops whatever is holding keys for the player. Take that as "stop".
        if (!run.Input.Installed && (tick - run.HeldAt > AfterInterruption || !run.Input.Install()))
        {
            Finish(run, "Quests stopped", QuestEnd.ByPlayer);
            return;
        }
        if (player.health < run.Health)
        {
            Finish(run, "Quests stopped: you were hurt", QuestEnd.Interrupted);
            return;
        }
        run.Health = player.health;

        // The player's hands on the keys win; afterwards it goes on from wherever they've got to.
        if (run.Input.PlayerSteering)
        {
            run.Input.PlayerSteering = false;
            run.YieldUntil = tick + YieldTicks;
        }
        if (tick < run.YieldUntil)
        {
            if (run.Phase is Phase.Give or Phase.Box or Phase.Press)
                Reweigh(run);
            return;
        }
        if (player.UsingTool || player.isEating || !player.CanMove || player.freezePause > 0)
            return;

        switch (run.Phase)
        {
            case Phase.Read:
            case Phase.Weigh:
                long began = System.Diagnostics.Stopwatch.GetTimestamp();
                string at = run.Finder is null ? "reading the journal and the valley" : run.Looked < run.Jobs.Count ? run.Jobs[run.Looked].Title : "deciding";
                if (run.Phase == Phase.Read)
                    PlanAll(run, player);
                else
                    Weigh(run, player);
                double took = (System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                if (took > run.Tally.SlowestMs)
                {
                    (run.Tally.SlowestMs, run.Tally.SlowestAt) = (took, at);
                    Log?.Invoke($"the longest tick so far: {took:0.0} ms, {at}");
                }
                break;

            case Phase.Give:
                GiveIt(run, place, player, tick);
                break;

            case Phase.Notice:
                SeeWhatCame(run, player, tick);
                break;

            case Phase.Box:
                PressBox(run, player, tick);
                break;

            case Phase.Press:
                PressIt(run, player, tick);
                break;

            case Phase.Journal:
                // (Shut, by itself or from here: everything's collected.)
                JournalShut(run);
                break;
        }
    }

    /// <summary>Something is in the way for now: hold still until it's over.</summary>
    private static void Hold(Run run, int tick)
    {
        run.HeldAt = tick;
        run.Health = Math.Min(run.Health, Game1.player.health);
        if (run.Phase == Phase.Notice)
            run.Since = tick;
    }

    /// <summary>Let an errand or a walk have the farmer. (If none sets off after all, the keys missing for a moment doesn't mean "stop".)</summary>
    private static void LetGoOfKeys(Run run)
    {
        run.Input.Remove();
        run.HeldAt = Game1.ticks;
    }

    /// <summary>Take the farmer back from an errand or a walk.</summary>
    private static void TakeBack(Run run, Farmer player)
    {
        run.Health = player.health;
        run.HeldAt = Game1.ticks;
        run.Input.PlayerSteering = false;
    }

    /*********
    ** Drawing
    *********/
    /// <summary>While it's on: a line at the top of the screen saying what it's at, and how to stop.</summary>
    public void DrawHud(SpriteBatch batch)
    {
        Run run = runs.Value;
        if (!run.Active || !Context.IsWorldReady || Game1.activeClickableMenu is not null || Game1.eventUp)
            return;
        TopBar.Draw(batch, $"{Doing(run)}  ·  Esc stops");
    }

    private static string Doing(Run run)
    {
        if (run.Now is not QuestJob job || run.Phase is Phase.Read or Phase.Ask or Phase.Weigh or Phase.Journal)
            return "Doing your quests";
        string what = run.Phase == Phase.Errand && ErrandPilot.Instance?.Doing is { Length: > 0 } errand ? errand
            : run.View?.Person is string person ? $"On the way to {QuestBook.NameOf(person)}"
            : run.View?.Next ?? "";
        return what.Length > 0 ? $"{job.Title}: {what}" : job.Title;
    }
}
