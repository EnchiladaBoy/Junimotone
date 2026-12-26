using System;
using System.Collections.Generic;
using System.Linq;
using Junimotone.Core;
using Junimotone.Farming;
using Junimotone.Homing;
using Junimotone.Items;
using Junimotone.Menu;
using Junimotone.Mining;
using Junimotone.People;
using Junimotone.Quests;
using Junimotone.Walking;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.Locations;
using StardewValley.Menus;
using StardewValley.Tools;

namespace Junimotone.Foraging;

/// <summary>
/// Goes round the valley and gathers what's growing wild today: what lies about, spring onions, berries,
/// and with a hoe what's buried. It works out a round first (<see cref="ForageRound"/>), one that has the
/// farmer done in time for the way home.
/// <para>
/// Like everything else here that acts for the player, it only presses buttons. The walking is
/// <see cref="WalkPilot"/>'s; the picking is the action button, and the digging the hoe.
/// </para>
/// </summary>
internal sealed partial class ForagePilot
{
    /*********
    ** Tuning
    *********/
    /// <summary>How long to keep trying to turn the toolbar back at the end, if the game won't have it yet (ticks).</summary>
    private const int RestoreWait = 180;

    /// <summary>After the player touches the movement keys, leave everything to them for this long (ticks).</summary>
    private const int YieldTicks = 60;

    /// <summary>How long after acting on a thing to wait for it to be gone (ticks).</summary>
    private const int ActWait = 100;

    /// <summary>How long what falls gets to leave the bush or the hole, before it's looked for (ticks).</summary>
    private const int DropWait = 12;

    /// <summary>How long what fell close by gets to come to the farmer by itself (ticks).</summary>
    private const int DrawnIn = 150;

    /// <summary>How long what fell gets to come to rest (ticks).</summary>
    private const int Settles = 120;

    /// <summary>How far from the bush or the hole what fell is looked for (tiles).</summary>
    private const float DropReach = 12f;

    /// <summary>How many times fallen things are walked to before the rest is left.</summary>
    private const int DropWalks = 5;

    /// <summary>How long one of the game's message boxes stays up before it's clicked away (ticks).</summary>
    private const int MessageWait = 90;

    /// <summary>How long after a monster was last about a wound still counts as its doing (ticks).</summary>
    private const int FightTicks = 300;

    /// <summary>How long reading other places ahead of time may take in any one tick (ms).</summary>
    private const double AheadBudget = 1.0;

    /// <summary>How often the same thing is tried before it's left.</summary>
    private const int Tries = 3;

    private enum Phase
    {
        /// <summary>Waiting to know how long home is from everywhere.</summary>
        Chart,

        /// <summary>Reading the places there are and the ways between them.</summary>
        Look,

        /// <summary>Deciding which place is next.</summary>
        Weigh,

        /// <summary>Looking that place over, before setting off to it.</summary>
        Check,

        /// <summary>In the place: working out the way past everything in it, a little each tick.</summary>
        Measure,

        /// <summary>Going on to the next thing.</summary>
        Next,

        /// <summary>On the way: the walk has the farmer.</summary>
        Walk,

        /// <summary>There: about to pick, shake or dig.</summary>
        Act,

        /// <summary>Done that, and waiting for what comes of it.</summary>
        Wait,

        /// <summary>Picking up what fell.</summary>
        Drops,
    }

    /// <summary>How a round ended.</summary>
    public enum ForageEnd
    {
        None,

        /// <summary>There's nothing more to be had today.</summary>
        Done,

        /// <summary>The player stopped it.</summary>
        ByPlayer,

        /// <summary>Something else did.</summary>
        Interrupted,
    }

    /// <summary>What happened, for testing.</summary>
    public sealed class Tally
    {
        /// <summary>The places it gathered in, in order.</summary>
        public readonly List<string> Places = new();

        /// <summary>What it brought, by the game's ids.</summary>
        public readonly Dictionary<string, int> Got = new();

        /// <summary>What it left behind, by why.</summary>
        public Dictionary<string, int> Left = new();
        public string Ended = "", Note = "";
        public ForageEnd How;
        public int Picked, Shaken, Dug, Walks, Rounds;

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

        /// <summary>The one place to stay in, or null for everywhere.</summary>
        public string? Only;

        public Finder? Finder;
        public HomeField? Home;

        /// <summary>The place being gathered in or gone to, how many things are waiting there, and the one after it.</summary>
        public GameLocation? Target;
        public int Waiting;
        public string? After;

        /// <summary>
        /// What's in this place but in another part of it, which there's no way to but out and in again somewhere
        /// else (the backwoods are like that where the farm's side is overgrown). And how often that was found.
        /// </summary>
        public readonly HashSet<(string Place, Point Tile)> Apart = new();
        public readonly Dictionary<(string Place, Point Tile), int> ApartTimes = new();

        /// <summary>What's to be left in each place, and why, as it was last seen.</summary>
        public readonly Dictionary<string, Dictionary<string, int>> LeftIn = new();

        /// <summary>For a farmhand, whose game forgets a place on leaving it: where in it there was more, on the other side.</summary>
        public readonly Dictionary<string, Point> GoBack = new();

        /// <summary>The place that was looked over last, for as long as the farmer is in it.</summary>
        public string? LookedIn;

        /// <summary>On the way round to there.</summary>
        public bool Around;

        /// <summary>Things that couldn't be had, places that can't be gone to, and why.</summary>
        public readonly Dictionary<(string Place, Point Tile), string> Failed = new();
        public readonly Dictionary<string, string> Closed = new();
        public readonly HashSet<Way> Shut = new();

        /// <summary>Places a farmhand has been to, which their game knows about since.</summary>
        public readonly HashSet<string> Seen = new();

        /// <summary>What every place looks like. They're read a little at a time while there's nothing better to do, and kept for the round.</summary>
        public readonly Dictionary<string, GroundScanner> Grounds = new();
        public readonly List<GameLocation> ToRead = new();
        public bool ReadListed;

        /// <summary>What's to be gathered in the place that's next.</summary>
        public List<Wild> There = new();

        /// <summary>In the place: the ways through it, the things, and how far it is between them.</summary>
        public readonly MineRoute Route = new(), Scratch = new();
        public GameLocation? MeasuredIn, RouteIn;
        public bool GroundRead;
        public readonly List<Wild> Things = new();
        public float[] FromHere = Array.Empty<float>(), ToEnd = Array.Empty<float>();
        public float[,] Between = new float[0, 0];
        public int Measured;
        public Point? WayOut;
        public readonly List<Wild> Queue = new();

        public Wild? Now;
        public int Side, Attempts, Unreached;
        public bool BothSides;

        /// <summary>The walk has the farmer; to where, if not to the next thing.</summary>
        public bool Walking, ToDrops, ToLook;
        public readonly HashSet<Debris> LayBefore = new();
        public readonly HashSet<Point> DropsTried = new();
        public int DropsWalked;

        /// <summary>It's over, but for walking out of where there are monsters: what to say then.</summary>
        public bool Leaving;

        public int YieldUntil, Health, MessageSince, HandBefore, RowsTurned, RestoreUntil, FoughtAt;
        public bool Fighting;
        public readonly Dictionary<string, int> PackBefore = new();
        public readonly List<Food> Foods = new();
        public Tally Tally = new();
    }

    private readonly IMonitor monitor;
    private readonly Func<ModConfig> getConfig;
    private readonly PerScreen<Run> runs = new(() => new Run());
    private bool loggedError;

    public ForagePilot(Func<ModConfig> getConfig, IMonitor monitor)
    {
        this.getConfig = getConfig;
        this.monitor = monitor;
        Instance = this;
    }

    /// <summary>Set by test tools to hear what the pilot decides, one line each. Unset in normal play.</summary>
    internal static Action<string>? Log { get; set; }

    public static ForagePilot? Instance { get; private set; }

    /// <summary>Whether it's at work on this screen.</summary>
    public static bool ActiveHere => Instance is not null && Instance.runs.Value.Active;

    /// <summary>Whether it's at work on this screen with a monster close by: the combat help is on for that.</summary>
    public static bool FightingHere => Instance is not null && Instance.runs.Value is { Active: true, Fighting: true };

    /// <summary>What has happened on this screen's round (the last one, if none is on).</summary>
    public Tally Report => runs.Value.Tally;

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
    public bool Start()
    {
        Run run = runs.Value;
        if (run.Active)
            return true;
        if (!Context.IsWorldReady || Game1.currentLocation is not { } place)
            return false;
        if (HomePilot.GoingHere)
            return Refuse("You're on the way home");
        if (FarmPilot.ActiveHere)
            return Refuse("Stop the farm chores first");
        if (MinePilot.ActiveHere && !QuestPilot.ActiveHere)
            return Refuse("Stop the mine descent first");
        if (Game1.eventUp || Game1.isFestival())
            return Refuse("Not while something is going on");
        if (place is MineShaft or VolcanoDungeon)
            return Refuse("There's nothing to forage down here: climb out first");
        if (Game1.player.isRidingHorse())
            return Refuse("Get off your horse first");
        // (An errand or a walk to someone gives way: this was asked for after it.)
        QuestPilot.Instance?.Stop(quiet: true);
        ErrandPilot.Instance?.Stop(quiet: true);
        WalkPilot.Instance?.Stop(quiet: true);
        if (!PilotInput.Available || run.Input.SlotTaken)
            return Refuse("This version of the game doesn't let the mod walk for you");

        Farmer player = Game1.player;
        run.Active = true;
        run.Tally = new Tally();
        run.Phase = Phase.Chart;
        run.Since = Game1.ticks;
        run.Only = getConfig().Foraging.Everywhere ? null : place.NameOrUniqueName;
        run.Finder = null;
        run.Home = null;
        run.Target = null;
        run.After = null;
        run.Waiting = 0;
        run.Failed.Clear();
        run.Closed.Clear();
        run.Shut.Clear();
        run.Seen.Clear();
        run.Apart.Clear();
        run.ApartTimes.Clear();
        run.GoBack.Clear();
        run.LookedIn = null;
        run.LeftIn.Clear();
        run.RouteIn = null;
        ForgetGrounds(run);
        run.Queue.Clear();
        run.Things.Clear();
        run.MeasuredIn = null;
        run.Now = null;
        run.Walking = run.ToDrops = run.ToLook = run.Leaving = run.Fighting = run.Around = false;
        run.YieldUntil = run.MessageSince = 0;
        if (run.RestoreUntil == 0)
            run.RowsTurned = 0;
        run.RestoreUntil = 0;
        run.FoughtAt = int.MinValue / 2;
        run.Health = player.health;
        run.HandBefore = player.CurrentToolIndex;
        CountPack(player, run.PackBefore);
        run.Input.PlayerSteering = false;
        run.Input.Install();
        Say($"Foraging{(run.Only is null ? "" : " here")}. Esc{(Key() is { Length: > 0 } key ? $" or {key}" : "")} stops it");
        return true;
    }

    /// <summary>Stop this screen's round, if one is on.</summary>
    public void Stop(string message = "Foraging stopped", bool quiet = false)
    {
        if (runs.Value.Active)
            Finish(runs.Value, message, ForageEnd.ByPlayer, quiet);
    }

    /// <summary>Stop every screen's round without a word (back at the title screen, or the day is over).</summary>
    public void Reset()
    {
        foreach (var pair in runs.GetActiveValues())
        {
            Run run = pair.Value;
            run.Active = false;
            run.Fighting = false;
            run.Finder = null;
            run.Home = null;
            run.Input.Remove();
        }
    }

    private static bool Refuse(string message)
    {
        Game1.addHUDMessage(new HUDMessage(message) { noIcon = true });
        Log?.Invoke($"refused: {message}");
        if (Instance is not null)
            Instance.runs.Value.Tally = new Tally { Ended = message };
        return false;
    }

    private void Finish(Run run, string message, ForageEnd how, bool quiet = false)
    {
        run.Active = false;
        run.Fighting = false;
        if (run.Walking && WalkPilot.ActiveHere)
            WalkPilot.Instance!.Stop(quiet: true);
        run.Walking = false;
        run.Input.Remove();
        run.Finder = null;
        run.Home = null;
        run.Target = null;
        run.Queue.Clear();
        run.Things.Clear();
        run.LayBefore.Clear();
        run.RouteIn = null;
        ForgetGrounds(run);
        Tally t = run.Tally;
        if (Context.IsWorldReady)
        {
            Farmer player = Game1.player;
            run.RestoreUntil = MineActions.RestoreRows(player, ref run.RowsTurned) ? 0 : Game1.ticks + RestoreWait;
            if (!player.UsingTool)
            {
                if (run.HandBefore >= 0 && run.HandBefore < Math.Min(12, player.Items.Count))
                    player.CurrentToolIndex = run.HandBefore;
            }
            var now = new Dictionary<string, int>();
            CountPack(player, now);
            foreach (KeyValuePair<string, int> pair in now)
            {
                int more = pair.Value - run.PackBefore.GetValueOrDefault(pair.Key);
                if (more > 0)
                    t.Got[pair.Key] = more;
            }
        }
        string got = Basket(t.Got);
        t.How = how;
        t.Ended = how == ForageEnd.Done ? got.Length > 0 ? got : "There's nothing to forage right now" : message;
        // (What was left matters when it's over by itself; someone who stopped it knows.)
        t.Note = how == ForageEnd.Done ? LeftBehind(t.Left) : got;
        Log?.Invoke($"end: {how}, {t.Ended}; {t.Note}");
        if (quiet)
            return;
        Say(t.Ended);
        if (t.Note.Length > 0)
            Say(t.Note);
    }

    /// <summary>What the farmer carries, tools left out: how many of each kind.</summary>
    private static void CountPack(Farmer player, Dictionary<string, int> counts)
    {
        counts.Clear();
        foreach (Item? item in player.Items)
        {
            if (item is not null and not Tool)
                counts[item.QualifiedItemId] = counts.GetValueOrDefault(item.QualifiedItemId) + item.Stack;
        }
    }

    /// <summary>"Foraged 23: 9 Leeks, 6 Daffodils, ...", the most of a kind first.</summary>
    private static string Basket(Dictionary<string, int> got)
    {
        const int Named = 6;
        if (got.Count == 0)
            return "";
        List<string> kinds = got.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key, StringComparer.Ordinal).Select(pair =>
        {
            string name = ItemRegistry.GetDataOrErrorItem(pair.Key).DisplayName;
            return $"{pair.Value} {(pair.Value == 1 ? name : Lexicon.makePlural(name))}";
        }).ToList();
        string list = kinds.Count <= Named + 1 ? string.Join(", ", kinds) : $"{string.Join(", ", kinds.Take(Named))} and {kinds.Count - Named} other kinds";
        return $"Foraged {got.Values.Sum()}: {list}";
    }

    private static string LeftBehind(Dictionary<string, int> left) =>
        left.Count == 0 ? "" : "Left behind: " + string.Join(", ", left.OrderByDescending(pair => pair.Value).Select(pair => $"{pair.Value} ({pair.Key})"));

    private void Say(string message)
    {
        Game1.addHUDMessage(new HUDMessage(message) { noIcon = true });
        monitor.Log(message, LogLevel.Info);
    }

    private string Key() => getConfig().ForageKey.IsBound ? getConfig().ForageKey.ToString() : "";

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
            Finish(run, "Foraging stopped: something went wrong", ForageEnd.Interrupted);
            if (!loggedError)
            {
                loggedError = true;
                monitor.Log($"Foraging hit an error and stopped. Please report this.\n{ex}", LogLevel.Error);
            }
        }
    }

    private void Step(Run run)
    {
        Farmer player = Game1.player;
        int tick = Game1.ticks;
        if (!Context.IsWorldReady || Game1.currentLocation is not { } place)
            return;
        run.Home = HomePilot.Instance?.MapHome(player, hurry: run.Phase == Phase.Chart) ?? run.Home;
        ReadAhead(run, player);
        if (run.LookedIn != place.NameOrUniqueName)
            run.LookedIn = null;

        // Among monsters: the weapon out, a meal when it's needed, and away when that's not enough.
        run.Fighting = Guard.Monsters(place, player, near: true);
        if (run.Fighting)
            run.FoughtAt = tick;
        if (player.health < run.Health && tick - run.FoughtAt > FightTicks)
        {
            Finish(run, "Foraging stopped: you were hurt", ForageEnd.Interrupted);
            return;
        }
        run.Health = player.health;
        MiningSettings fighting = getConfig().Mining;
        bool danger = run.Fighting && !run.Leaving && Guard.InDanger(player, place, fighting, run.Foods);

        // The way there turned out longer than it looked, and home is as far as there's time for: that's it for today.
        if (!run.Leaving && run.Phase is not (Phase.Chart or Phase.Look or Phase.Weigh) && run.Home is not null && !Game1.globalFade
            && run.Home.Ticks(place.NameOrUniqueName, player.TilePoint.X, player.TilePoint.Y) is float home && float.IsFinite(home) && HomeRules.Trip(home) >= TimeLeft)
        {
            OutOfTime(run, player, place);
            return;
        }

        // On the way: the walk watches for everything there is to watch for.
        if (run.Walking)
        {
            if (!WalkPilot.ActiveHere)
            {
                run.Walking = false;
                Arrived(run, player, place);
                return;
            }
            if (danger)
                Flee(run, place);
            else if (!run.ToDrops && !run.Leaving && run.Now is not null && !ReferenceEquals(run.MeasuredIn, place) && run.Target?.NameOrUniqueName == place.NameOrUniqueName && !Game1.globalFade)
            {
                // In the place it was going to: now that it can be seen, the way past everything here.
                TakeOver(run);
                run.Phase = Phase.Measure;
            }
            else if (!Context.IsMainPlayer && run.LookedIn is null && !run.ToDrops && !run.Leaving && run.Only is null && !run.Seen.Contains(place.NameOrUniqueName)
                && !run.Closed.ContainsKey(place.NameOrUniqueName) && !FarmPilot.AlwaysKnown(place) && Wilds.MayGrowIn(place) && !Game1.globalFade && Game1.locationRequest is null)
            {
                // (A farmhand, passing through somewhere they haven't seen today: this is when to see it.)
                Log?.Invoke($"looking round {place.NameOrUniqueName} in passing");
                TakeOver(run);
                run.ToLook = false;
                Again(run);
            }
            else if (run.Fighting)
                Guard.LookAfter(player, place, fighting, run.Foods, ref run.RowsTurned, Log);
            return;
        }

        if (Game1.eventUp)
        {
            Finish(run, "Foraging stopped: something is happening here", ForageEnd.Interrupted);
            return;
        }
        // The game's own boxes. A message is clicked away after a moment (a lost book in the ground has one); a question is the player's.
        IClickableMenu? menu = Game1.activeClickableMenu;
        if (menu is DialogueBox box)
        {
            if (box.isQuestion)
            {
                if (WalkPilot.RidingHere)
                    return;
                Finish(run, "Foraging stopped: the game is asking you something", ForageEnd.Interrupted);
                return;
            }
            if (run.MessageSince == 0)
                run.MessageSince = tick;
            if (tick - run.MessageSince > MessageWait && !box.transitioning)
            {
                box.receiveLeftClick(0, 0);
                run.Since = tick;
            }
            return;
        }
        run.MessageSince = 0;
        if (menu is not null)
        {
            // (Esc brings up the game's menu too, and takes the keys away as it does.)
            Finish(run, run.Input.Installed ? "Foraging stopped: a menu opened" : "Foraging stopped", run.Input.Installed ? ForageEnd.Interrupted : ForageEnd.ByPlayer);
            return;
        }
        if (Game1.fadeToBlack || Game1.globalFade || Game1.locationRequest is not null || Game1.dialogueUp || Game1.IsChatting)
            return;

        // While Esc is down the game drops whatever is holding keys for the player. Take that as "stop".
        if (!run.Input.Installed)
        {
            Finish(run, "Foraging stopped", ForageEnd.ByPlayer);
            return;
        }

        // The player's hands on the keys win; afterwards the way is worked out again from wherever they've got to.
        if (run.Input.PlayerSteering)
        {
            run.Input.PlayerSteering = false;
            run.YieldUntil = tick + YieldTicks;
        }
        if (tick < run.YieldUntil)
        {
            if (run.Phase is not (Phase.Chart or Phase.Look))
                Again(run);
            return;
        }
        // An upgraded hoe charges while the tool button is held: let go at once, so that it digs the one tile.
        if (player.UsingTool && player.canReleaseTool && player.CurrentTool is Hoe)
            run.Input.ReleaseTool = true;
        if (player.UsingTool || player.isEating || !player.CanMove || player.freezePause > 0)
            return;
        if (danger)
        {
            Flee(run, place);
            return;
        }
        if (run.Fighting && Guard.LookAfter(player, place, fighting, run.Foods, ref run.RowsTurned, Log))
            return;

        switch (run.Phase)
        {
            case Phase.Chart:
                if (run.Home is not null || tick - run.Since > ChartWait)
                    run.Phase = Phase.Look;
                break;

            case Phase.Look:
                Timed(run, "reading the ways", () => run.Finder = new Finder(player, look: false, run.Grounds));
                run.Phase = Phase.Weigh;
                break;

            case Phase.Weigh:
                Timed(run, "choosing the round", () => Weigh(run, player, place));
                break;

            case Phase.Check:
                Timed(run, "looking a place over", () => Check(run, player));
                break;

            case Phase.Measure:
                Timed(run, "measuring a place", () => Measure(run, player, place));
                break;

            case Phase.Next:
                Next(run, player, place);
                break;

            case Phase.Act:
                Act(run, place, player, tick);
                break;

            case Phase.Wait:
                Wait(run, place, player, tick);
                break;

            case Phase.Drops:
                PickUpDrops(run, place, player, tick);
                break;
        }
    }

    private static void Timed(Run run, string doing, Action act)
    {
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        act();
        double took = (System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        if (took > run.Tally.SlowestMs)
        {
            run.Tally.SlowestMs = took;
            run.Tally.SlowestAt = doing;
        }
    }

    /// <summary>Forget the way that was worked out, and work it out again from here.</summary>
    private static void Again(Run run)
    {
        run.Queue.Clear();
        run.MeasuredIn = null;
        run.Now = null;
        run.ToDrops = false;
        run.Phase = Phase.Look;
    }

    /// <summary>Take the farmer back from the walk.</summary>
    private static void TakeOver(Run run)
    {
        run.Walking = run.Around = false;
        WalkPilot.Instance!.Stop(quiet: true);
        run.Input.PlayerSteering = false;
        run.Input.Install();
    }

    /// <summary>Low on health among monsters, with nothing to eat: this place isn't worth it.</summary>
    private void Flee(Run run, GameLocation place)
    {
        Log?.Invoke($"too dangerous in {place.NameOrUniqueName}, at health {Game1.player.health}");
        run.Closed[place.NameOrUniqueName] = "too dangerous there";
        if (run.Walking)
            TakeOver(run);
        Again(run);
    }

    /*********
    ** Reading ahead
    *********/
    /// <summary>Ask about the walls of the places there are, one after the other, a little each tick: all at once it would show.</summary>
    private static void ReadAhead(Run run, Farmer player)
    {
        if (!run.ReadListed)
        {
            if (run.Finder is null)
                return;
            run.ReadListed = true;
            foreach (GameLocation place in run.Finder.Places())
            {
                if (place.IsOutdoors && FarmPilot.Known(place) && (run.Only is null || run.Only == place.NameOrUniqueName))
                    run.ToRead.Add(place);
            }
        }
        // (The place being measured or looked over is being read already.)
        if (run.ToRead.Count == 0 || run.Phase is Phase.Measure or Phase.Check)
            return;
        GameLocation next = run.ToRead[0];
        if (GroundOf(run, next).Prepare(next, player, Budget(AheadBudget)))
            run.ToRead.RemoveAt(0);
    }

    private static GroundScanner GroundOf(Run run, GameLocation place)
    {
        if (!run.Grounds.TryGetValue(place.NameOrUniqueName, out GroundScanner? ground))
            run.Grounds[place.NameOrUniqueName] = ground = new GroundScanner();
        return ground;
    }

    private static void ForgetGrounds(Run run)
    {
        run.Grounds.Clear();
        run.ToRead.Clear();
        run.ReadListed = false;
    }

    /// <summary>A clock that says when so many milliseconds are over.</summary>
    private static Func<bool> Budget(double ms) => GroundScanner.After(ms);

    /// <summary>A train is going through: there's no crossing the tracks for now.</summary>
    private static bool TrainIn(GameLocation place) => place is Railroad { train.Value: not null };

    /*********
    ** Walking
    *********/
    /// <summary>Send the farmer to a thing; <see cref="Arrived"/> has what came of it.</summary>
    private void GoTo(Run run, Wild wild)
    {
        run.Now = wild;
        run.Target = wild.Place;
        WalkTo(run, wild.Place, new Point(wild.Tile.X + run.Side, wild.Tile.Y), onTile: false, straight: wild.Kind == WildKind.Buried);
    }

    private void WalkTo(Run run, GameLocation place, Point tile, bool onTile, bool straight)
    {
        run.Phase = Phase.Walk;
        run.Input.Remove();
        run.Tally.Walks++;
        run.Finder ??= new Finder(Game1.player, look: false, run.Grounds);
        if (WalkPilot.Instance!.StartTo(place, tile, onTile, straight, run.Finder.Graph, brave: true, run.Shut, run.Grounds))
            run.Walking = true;
        else
            Finish(run, "Foraging stopped: can't walk right now", ForageEnd.Interrupted);
    }

    /// <summary>The walk is over: there, or not.</summary>
    private void Arrived(Run run, Farmer player, GameLocation place)
    {
        WalkPilot.Tally walk = WalkPilot.Instance!.Report;
        run.Shut.UnionWith(WalkPilot.Instance.ShutWays);
        bool around = run.Around;
        run.Around = false;
        run.Health = player.health;
        if (walk.How is WalkPilot.WalkEnd.Reached or WalkPilot.WalkEnd.NoWay)
        {
            if (!run.Input.Install())
            {
                Finish(run, "Foraging stopped", ForageEnd.Interrupted);
                return;
            }
            run.Since = Game1.ticks;
            run.Input.PlayerSteering = false;
        }
        if (run.Leaving)
        {
            Finish(run, "", walk.How == WalkPilot.WalkEnd.ByPlayer ? ForageEnd.ByPlayer : ForageEnd.Done);
            return;
        }
        string why = walk.Why.Length > 0 ? walk.Why : walk.Shut;
        switch (walk.How)
        {
            case WalkPilot.WalkEnd.Reached when run.ToLook:
                run.ToLook = false;
                run.Phase = Phase.Look;
                break;

            case WalkPilot.WalkEnd.Reached:
                run.Phase = run.ToDrops ? Phase.Drops : Phase.Act;
                run.ToDrops = false;
                break;

            case WalkPilot.WalkEnd.NoWay when around:
                foreach ((string, Point) key in run.Apart)
                    run.Failed[key] = OutOfReach;
                run.ToLook = false;
                Again(run);
                break;

            case WalkPilot.WalkEnd.NoWay:
                Log?.Invoke(run.ToDrops ? $"couldn't get to what fell from {run.Now?.Kind} {run.Now?.Key}: {why}" : $"couldn't get to {run.Now?.Kind} {run.Now?.Key}: {why}");
                if (run.ToDrops)
                {
                    run.ToDrops = false;
                    run.Phase = Phase.Drops;
                }
                else if (run.Target is { } target && target.NameOrUniqueName != place.NameOrUniqueName)
                {
                    // Shut on the way: a festival being set up in town, for one.
                    run.ToLook = false;
                    run.Closed[target.NameOrUniqueName] = OutOfReach;
                    Again(run);
                }
                else if (run.Now is not Wild now || TrainIn(place))
                    Again(run);   // (a train is through in no time)
                else if (now.Width > 1 && !run.BothSides)
                {
                    // (A bush: from its other end.)
                    run.BothSides = true;
                    run.Side = now.Width - 1 - run.Side;
                    GoTo(run, now);
                }
                else if (Guard.Monsters(place, player, near: true) && ++run.Unreached < Tries)
                {
                    run.BothSides = false;
                    GoTo(run, now);   // (a slime in the way isn't there for long)
                }
                else
                    Fail(run, OutOfReach);
                break;

            case WalkPilot.WalkEnd.ByPlayer:
                Finish(run, "Foraging stopped", ForageEnd.ByPlayer);
                break;

            default:
                Finish(run, walk.Ended.Replace("Walking stopped", "Foraging stopped"), ForageEnd.Interrupted);
                break;
        }
    }

    /// <summary>This one can't be had: don't try it again.</summary>
    private static void Fail(Run run, string why)
    {
        if (run.Now is Wild wild)
        {
            run.Failed[wild.Key] = why;
            Log?.Invoke($"giving up on {wild.Kind} {wild.Key}: {why}");
        }
        run.Now = null;
        run.Phase = Phase.Next;
    }

    /*********
    ** Gathering
    *********/
    private void Act(Run run, GameLocation place, Farmer player, int tick)
    {
        Wild wild = run.Now!;
        if (!wild.StillThere(place))
        {
            // (Someone else had it.)
            run.Phase = Phase.Next;
            return;
        }
        if (!MineActions.CanAct(player))
            return;
        run.LayBefore.Clear();
        foreach (Debris debris in place.debris)
            run.LayBefore.Add(debris);
        if (wild.Kind == WildKind.Buried)
        {
            int slot = FarmScanner.FindTool(player, FarmTool.Hoe);
            if (slot < 0)
            {
                Fail(run, NoHoe);
                return;
            }
            if (!MineActions.Hold(player, player.Items[slot], ref run.RowsTurned))
                return;
            MineActions.Swing(player, wild.Tile);
        }
        else
        {
            if (!MineActions.FreeHand(player, ref run.RowsTurned))
                return;
            ActionPress.Press(player, new Point(wild.Tile.X + Math.Min(run.Side, wild.Width - 1), wild.Tile.Y));
        }
        run.Attempts++;
        run.Since = tick;
        run.Phase = Phase.Wait;
    }

    private void Wait(Run run, GameLocation place, Farmer player, int tick)
    {
        Wild wild = run.Now!;
        if (wild.StillThere(place))
        {
            if (tick - run.Since <= ActWait)
                return;
            if (run.Attempts >= Tries)
                Fail(run, wild.Kind == WildKind.Buried ? "it wouldn't come up" : NoRoom);
            else
                run.Phase = Phase.Act;
            return;
        }
        switch (wild.Kind)
        {
            case WildKind.Buried:
                run.Tally.Dug++;
                if (place.IsFarm)
                    FarmScanner.MarkHole(place, wild.Tile);   // (nothing's to be planted in it)
                break;
            case WildKind.Berries:
                run.Tally.Shaken++;
                break;
            default:
                run.Tally.Picked++;
                break;
        }
        run.Waiting = Math.Max(0, run.Waiting - 1);
        run.Since = tick;
        run.DropsWalked = 0;
        run.DropsTried.Clear();
        run.Phase = wild.Falls ? Phase.Drops : Phase.Next;
    }

    /// <summary>What came off the bush or out of the hole is on the ground: what isn't drawn in by itself is walked to.</summary>
    private void PickUpDrops(Run run, GameLocation place, Farmer player, int tick)
    {
        if (tick - run.Since < DropWait)
            return;
        Wild wild = run.Now!;
        var from = new Vector2((wild.Tile.X + wild.Width / 2f) * 64f, wild.Tile.Y * 64f + 32f);
        Vector2 stand = player.getStandingPosition();
        Vector2? nearest = null;
        float best = float.PositiveInfinity, pull = player.GetAppliedMagneticRadius();
        foreach (Debris debris in place.debris)
        {
            if (run.LayBefore.Contains(debris) || debris.Chunks.Count == 0 || ItemIn(debris) is not Item item || !player.HasRoomFor(item))
                continue;
            Vector2 at = debris.Chunks[0].position.Value + new Vector2(32f, 32f), off = at - stand;
            // (In co-op it's sometimes flung right past whoever it was being drawn to. What another player threw down is theirs.)
            if (Math.Min(Vector2.Distance(at, from), off.Length()) > DropReach * 64f || debris.DroppedByPlayerID.Value != 0L)
                continue;
            // (Near enough to be drawn in: that takes a moment longer.)
            if (Math.Abs(off.X) <= pull && Math.Abs(off.Y) <= pull && tick - run.Since < DrawnIn)
                return;
            // (Still in the air: where it comes down is what counts.)
            if (tick - run.Since < Settles && (debris.Chunks[0].xVelocity.Value != 0f || debris.Chunks[0].yVelocity.Value != 0f))
                return;
            var tile = new Point((int)(at.X / 64f), (int)(at.Y / 64f));
            if (off.Length() < best && !run.DropsTried.Contains(tile))
            {
                best = off.Length();
                nearest = at;
            }
        }
        if (nearest is not Vector2 drop || run.DropsWalked >= DropWalks)
        {
            if (Log is not null && place.debris.Count(debris => !run.LayBefore.Contains(debris) && debris.Chunks.Count > 0 && ItemIn(debris) is not null) is > 0 and int lost)
                Log($"left {lost} that fell from {wild.Kind} {wild.Key}, from {player.TilePoint}, after {run.DropsWalked} walks: {string.Join(", ", place.debris.Where(debris => !run.LayBefore.Contains(debris) && debris.Chunks.Count > 0).Select(debris => debris.Chunks[0].position.Value / 64f))}");
            run.Phase = Phase.Next;
            return;
        }
        // (Once each.)
        run.DropsTried.Add(new Point((int)(drop.X / 64f), (int)(drop.Y / 64f)));
        if (WithinPull(run, place, player, drop, pull) is not Point near)
            return;   // (and on to the next one)
        run.DropsWalked++;
        run.ToDrops = true;
        WalkTo(run, place, near, onTile: true, straight: false);
    }

    /// <summary>
    /// The nearest tile to go to from which something on the ground is drawn in. (It may well lie where nobody can
    /// stand: on the bush itself, or behind it.) Null if there's none.
    /// </summary>
    private static Point? WithinPull(Run run, GameLocation place, Farmer player, Vector2 drop, float pull)
    {
        // (From wherever in the tile the farmer comes to a stop, if there's such a tile; or else from the middle of it.)
        const float Surely = 36f, Hardly = 12f;
        MineGrid grid = GroundOf(run, place).Grid;
        run.Scratch.Build(grid, player.TilePoint.X, player.TilePoint.Y);
        int reach = (int)(pull / 64f) + 1, x = (int)(drop.X / 64f), y = (int)(drop.Y / 64f);
        foreach (float shy in new[] { Surely, Hardly })
        {
            Point? best = null;
            float least = float.PositiveInfinity;
            for (int i = x - reach; i <= x + reach; i++)
            {
                for (int j = y - reach; j <= y + reach; j++)
                {
                    if (Math.Abs(i * 64f + 32f - drop.X) > pull - shy || Math.Abs(j * 64f + 32f - drop.Y) > pull - shy || !grid.IsOpen(i, j))
                        continue;
                    float cost = run.Scratch.CostTo(i, j);
                    if (cost < least)
                        (best, least) = (new Point(i, j), cost);
                }
            }
            if (best is not null)
                return best;
        }
        return null;
    }

    /// <summary>What a thing on the ground is, or null for splinters and the like.</summary>
    private static Item? ItemIn(Debris debris)
    {
        if (debris.item is not null)
            return debris.item;
        return string.IsNullOrEmpty(debris.itemId.Value) ? null : ItemRegistry.Create(debris.itemId.Value, 1, debris.itemQuality, allowNull: true);
    }

    /*********
    ** Drawing
    *********/
    /// <summary>While it's at work: a line at the top of the screen saying where, how much is left there, and how to stop.</summary>
    public void DrawHud(SpriteBatch batch)
    {
        Run run = runs.Value;
        if (!run.Active || !Context.IsWorldReady || Game1.activeClickableMenu is not null || Game1.eventUp)
            return;
        TopBar.Draw(batch, Line(run) + "  ·  Esc stops");
    }

    /// <summary>That line, for this screen.</summary>
    internal string Line() => Line(runs.Value);

    private static string Line(Run run)
    {
        if (run.Leaving)
            return "Foraging  ·  on the way out of here";
        if (run.Target is not { } target)
            return "Foraging  ·  working out the round";
        string name = WalkPilot.InASentence(Whereabouts.PlaceName(target));
        if (run.Around)
            return $"Foraging  ·  round to the other side of {name}, {run.Waiting} there";
        if (Game1.currentLocation?.NameOrUniqueName == target.NameOrUniqueName)
            return $"Foraging in {name}: {run.Waiting} to go";
        return run.ToLook ? $"Foraging  ·  on to {name}, to see what's there" : $"Foraging  ·  on to {name}, {run.Waiting} there";
    }
}
