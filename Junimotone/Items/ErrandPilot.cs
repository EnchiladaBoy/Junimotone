using System;
using System.Collections.Generic;
using System.Linq;
using Junimotone.Core;
using Junimotone.Menu;
using Junimotone.Farming;
using Junimotone.Fishing;
using Junimotone.Foraging;
using Junimotone.Homing;
using Junimotone.Mining;
using Junimotone.Quests;
using Junimotone.Walking;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Tools;

namespace Junimotone.Items;

/// <summary>
/// Goes and gets a thing picked on the Items list: from one source to the next until there's enough of it,
/// and then to whoever it's for, where it stops. Handing it over is left to the player.
/// <para>
/// Like everything else here that acts for the player, it only presses buttons. The walking is
/// <see cref="WalkPilot"/>'s; a chest is opened with the action button and clicked in; a mushroom, a ripe
/// crop or a machine gets the action button, wheat the scythe. Nothing is bought without asking first.
/// </para>
/// </summary>
internal sealed partial class ErrandPilot
{
    /*********
    ** Tuning
    *********/
    /// <summary>How long to keep trying to turn the toolbar back at the end, if the game won't have it yet (ticks).</summary>
    private const int RestoreWait = 180;

    /// <summary>How much of a tick goes to reading what a place looks like (milliseconds).</summary>
    private const double ReadingBudget = 4;

    /// <summary>After the player touches the movement keys, leave everything to them for this long (ticks).</summary>
    private const int YieldTicks = 60;

    /// <summary>How long a chest, or a shop, may take to open after the action button (ticks): the lid, and in co-op the lock.</summary>
    private const int OpenWait = 240;

    /// <summary>An open chest or shop is looked at for this long before anything is clicked in it (ticks).</summary>
    private const int LookTicks = 12;

    /// <summary>With this many still to take one at a time, it clicks every tick and not every other.</summary>
    private const int ManyClicks = 40;

    /// <summary>How long after acting on a thing to wait for it to be gone (ticks).</summary>
    private const int ActWait = 100;

    /// <summary>How long what falls off a tree or a stalk gets to land and be drawn in, before it's walked to (ticks).</summary>
    private const int DropWait = 70;

    /// <summary>How long what fell close by gets to come to the farmer by itself (ticks).</summary>
    private const int DrawnIn = 240;

    /// <summary>How many times fallen things are walked to before the rest is left.</summary>
    private const int DropWalks = 5;

    /// <summary>How long one of the game's message boxes stays up before it's clicked away (ticks).</summary>
    private const int MessageWait = 90;

    /// <summary>How often the same thing is tried before it's left.</summary>
    private const int Tries = 3;

    private enum Phase
    {
        /// <summary>Deciding where to go next.</summary>
        Choose,

        /// <summary>On the way: the walk has the farmer.</summary>
        Walk,

        /// <summary>There: about to press, cut or open.</summary>
        Act,

        /// <summary>Pressed, and waiting for what comes of it.</summary>
        Wait,

        /// <summary>Picking up what fell.</summary>
        Drops,

        /// <summary>At a shop's counter.</summary>
        Counter,

        /// <summary>At the water.</summary>
        Fish,

        /// <summary>In the mines, or on the way in or out.</summary>
        Mine,

        /// <summary>Everything's been got: taking it to who it's for.</summary>
        Give,
    }

    /// <summary>How an errand ended.</summary>
    public enum ErrandEnd
    {
        None,

        /// <summary>There's enough, and it's where it should be.</summary>
        Done,

        /// <summary>There's enough, but whoever it's for couldn't be got to.</summary>
        NotDelivered,

        /// <summary>There's nowhere else to get more.</summary>
        Short,

        /// <summary>More of it is in a chest or a shop, and there's no leave to take it from there (only on a round of quests).</summary>
        NeedsLeave,

        /// <summary>The player stopped it.</summary>
        ByPlayer,

        /// <summary>Something else did.</summary>
        Interrupted,
    }

    /// <summary>What happened, for testing.</summary>
    public sealed class Tally
    {
        /// <summary>Every source used, in order: its kind, its place, and how many came of it.</summary>
        public readonly List<string> Used = new();
        public string Asked = "", Ended = "";
        public ErrandEnd How;
        public int Got, Spent, Walks, Clicks;

        /// <summary>The longest that any one tick of it took, but for the first.</summary>
        public double SlowestMs;
    }

    private sealed class Run
    {
        public bool Active;
        public readonly PilotInput Input = new();
        public Want Want = null!;

        /// <summary>The one source the player picked, or null for whichever is best.</summary>
        public string? Only;

        public Phase Phase;
        public int Since;
        public Finder? Finder;
        public Source? Source;
        public Pickup? Pickup;
        public int PickupTile;

        /// <summary>How many to take from this source.</summary>
        public int Take;

        /// <summary>Sources that came to nothing, and single things that couldn't be got.</summary>
        public readonly HashSet<string> Failed = new();
        public readonly HashSet<(string Place, Point Tile)> FailedTiles = new();

        /// <summary>On a round of quests (<see cref="Quests.QuestPilot"/>): what the player has said yes to. That asks, and says how it went; this errand does neither.</summary>
        public Permit? Permit;

        /// <summary>What the player said yes to buying: how many at which counter, and for how much each.</summary>
        public readonly Dictionary<string, (int Count, int Price)> Approved = new();

        /// <summary>The last reason something couldn't be got, for the closing message.</summary>
        public string Why = "";

        /// <summary>How many were still missing at the start, and when this source was begun.</summary>
        public int MissingAtStart, MissingBefore;

        /// <summary>The chest or shop has been opened, and when to click next.</summary>
        public bool Opened;
        public int NextClick, Misses, Attempts, DropsWalked;

        /// <summary>The walk has the farmer; what for, if not for the next source.</summary>
        public bool Walking, ToDrops, Giving;

        /// <summary>What fell and is being walked to, and whether to beside it, because it's where nobody can stand.</summary>
        public Point Drop;
        public bool DropBeside;

        /// <summary>The fishing is over and the line isn't in yet.</summary>
        public bool LineOut;

        /// <summary>At a counter: since when, and whether the shop has said something instead of opening.</summary>
        public int CounterSince;
        public bool Told;

        /// <summary>In the mines: how far along, and whether the errand took the farmer in there.</summary>
        public Dig Dig;
        public bool WentDown;

        /// <summary>The rod is out; why there's no point in going on with it, if there isn't; and whether the game put something on screen meanwhile.</summary>
        public bool Casting, Interrupted;
        public string NoBite = "";
        public int BiteChecked;

        /// <summary>Beside the person, and still turning the toolbar to what they're to have.</summary>
        public bool Holding;

        /// <summary>The question about buying is up, and what was answered.</summary>
        public bool Asking;
        public string? Answer;
        public List<SourceStop>? Plan;
        public List<Source>? Planned;

        public int YieldUntil, Health, MessageSince, HandBefore, RowsTurned, RestoreUntil;

        /// <summary>What places look like, as far as they've been read; and whether it's still looking where to get it.</summary>
        public Dictionary<string, GroundScanner> Grounds = new();
        public bool Looking;

        /// <summary>This tick the game has made a floor of the mines, which takes it a while: no fault of the errand's.</summary>
        public bool GameWorked;
        public bool KeepHand;
        public Tally Tally = new();
    }

    private readonly IMonitor monitor;
    private readonly Func<ModConfig> getConfig;
    private readonly PerScreen<Run> runs = new(() => new Run());
    private bool loggedError;

    public ErrandPilot(Func<ModConfig> getConfig, IMonitor monitor)
    {
        this.getConfig = getConfig;
        this.monitor = monitor;
        Instance = this;
    }

    /// <summary>Set by test tools to hear what the pilot decides, one line each. Unset in normal play.</summary>
    internal static Action<string>? Log { get; set; }

    public static ErrandPilot? Instance { get; private set; }

    /// <summary>Whether an errand is on, on this screen.</summary>
    public static bool ActiveHere => Instance is not null && Instance.runs.Value.Active;

    /// <summary>What has happened on this screen's errand (the last one, if none is on).</summary>
    public Tally Report => runs.Value.Tally;

    /*********
    ** Starting and stopping
    *********/
    /// <summary>
    /// Set off to get a thing. Asks first if that means buying. Returns false, with a message on screen, if
    /// it can't be done.
    /// </summary>
    /// <param name="only">The key of the one source to use, or null for the best there is.</param>
    public bool Start(Want want, string? only = null)
    {
        Run run = runs.Value;
        if (!Context.IsWorldReady || Game1.currentLocation is null)
            return false;
        QuestPilot.Instance?.Stop(quiet: true);
        if (run.Active || run.Asking)
            Finish(run, "", ErrandEnd.ByPlayer, quiet: true);
        if (HomePilot.GoingHere)
            return Refuse("You're on the way home");
        ForagePilot.Instance?.Stop(quiet: true);
        if (FarmPilot.ActiveHere)
            return Refuse("Stop the farm chores first");
        if (MinePilot.ActiveHere)
            return Refuse("Stop the mine descent first");
        if (Game1.eventUp || Game1.isFestival())
            return Refuse("Not while something is going on");
        if (Game1.player.isRidingHorse())
            return Refuse("Get off your horse first");
        if (WalkPilot.ActiveHere)
            WalkPilot.Instance!.Stop(quiet: true);
        if (!PilotInput.Available || run.Input.SlotTaken)
            return Refuse("This version of the game doesn't let the mod walk for you");

        Farmer player = Game1.player;
        run.Tally = new Tally();
        run.Want = want;
        run.Only = only;
        run.Permit = null;
        run.Approved.Clear();
        run.Grounds = new Dictionary<string, GroundScanner>();
        int missing = want.Missing(player);
        if (missing == 0)
        {
            if (want.To == HandOver.Nobody)
                return Refuse($"You already have {Amount(want.Need, want)}");
            SetOff(run, player, Phase.Give);
            return true;
        }

        run.Finder = new Finder(player, pool: run.Grounds);
        List<Source> sources = run.Finder.For(want, settle: true);
        if (only is not null)
            sources.RemoveAll(source => source.Key != only);
        List<SourceStop> plan = SourcePlan.Plan(missing, sources.Select(source => source.Offer).ToList(), player.Money);
        if (plan.Count == 0)
            return Refuse(NothingFor(want, sources, player));
        run.Plan = plan;
        run.Planned = sources;
        if (plan.Exists(stop => sources[stop.Index].Kind == SourceKind.Shop))
            Ask(run, want, plan, sources, missing);
        else
            SetOff(run, player, Phase.Choose);
        return true;
    }

    /// <summary>
    /// Set off for one thing of a round of quests: get it, and take it to who it's for. It asks nothing (what it may take and
    /// buy is in the permit) and says nothing on screen; <see cref="Report"/> has what came of it.
    /// </summary>
    public bool StartFor(Want want, Permit permit, string? only = null, Dictionary<string, GroundScanner>? grounds = null)
    {
        Run run = runs.Value;
        if (run.Active || run.Asking || !Context.IsWorldReady || Game1.currentLocation is null || WalkPilot.ActiveHere || MinePilot.ActiveHere
            || Game1.player.isRidingHorse() || !PilotInput.Available || run.Input.SlotTaken)
            return false;
        run.Tally = new Tally();
        run.Want = want;
        run.Only = only;
        run.Permit = permit;
        run.Approved.Clear();
        run.Grounds = grounds ?? new Dictionary<string, GroundScanner>();
        foreach (KeyValuePair<string, (int, int)> buy in permit.Shops)
            run.Approved[buy.Key] = buy.Value;
        run.Finder = null;
        SetOff(run, Game1.player, want.Missing(Game1.player) == 0 ? Phase.Give : Phase.Choose);
        return true;
    }

    /// <summary>Why nothing can be done about it now.</summary>
    internal static string NothingFor(Want want, List<Source> sources, Farmer player)
    {
        foreach (Source source in sources)
        {
            if (source.Problem == Finder.TooDear)
                return $"{want.Title} costs {Money(source.Price)} at {source.Counter!.Name}, and you don't have that";
        }
        if (sources.Count > 0 && sources[0].Problem.Length > 0)
            return $"{want.Title} can't be had right now: {sources[0].Label}: {sources[0].Problem}";
        string hint = Hints.For(want);
        return $"There's no {want.Title} to be had right now{(hint.Length > 0 ? $". {hint}" : "")}";
    }

    /// <summary>Nothing is bought without a yes: what, how many, where, and for how much in all.</summary>
    private void Ask(Run run, Want want, List<SourceStop> plan, List<Source> sources, int missing)
    {
        var buys = plan.Where(stop => sources[stop.Index].Kind == SourceKind.Shop).ToList();
        int free = plan.Where(stop => sources[stop.Index].Kind != SourceKind.Shop).Sum(stop => stop.Count);
        long total = buys.Sum(stop => (long)stop.Count * sources[stop.Index].Price);
        string where = string.Join(" and ", buys.Select(stop => buys.Count > 1 ? $"{stop.Count} at {sources[stop.Index].Counter!.Name}" : $"at {sources[stop.Index].Counter!.Name}"));
        int count = buys.Sum(stop => stop.Count);
        string text = $"Buy {Amount(count, want)} {where} for {Money(total)}?";
        // (Say so when it's fewer than are needed: the money, or the shop, runs out.)
        int covered = SourcePlan.Covered(plan);
        if (covered < missing)
            text += $" ({Amount(missing, want)} needed)";
        run.Asking = true;
        run.Answer = null;
        run.Since = Game1.ticks;
        run.Tally.Asked = text;
        Log?.Invoke($"asks: {text}");
        Response[] answers =
        {
            new Response("Buy", "Buy").SetHotKey(Keys.Y),
            new Response("No", free > 0 ? $"Don't buy, just get the other {free}" : "Don't buy").SetHotKey(Keys.Escape),
        };
        Game1.currentLocation.createQuestionDialogue(text, answers, (_, answer) => run.Answer = answer);
    }

    private void HearAnswer(Run run)
    {
        if (run.Answer is null && (Game1.activeClickableMenu is DialogueBox || Game1.dialogueUp || Game1.ticks - run.Since < 5))
            return;
        // (The box closes a moment after it's answered.)
        if (run.Answer is not null && Game1.activeClickableMenu is DialogueBox)
            return;
        run.Asking = false;
        List<SourceStop> plan = run.Plan!;
        List<Source> sources = run.Planned!;
        Log?.Invoke($"answer: {run.Answer ?? "none"}");
        if (run.Answer is null || !Context.IsWorldReady || Game1.activeClickableMenu is not null)
        {
            run.Tally.Ended = "Not answered";
            run.Tally.How = ErrandEnd.ByPlayer;
            return;
        }
        if (run.Answer == "Buy")
        {
            foreach (SourceStop stop in plan)
            {
                if (sources[stop.Index].Kind == SourceKind.Shop)
                    run.Approved[sources[stop.Index].Key] = (stop.Count, sources[stop.Index].Price);
            }
        }
        else if (plan.TrueForAll(stop => sources[stop.Index].Kind == SourceKind.Shop))
        {
            run.Tally.Ended = "Not bought";
            run.Tally.How = ErrandEnd.ByPlayer;
            return;
        }
        SetOff(run, Game1.player, Phase.Choose);
    }

    private void SetOff(Run run, Farmer player, Phase phase)
    {
        Want want = run.Want;
        run.Active = true;
        run.Phase = phase;
        run.Source = null;
        run.Pickup = null;
        run.Failed.Clear();
        run.FailedTiles.Clear();
        run.Why = "";
        run.MissingAtStart = run.MissingBefore = want.Missing(player);
        run.Walking = false;
        run.ToDrops = false;
        run.Giving = false;
        run.Holding = false;
        run.Opened = false;
        run.Looking = false;
        run.YieldUntil = 0;
        run.Health = player.health;
        run.MessageSince = 0;
        run.HandBefore = player.CurrentToolIndex;
        if (run.RestoreUntil == 0)
            run.RowsTurned = 0;
        run.RestoreUntil = 0;
        run.KeepHand = false;
        run.Input.PlayerSteering = false;
        run.Input.Install();
        ResetFishing(run);
        ResetMine(run);
        monitor.Log($"Errand: getting {Amount(Math.Max(1, run.MissingAtStart), want)}{(want.For.Length > 0 ? $" for {want.For}" : "")}.", LogLevel.Info);
        Log?.Invoke($"begin {want.Key}: {run.MissingAtStart} missing");
    }

    /// <summary>Stop this screen's errand, if one is on.</summary>
    public void Stop(string message = "Errand stopped", bool quiet = false)
    {
        Run run = runs.Value;
        if (run.Active || run.Asking)
            Finish(run, message, ErrandEnd.ByPlayer, quiet);
    }

    /// <summary>Stop every screen's errand without a word (back at the title screen, or the day is over).</summary>
    public void Reset()
    {
        foreach (var pair in runs.GetActiveValues())
        {
            Run run = pair.Value;
            run.Active = false;
            run.Asking = false;
            run.Finder = null;
            run.Input.Remove();
            StopFishing(run);
            run.LineOut = false;
        }
    }

    /// <summary>For whoever sent it: the rows of the toolbar it has turned and not turned back are theirs to put right.</summary>
    internal int LeaveRows()
    {
        Run run = runs.Value;
        int rows = run.RowsTurned;
        run.RowsTurned = run.RestoreUntil = 0;
        return rows;
    }

    private static bool Refuse(string message)
    {
        Game1.addHUDMessage(new HUDMessage(message) { noIcon = true });
        Log?.Invoke($"refused: {message}");
        if (Instance is not null)
            Instance.runs.Value.Tally.Ended = message;
        return false;
    }

    private void Finish(Run run, string message, ErrandEnd how, bool quiet = false)
    {
        bool was = run.Active;
        run.Active = false;
        run.Asking = false;
        if (WalkPilot.ErrandHere)
            WalkPilot.Instance!.Stop(quiet: true);
        run.Input.Remove();
        StopFishing(run);
        StopMine(run);
        run.Finder = null;
        run.Plan = null;
        run.Planned = null;
        if (was && Context.IsWorldReady)
        {
            Farmer player = Game1.player;
            run.Tally.Got = Math.Max(0, run.MissingAtStart - run.Want.Missing(player));
            if (!run.KeepHand)
                run.RestoreUntil = MineActions.RestoreRows(player, ref run.RowsTurned) ? 0 : Game1.ticks + RestoreWait;
            if (!run.KeepHand && !player.UsingTool)
            {
                if (run.HandBefore >= 0 && run.HandBefore < Math.Min(12, player.Items.Count))
                    player.CurrentToolIndex = run.HandBefore;
            }
        }
        run.Tally.How = how;
        run.Tally.Ended = message;
        Log?.Invoke($"end: {how}, {message}");
        if (run.Permit is Permit permit)
        {
            // (What's been bought isn't to be bought a second time.)
            foreach (KeyValuePair<string, (int, int)> buy in run.Approved)
                permit.Shops[buy.Key] = buy.Value;
            run.Permit = null;
            monitor.Log(message);
            return;
        }
        if (quiet || message.Length == 0)
            return;
        Game1.addHUDMessage(new HUDMessage(message) { noIcon = true });
        monitor.Log(message, LogLevel.Info);
    }

    /*********
    ** Each tick
    *********/
    /// <summary>Once a tick, before the game reads its input.</summary>
    public void Update()
    {
        Run run = runs.Value;
        if (run.LineOut)
            run.LineOut = !run.Casting && Context.IsWorldReady && FishingLoop.WindUp();
        if (!run.Active && !run.Asking)
        {
            if (run.RestoreUntil != 0 && (!Context.IsWorldReady || Game1.ticks > run.RestoreUntil || MineActions.RestoreRows(Game1.player, ref run.RowsTurned)))
                run.RestoreUntil = 0;
            return;
        }
        try
        {
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            Phase doing = run.Phase;
            if (run.Asking)
                HearAnswer(run);
            else
                Step(run);
            double took = (System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            if (run.GameWorked)
                run.GameWorked = false;
            else if (took > run.Tally.SlowestMs)
            {
                run.Tally.SlowestMs = took;
                Log?.Invoke($"the longest tick so far: {took:0.0} ms, {doing} (then {run.Phase})");
            }
        }
        catch (Exception ex)
        {
            Finish(run, "Errand stopped: something went wrong", ErrandEnd.Interrupted);
            if (!loggedError)
            {
                loggedError = true;
                monitor.Log($"Getting an item hit an error and stopped. Please report this.\n{ex}", LogLevel.Error);
            }
        }
    }

    private void Step(Run run)
    {
        Farmer player = Game1.player;
        int tick = Game1.ticks;

        // On the way: the walk watches for everything there is to watch for.
        if (run.Walking)
        {
            if (WalkPilot.ActiveHere)
                return;
            run.Walking = false;
            Arrived(run, player);
            return;
        }
        if (!Context.IsWorldReady || Game1.currentLocation is not { } place)
            return;
        // Down in the mines, or on the way in or out: the descent has the farmer.
        if (run.Phase == Phase.Mine && StepMine(run, player, Game1.activeClickableMenu, tick))
            return;
        if (Game1.eventUp)
        {
            Finish(run, "Errand stopped: something is happening here", ErrandEnd.Interrupted);
            return;
        }

        // A chest or a shop it has opened.
        IClickableMenu? menu = Game1.activeClickableMenu;
        if (IsOurChest(run, menu))
        {
            TakeOut(run, (ItemGrabMenu)menu!, player, tick);
            return;
        }
        if (run.Phase == Phase.Counter && menu is ShopMenu shop)
        {
            Buy(run, shop, player, tick);
            return;
        }
        if (run.Opened && menu is null)
        {
            // It was open and now it isn't, and it wasn't shut from here: the player did that.
            Finish(run, "Errand stopped", ErrandEnd.ByPlayer);
            return;
        }
        if (run.Phase == Phase.Fish && StepFishing(run, player, menu, tick))
            return;

        // The game's own boxes. A message is clicked away after a moment; a question is the player's, but for the ones a shop asks at the counter.
        if (menu is DialogueBox box)
        {
            if (box.isQuestion)
            {
                if (WalkPilot.RidingHere)
                    return;
                if (run.Phase == Phase.Counter && AnswerShop(run, box))
                    return;
                Finish(run, "Errand stopped: the game is asking you something", ErrandEnd.Interrupted);
                return;
            }
            if (run.MessageSince == 0)
            {
                run.MessageSince = tick;
                Log?.Invoke($"the game says: {box.getCurrentString()}");
                if (run.Phase == Phase.Counter)
                {
                    run.Why = Tidy(box.getCurrentString());
                    run.Told = true;
                }
            }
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
            Finish(run, "Errand stopped: a menu opened", ErrandEnd.Interrupted);
            return;
        }
        if (Game1.fadeToBlack || Game1.globalFade || Game1.locationRequest is not null || Game1.dialogueUp || Game1.IsChatting)
            return;

        // While Esc is down the game drops whatever is holding keys for the player. Take that as "stop".
        if (!run.Input.Installed)
        {
            Finish(run, "Errand stopped", ErrandEnd.ByPlayer);
            return;
        }
        if (player.health < run.Health)
        {
            Finish(run, "Errand stopped: you were hurt", ErrandEnd.Interrupted);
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
            if (run.Phase is Phase.Act or Phase.Drops)
                run.Phase = Phase.Choose;
            return;
        }
        if (player.UsingTool || player.isEating || !player.CanMove || player.freezePause > 0)
            return;

        switch (run.Phase)
        {
            case Phase.Choose:
                Choose(run, player);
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

            case Phase.Counter:
                AtCounter(run, place, player, tick);
                break;

            case Phase.Fish:
                AtTheWater(run, place, player, tick);
                break;

            case Phase.Mine:
                AtTheMine(run, place, player, tick);
                break;

            case Phase.Give:
                Give(run, player);
                break;
        }
    }

    /*********
    ** Deciding
    *********/
    /// <summary>What next: more from the same place, another source, or, with nothing missing, to whoever it's for.</summary>
    private void Choose(Run run, Farmer player)
    {
        Want want = run.Want;
        if (!want.Stands())
        {
            Finish(run, $"{want.Title} isn't needed any more", ErrandEnd.Done);
            return;
        }
        int missing = want.Missing(player);
        if (missing == 0)
        {
            Tick(run, player);
            run.Phase = Phase.Give;
            return;
        }

        // More of what's being picked here.
        if (run.Source is { Pickups.Count: > 0 } picking && ReferenceEquals(picking.Place, Game1.currentLocation) && NextPickup(run, picking, player) is Pickup next)
        {
            GoTo(run, picking, next);
            return;
        }

        Tick(run, player);
        run.Source = null;
        run.Pickup = null;
        // (Read afresh: things have been taken, and time has passed. What the places look like is read over as many ticks as it takes.)
        if (!run.Looking)
        {
            run.Finder = new Finder(player, pool: run.Grounds) { Patient = true };
            run.Looking = true;
        }
        if (!run.Finder!.ReadOn(GroundScanner.After(ReadingBudget)))
            return;
        List<Source> sources = run.Finder.For(want, settle: true);
        if (run.Finder.Waiting)
            return;
        run.Looking = false;
        var usable = sources.Where(source => (run.Only is null || SameSource(run, source)) && !run.Failed.Contains(source.Key)
            && MayUse(run, source)
            && (source.Pickups.Count == 0 || source.Pickups.Exists(pickup => !run.FailedTiles.Contains((source.Place.NameOrUniqueName, pickup.Tile))))).ToList();
        List<SourceStop> plan = SourcePlan.Plan(missing, usable.Select(source => source.Offer).ToList(), player.Money);
        if (plan.Count == 0)
        {
            if (run.Permit is not null && sources.Exists(source => source.Problem.Length == 0 && !run.Failed.Contains(source.Key) && !MayUse(run, source)))
            {
                Finish(run, $"{want.Title}: that takes leave to use a chest or a shop", ErrandEnd.NeedsLeave);
                return;
            }
            // (The shop that was meant to have it has shut meanwhile, or wants more for it now.)
            if (run.Why.Length == 0 && sources.Find(source => source.Kind == SourceKind.Shop && run.Approved.TryGetValue(source.Key, out var bought) && bought.Count > 0) is Source shut)
                run.Why = shut.Problem.Length > 0 && shut.Problem != Finder.TooDear ? $"{shut.Counter!.Name}: {shut.Problem}" : $"it costs {Money(shut.Price)} at {shut.Counter!.Name}{(player.Money < shut.Price ? ", and you don't have that" : " now")}";
            RunShort(run, player, missing);
            return;
        }
        Source source = usable[plan[0].Index];
        if (want.Icon is Item one && !player.HasRoomFor(Example(want, source) ?? one))
        {
            Finish(run, $"Errand stopped: there's no room in the backpack for {want.Title}{SoFar(run, player)}", ErrandEnd.Short);
            return;
        }
        run.Source = source;
        run.Take = plan[0].Count;
        if (source.Kind == SourceKind.Shop)
            run.Take = Math.Min(run.Take, run.Approved[source.Key].Count);
        run.MissingBefore = missing;
        run.Misses = 0;
        Log?.Invoke($"next: {source.Label} (take {run.Take} of {missing} missing)");
        if (LeaveMineFirst(run, source))
            return;
        switch (source.Kind)
        {
            case SourceKind.Fish:
                GoFishing(run, source, player);
                break;

            case SourceKind.Mine:
                GoMining(run, source, player);
                break;

            case SourceKind.Shop:
                GoShopping(run, source);
                break;

            case SourceKind.Chest:
                run.Attempts = 0;
                WalkTo(run, source.Place, source.Tile, onTile: false, straight: false);
                break;

            default:
                if (NextPickup(run, source, player) is Pickup first)
                    GoTo(run, source, first);
                else
                    Fail(run, "");
                break;
        }
    }

    /// <summary>Whether there's leave to take from a source: nothing is bought without a yes, and on a round of quests nothing is taken out of a chest without one either.</summary>
    private static bool MayUse(Run run, Source source) => source.Kind switch
    {
        SourceKind.Shop => run.Approved.TryGetValue(source.Key, out var leave) && leave.Count > 0 && leave.Price == source.Price,
        SourceKind.Chest => run.Permit is not Permit permit || source.Chest!.GetItemsForPlayer().Any(item => item is not null && run.Want.Counts(item) && permit.Of(item) > 0),
        _ => true,
    };

    /// <summary>Whether a source is the one the player picked. (Things lying about are picked by the place: the nearest one changes as they're picked up.)</summary>
    private static bool SameSource(Run run, Source source) =>
        source.Key == run.Only || (source.Pickups.Count > 0 && run.Only!.StartsWith($"{source.Kind} {source.Place.NameOrUniqueName} ", StringComparison.Ordinal));

    /// <summary>What's being fetched from a source, as it would go into the backpack.</summary>
    private static Item? Example(Want want, Source source) =>
        source.Pickups.Count > 0 ? source.Pickups[0].Gives
        : source.Chest?.GetItemsForPlayer().FirstOrDefault(item => item is not null && want.Counts(item));

    /// <summary>Note what the source just left came to.</summary>
    private static void Tick(Run run, Farmer player)
    {
        if (run.Source is not Source source)
            return;
        int got = run.MissingBefore - run.Want.Missing(player);
        if (got > 0)
            run.Tally.Used.Add($"{source.Kind} {source.Place.NameOrUniqueName} {got}");
        Log?.Invoke($"{got} from {source.Label}");
        run.Source = null;
    }

    /// <summary>The nearest thing of a source that hasn't been tried in vain.</summary>
    private static Pickup? NextPickup(Run run, Source source, Farmer player)
    {
        bool here = ReferenceEquals(source.Place, Game1.currentLocation);
        Point at = here ? player.TilePoint : source.Tile;
        Pickup? best = null;
        int nearest = int.MaxValue;
        foreach (Pickup pickup in source.Pickups)
        {
            if (run.FailedTiles.Contains((source.Place.NameOrUniqueName, pickup.Tile)) || (here && !StillThere(pickup, source.Place)))
                continue;
            int steps = FieldPlan.Steps(at.X, at.Y, pickup.Tile.X, pickup.Tile.Y);
            if (steps < nearest)
            {
                nearest = steps;
                best = pickup;
            }
        }
        return best;
    }

    private void GoTo(Run run, Source source, Pickup pickup)
    {
        run.Source = source;
        if (!ReferenceEquals(run.Pickup, pickup))
        {
            run.Pickup = pickup;
            run.PickupTile = 0;
            run.Attempts = 0;
        }
        WalkTo(run, source.Place, new Point(pickup.Tile.X + run.PickupTile, pickup.Tile.Y), onTile: false, straight: pickup.ByScythe);
    }

    /// <summary>Send the farmer to a tile; <see cref="Arrived"/> has what came of it.</summary>
    private void WalkTo(Run run, GameLocation place, Point tile, bool onTile, bool straight)
    {
        run.Phase = Phase.Walk;
        run.Input.Remove();
        run.Tally.Walks++;
        run.Finder ??= new Finder(Game1.player);
        if (WalkPilot.Instance!.StartTo(place, tile, onTile, straight, run.Finder.Graph))
            run.Walking = true;
        else
            Finish(run, "Errand stopped: can't walk right now", ErrandEnd.Interrupted);
    }

    /// <summary>The walk is over: there, or not.</summary>
    private void Arrived(Run run, Farmer player)
    {
        WalkPilot.Tally walk = WalkPilot.Instance!.Report;
        run.Health = player.health;
        // (A farmhand's game makes most places afresh as the farmer walks in.)
        if (run.Source is Source source && Game1.currentLocation is { } here && source.Place.NameOrUniqueName == here.NameOrUniqueName)
            source.Place = here;
        switch (walk.How)
        {
            case WalkPilot.WalkEnd.Reached:
                if (!run.Input.Install())
                {
                    Finish(run, "Errand stopped", ErrandEnd.Interrupted);
                    return;
                }
                run.Since = run.CounterSince = Game1.ticks;
                run.NextClick = 0;
                run.Told = false;
                run.Input.PlayerSteering = false;
                if (run.ToDrops)
                {
                    run.ToDrops = false;
                    run.Phase = Phase.Drops;
                }
                else if (run.Giving)
                    HandedTo(run, player);
                else
                {
                    run.Phase = run.Source?.Kind switch
                    {
                        SourceKind.Shop => Phase.Counter,
                        SourceKind.Fish => Phase.Fish,
                        SourceKind.Mine => Phase.Mine,
                        _ => Phase.Act,
                    };
                }
                break;

            case WalkPilot.WalkEnd.NoWay:
                if (!run.Input.Install())
                {
                    Finish(run, "Errand stopped", ErrandEnd.Interrupted);
                    return;
                }
                string why = walk.Why.Length > 0 ? walk.Why : walk.Shut;
                Log?.Invoke($"couldn't get there: {why}");
                if (run.ToDrops && !run.DropBeside && Game1.currentLocation is { } on)
                {
                    // (It fell where nobody can stand, like on the bush itself: from beside it, then.)
                    run.DropBeside = true;
                    WalkTo(run, on, run.Drop, onTile: false, straight: false);
                }
                else if (run.ToDrops)
                {
                    run.ToDrops = false;
                    run.Phase = Phase.Choose;
                }
                else if (run.Giving)
                    NotHanded(run, why);
                else if (run.Pickup is Pickup wide && ++run.PickupTile < wide.Width)
                    GoTo(run, run.Source!, wide);   // (a bush three tiles wide: another end of it)
                else
                    Fail(run, why);
                break;

            case WalkPilot.WalkEnd.ByPlayer:
                Finish(run, "Errand stopped", ErrandEnd.ByPlayer);
                break;

            default:
                Finish(run, walk.Ended.Replace("Walking stopped", "Errand stopped"), ErrandEnd.Interrupted);
                break;
        }
    }

    /// <summary>This one came to nothing: don't try it again, and look for another.</summary>
    private void Fail(Run run, string why)
    {
        if (why.Length > 0)
            run.Why = why;
        if (run.Source is Source source)
        {
            if (run.Pickup is Pickup pickup)
                run.FailedTiles.Add((source.Place.NameOrUniqueName, pickup.Tile));
            else
                run.Failed.Add(source.Key);
            Log?.Invoke($"giving up on {source.Label}{(run.Pickup is Pickup one ? $" at {one.Tile}" : "")}: {why}");
        }
        run.Pickup = null;
        run.Opened = false;
        run.Phase = Phase.Choose;
    }

    /// <summary>Nowhere left to go, and not enough yet.</summary>
    private void RunShort(Run run, Farmer player, int missing)
    {
        int got = run.MissingAtStart - missing;
        string why = run.Why.Length > 0 ? $": {run.Why}" : "";
        Finish(run, got > 0 ? $"Got {got} of {Amount(run.MissingAtStart, run.Want)}. There's nowhere to get more right now{why}"
            : $"Couldn't get {run.Want.Title}{why}", ErrandEnd.Short);
    }

    private static string SoFar(Run run, Farmer player) =>
        run.MissingAtStart - run.Want.Missing(player) is int got and > 0 ? $" (got {got} of {run.MissingAtStart})" : "";

    /*********
    ** Handing over
    *********/
    /// <summary>It's all there. Take it to who it's for; the player does the rest.</summary>
    private void Give(Run run, Farmer player)
    {
        Want want = run.Want;
        if (run.Holding)
        {
            HandedTo(run, player);
            return;
        }
        if (want.To == HandOver.Nobody)
        {
            // (No place to be left standing, with what lives there.)
            if (run.WentDown && LeaveMineFirst(run, null))
                return;
            int got = run.MissingAtStart;
            Finish(run, got > 0 ? $"Got {Amount(got, want)}" : $"You have {want.Title}", ErrandEnd.Done);
            return;
        }
        if (LeaveMineFirst(run, null))
            return;
        run.Finder ??= new Finder(player);
        run.Giving = true;
        run.Phase = Phase.Walk;
        run.Input.Remove();
        run.Tally.Walks++;
        if (want.To == HandOver.Person)
        {
            if (WalkPilot.Instance!.StartToVillager(want.Person!, PersonName(want), run.Finder.Graph, out string problem))
                run.Walking = true;
            else
                NotHanded(run, problem);
            return;
        }
        if (Game1.getLocationFromName(want.Place) is not { } place || !WalkPilot.Instance!.StartTo(place, want.Tile, onTile: false, straight: true, run.Finder.Graph))
            NotHanded(run, "");
        else
            run.Walking = true;
    }

    /// <summary>Beside whoever it's for. For someone who's given it from the hand, it's put there.</summary>
    private void HandedTo(Run run, Farmer player)
    {
        Want want = run.Want;
        string who = want.To == HandOver.Person ? PersonName(want) : want.Box;
        if (want is { To: HandOver.Person, OneStack: true })
        {
            Item? biggest = ToHand(want, player);
            // (Another row of the backpack: a turn a tick, until it's in front.)
            if (biggest is not null && !MineActions.Hold(player, biggest, ref run.RowsTurned) && Game1.ticks - run.Since < 60)
            {
                run.Phase = Phase.Give;
                run.Holding = true;
                return;
            }
            run.KeepHand = true;
            Finish(run, $"{want.Title} is in your hand: press the action button on {who} to hand it over", ErrandEnd.Done);
            return;
        }
        // Talking to them is all it takes: with something in hand it would be a present.
        MineActions.FreeHand(player, ref run.RowsTurned);
        run.KeepHand = want.To == HandOver.Person;
        Finish(run, want.To == HandOver.Person ? $"You've reached {who}: talk to them about {want.For}" : $"You have {Amount(Math.Max(1, want.Need), want)}, and this is {who}", ErrandEnd.Done);
    }

    /// <summary>The stack to hold out: the least valuable one there's enough of, or else the biggest.</summary>
    internal static Item? ToHand(Want want, Farmer player)
    {
        Item? best = null;
        foreach (Item? item in player.Items)
        {
            if (item is null || !want.Counts(item))
                continue;
            bool enough = item.Stack >= want.Need, had = best is not null && best.Stack >= want.Need;
            if (best is null || (enough ? !had || Worth(item) < Worth(best) : !had && item.Stack > best.Stack))
                best = item;
        }
        return best;

        static int Worth(Item item) => item.sellToStorePrice();
    }

    private void NotHanded(Run run, string why) =>
        Finish(run, $"You have {run.Want.Title}, but couldn't get to {(run.Want.To == HandOver.Person ? PersonName(run.Want) : run.Want.Box)}{(why.Length > 0 ? $": {why}" : "")}", ErrandEnd.NotDelivered);

    private static string PersonName(Want want) => Game1.getCharacterFromName(want.Person)?.displayName ?? want.Person ?? "";

    /*********
    ** Words
    *********/
    internal static string Amount(int count, Want want) => count <= 1 ? want.Title : $"{count} x {want.Title}";

    internal static string Money(long gold) => $"{gold:N0}g";

    /// <summary>One line of the game's text: no line breaks, no runs of spaces.</summary>
    private static string Tidy(string? text) => string.Join(' ', (text ?? "").Split(new[] { ' ', '\n', '\r', '^', '\t' }, StringSplitOptions.RemoveEmptyEntries));

    /*********
    ** Drawing
    *********/
    /// <summary>While an errand is on: a line at the top of the screen saying what for, where to, and how to stop.</summary>
    public void DrawHud(SpriteBatch batch)
    {
        Run run = runs.Value;
        if (!run.Active || run.Permit is not null || !Context.IsWorldReady || Game1.activeClickableMenu is not null || Game1.eventUp)
            return;
        TopBar.Draw(batch, $"{Doing}  ·  Esc stops");
    }

    /// <summary>What this screen's errand is at, in a few words.</summary>
    public string Doing
    {
        get
        {
            Run run = runs.Value;
            if (!run.Active)
                return "";
            Want want = run.Want;
            if (run.Dig == Dig.Out)
                return "Coming out of the mines";
            if (run.Giving || run.Phase == Phase.Give)
                return want.NoItem || want.StillToCome is not null ? $"On the way to {(want.To == HandOver.Person ? PersonName(want) : want.Box)}" : $"Taking {want.Title} to {(want.To == HandOver.Person ? PersonName(want) : want.Box)}";
            int missing = Math.Max(1, want.Missing(Game1.player));
            string what = want.JustDown ? want.Title : want.Prey is not null ? $"{want.Title}: {missing} to go" : $"Getting {Amount(missing, want)}";
            return $"{what}{(run.Source is Source source ? $"  ·  {source.Label}" : "")}";
        }
    }
}
