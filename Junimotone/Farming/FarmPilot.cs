using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Junimotone.Combat;
using Junimotone.Core;
using Junimotone.Menu;
using Junimotone.Mining;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.GameData.Crops;
using StardewValley.Menus;
using StardewValley.TerrainFeatures;
using StardewValley.Tools;

namespace Junimotone.Farming;

/// <summary>
/// Does the farm's chores by itself: picks what's ripe, clears and hoes the fields the player has marked,
/// plants the seeds in the backpack, and waters. It makes one trip (<see cref="FieldPlan"/>): at each place
/// it stands it does everything due on the tiles in reach, then walks on.
/// <para>
/// It only presses buttons. Walking is the game's own held movement keys (<see cref="PilotInput"/>); a tool
/// is swung with <c>Farmer.BeginUsingTool</c>, a crop picked with the action button
/// (<c>Game1.tryToCheckAt</c>), and a seed or fertilizer put down with <c>Utility.tryToPlaceItem</c>, the
/// call a click with it in hand makes. It never sets a crop's state, the farmer's energy or an item count.
/// </para>
/// </summary>
internal sealed partial class FarmPilot
{
    /*********
    ** Tuning
    *********/
    /// <summary>After the player touches the movement keys, leave everything to them for this long (ticks).</summary>
    private const int YieldTicks = 60;

    /// <summary>How often the place is read again when nothing has been done (ticks).</summary>
    private const int ScanEvery = 30;

    /// <summary>Holding movement keys this long without moving means the way is blocked (ticks).</summary>
    private const int StuckTicks = 40;

    /// <summary>This many tries at one thing with nothing to show for it, and it's left.</summary>
    private const int Tries = 3;

    /// <summary>How long a tree that's coming down is waited for (ticks).</summary>
    private const int FallWait = 300;

    /// <summary>How many times the field is gone over again for what the last trip uncovered (a cleared tile to hoe, say).</summary>
    private const int MaxRounds = 6;

    /// <summary>
    /// What a job drops is fetched at the end if it's lying within this many tiles of where the job was done
    /// (a felled tree throws its wood out from four tiles to one side).
    /// </summary>
    private const int DropReach = 9;

    /// <summary>
    /// What's lying this close (in tiles of walking) is picked up before going on to the next spot, so the
    /// work's drops are gathered as it goes rather than all at the end.
    /// </summary>
    private const float PickUpOnTheWay = 4f;

    /// <summary>How long it stands on something lying on the ground before leaving it there (ticks).</summary>
    private const int DropWait = 90;

    /// <summary>How long it shuffles clear of a tile a trellis seed is going on before counting the try as failed (ticks).</summary>
    private const int ClearOfTile = 40;

    /// <summary>
    /// How long it steps toward the middle of a spot before working from it (ticks). A scythe's swing
    /// reaches further one way the further off the middle it starts, so it starts from the middle.
    /// </summary>
    private const int SettleTicks = 20;

    /// <summary>How long it takes over stepping out of a gate so that it can be shut (ticks).</summary>
    private const int GateWait = 120;

    /// <summary>How long one of the game's message boxes stays up before it's clicked away (ticks).</summary>
    private const int MessageWait = 90;

    /// <summary>After a descent-style stop, keep trying this long to turn the toolbar back (ticks).</summary>
    private const int RestoreWait = 180;

    private enum Job { None, Wait, Refill, Collect, Hay, Feed, Dig, Pick, Reap, ClearDead, Clear, Hoe, Place, Fertilize, Plant, Water }

    /// <summary>What was done, for the closing message and for testing.</summary>
    public sealed class Tally
    {
        public int Watered, Harvested, Planted, Fertilized, Tilled, Cleared, Refills, FoodEaten;
        public int Sprinklers, Scarecrows, Emptied, Gathered, Shaken, Dug, Fed, Petted, Milked;
        public int Fetched, Stuck, RowTurns, OutOfReach, GaveUp, Rounds, Stops, PlannedWalk, Gates;

        /// <summary>The places it worked in, in order.</summary>
        public readonly List<string> Places = new();

        /// <summary>Why it ended, and what it said on the way.</summary>
        public string Ended = "";
        public readonly List<string> Notes = new();
    }

    private sealed class Run
    {
        public bool Active;
        public readonly PilotInput Input = new();
        public readonly FarmScanner Scanner = new();
        public readonly MineRoute Route = new();
        public readonly List<(int X, int Y)> Path = new();
        public int PathIndex;
        public GameLocation? Place;
        public string PlaceName = "";

        /// <summary>Whether it goes round the whole farm, or only does the place it was started in.</summary>
        public bool Touring;

        /// <summary>The place it's walking to, while <see cref="Junimotone.Walking.WalkPilot"/> has the farmer.</summary>
        public GameLocation? GoingTo;
        public PlaceGraph? Ways;

        /// <summary>How often each place has been done (or looked into, and found to need nothing), and the ones that couldn't be got to.</summary>
        public readonly Dictionary<string, int> Visits = new();
        public readonly HashSet<string> Blocked = new();

        /// <summary>What each place leaves to be said at the end; <see cref="Booked"/> once this one's is written down.</summary>
        public readonly Dictionary<string, int> OutOfReach = new();
        public readonly Dictionary<string, Dictionary<string, int>> Kept = new();
        public readonly List<GameLocation> FieldPlaces = new();
        public bool Booked;

        /// <summary>Whether any place it goes to has a field marked; and whether seeds, or sprinklers and scarecrows, would have needed one.</summary>
        public bool AnyFields;
        public GameLocation? SeedsWantField;
        public string ThingsWantField = "";

        /// <summary>The can has been filled for a place that has no water.</summary>
        public bool ToppedUp;

        public readonly Junimotone.Walking.GateKeeper Gates = new();

        /// <summary>Since when it has been stepping out of a gate at the end, to shut it.</summary>
        public int GateSince;

        public FieldPlan? Plan;
        public int StationIndex;
        public int ActedThisRound;

        /// <summary>How many trips have been planned in this place.</summary>
        public int Round;

        /// <summary>
        /// The marked fields that are being cleared and dug. A field with something in it that the player's
        /// tools can't break is left out whole: it's all of a field or none of it.
        /// </summary>
        public readonly List<TileRect> Fields = new();

        /// <summary>
        /// Set when this run only clears one area, once: nothing is dug, planted, watered or picked, the
        /// marked fields are beside the point, and what the tools can't break is left and listed rather
        /// than turning the whole area down.
        /// </summary>
        public TileRect? ClearOnly;
        public TileRect[] ClearArea = Array.Empty<TileRect>();

        /// <summary>What a clear-only run couldn't break, by kind and the tool it needs.</summary>
        public readonly Dictionary<(string Name, FarmTool Tool, int Level), HashSet<Point>> Left = new();

        /// <summary>The bare ground chosen to be hoed, and which seed goes on which tile.</summary>
        public readonly HashSet<Point> TillSet = new();
        public Dictionary<(int X, int Y), string> Seeds = new();

        /// <summary>Which sprinkler or scarecrow goes on which tile, what the new sprinklers will reach, and what's been put down.</summary>
        public readonly Dictionary<Point, string> Placings = new();
        public readonly HashSet<Point> WillSprinkle = new(), PutDown = new();

        /// <summary>Which fertilizer goes on which crop that's growing already.</summary>
        public readonly Dictionary<Point, string> Feed = new();

        /// <summary>The animal it's going to, the one it has just touched (and what for), and the ones left alone.</summary>
        public Character? Chasing, Tending;
        public Care TendedFor;
        public int ChaseSince, TendedAt, TendTries;
        public readonly HashSet<Character> AnimalsLeft = new();

        /// <summary>The kinds of seed in the backpack at the start: what's picked up on the way (mixed seeds from weeds) isn't planted.</summary>
        public readonly HashSet<string> SeedKinds = new();

        /// <summary>Where jobs were done, and so where what they dropped may be lying.</summary>
        public readonly HashSet<Point> Touched = new();
        public readonly HashSet<Point> DropsLeft = new();
        public Point? Fetching;
        public int FetchSince, ShuffleSince, SettleSince;

        /// <summary>Whether it has stepped to the middle of the spot it's working from (or given up trying).</summary>
        public bool Settled;

        /// <summary>What was tried without getting anywhere, and what's been given up on.</summary>
        public readonly Dictionary<(Point, Job), int> Tried = new();
        public readonly HashSet<(Point, Job)> Failed = new();
        public readonly HashSet<Point> Unreached = new();

        /// <summary>The last thing done, to see on the next free tick whether it worked.</summary>
        public Job LastJob;
        public Point LastTile;
        public object? LastThing;
        public float LastHealth;
        public int LastWater;
        public readonly List<Point> LastRipe = new();

        public bool Refilling, NoWater;

        /// <summary>Set when it has to stop (energy, the clock): it picks up what's lying about first, and then says this.</summary>
        public string? Leaving;
        public Point RefillStand, RefillAt;

        /// <summary>Whether the chests have been looked into yet (once, before the first trip).</summary>
        public bool ChestsLooked;

        /// <summary>The question about the chests, while it's up.</summary>
        public FetchMenu? Ask;

        /// <summary>What the question had ticked when it came up, and the chests in other places it counted on.</summary>
        public readonly HashSet<string> Suggested = new();
        public readonly List<ChestHere> Elsewhere = new();

        /// <summary>The round of the chests, while it's being made.</summary>
        public Errand? Errand;

        /// <summary>What the player has said no to, and the day they said it: it isn't suggested again that day.</summary>
        public readonly HashSet<string> TurnedDown = new();
        public int TurnedDownDay = -1;

        public int YieldUntil, LastScan = int.MinValue / 2, StuckSince, WaitSince, Health, MessageSince;
        public Vector2 StuckFrom;
        public bool Dirty = true;
        public int StuckAtStation;

        public int RowsTurned, TurnsAtStart, RestoreUntil;
        public readonly HandRules Hands = new();
        public readonly List<Food> Foods = new();
        public int FoodsListedAt = int.MinValue / 2;

        /// <summary>Things said once: what was left and why, what's missing.</summary>
        public readonly HashSet<string> Said = new();

        public Tally Tally = new();
        public readonly Func<int, int, bool> Solid;

        public Run()
        {
            MineGrid grid = Scanner.Grid;
            Solid = (x, y) => !grid.IsOpen(x, y);
        }
    }

    private readonly Func<ModConfig> getConfig;
    private readonly IMonitor monitor;
    private readonly PerScreen<Run> runs = new(() => new Run());
    private readonly HashSet<Point> sweep = new();
    private bool loggedError;

    public FarmPilot(Func<ModConfig> getConfig, IMonitor monitor)
    {
        this.getConfig = getConfig;
        this.monitor = monitor;
        Instance = this;
    }

    /// <summary>Set by test tools to hear what the pilot decides, one line each. Unset in normal play.</summary>
    internal static Action<string>? Log { get; set; }

    public static FarmPilot? Instance { get; private set; }

    /// <summary>Whether farm chores are running on this screen.</summary>
    public static bool ActiveHere => Instance is not null && Instance.runs.Value.Active;

    /// <summary>The area being cleared on this screen, if what's running is a clear-only run.</summary>
    public static TileRect? ClearingHere => Instance is not null && Instance.runs.Value.Active ? Instance.runs.Value.ClearOnly : null;

    /// <summary>What has happened on this screen's chores (the last ones, if none are running).</summary>
    public Tally Report => runs.Value.Tally;

    /*********
    ** Starting and stopping
    *********/
    public void Toggle()
    {
        if (runs.Value.Active)
            Finish(runs.Value, "Farming stopped", done: false);
        else
            Start();
    }

    /// <summary>Start the chores here. Returns false, with a message on screen, if it can't.</summary>
    public bool Start() => Begin(null);

    /// <summary>
    /// Clear one area, once, and do nothing else: everything in it the player's tools can break is taken
    /// out and what drops is fetched. Returns false, with a message on screen, if it can't start.
    /// </summary>
    public bool StartClearing(TileRect area) => Begin(area);

    private bool Begin(TileRect? clearOnly)
    {
        Run run = runs.Value;
        if (run.Active)
            return true;
        if (!Context.IsWorldReady || Game1.currentLocation is not { } place)
            return false;
        if (MinePilot.ActiveHere)
            return Refuse("Stop the mine descent first");
        // (A walk to someone gives way: the chores were asked for after it. So does a round of foraging.)
        Junimotone.Quests.QuestPilot.Instance?.Stop(quiet: true);
        Junimotone.Foraging.ForagePilot.Instance?.Stop(quiet: true);
        Junimotone.Walking.WalkPilot.Instance?.Stop();
        if (place is StardewValley.Locations.MineShaft || place is StardewValley.Locations.VolcanoDungeon)
            return Refuse("There's nothing to farm down here");
        if (!PilotInput.Available || run.Input.SlotTaken)
            return Refuse("This version of the game doesn't let the mod walk for you");

        run.Active = true;
        run.Tally = new Tally();
        run.GoingTo = null;
        run.Ways = null;
        run.Visits.Clear();
        run.Blocked.Clear();
        run.OutOfReach.Clear();
        run.Kept.Clear();
        run.FieldPlaces.Clear();
        run.SeedsWantField = null;
        run.ThingsWantField = "";
        run.ToppedUp = false;
        run.Touring = false;
        run.AnyFields = FieldsIn(place).Count > 0;
        if (clearOnly is null && getConfig().Farming.WholeFarm && IsOwnGround(place) && PlacesOf(place, Game1.player) is var farm && IsOneOf(farm, place))
        {
            run.Touring = true;
            run.AnyFields = farm.Exists(other => FieldsIn(other).Count > 0);
        }
        run.AnimalsLeft.Clear();
        run.Leaving = null;
        run.MessageSince = 0;
        if (run.RestoreUntil == 0)
            run.RowsTurned = 0;
        run.RestoreUntil = 0;
        run.TurnsAtStart = MineActions.Turns;
        run.Hands.Reset();
        run.Said.Clear();
        run.ClearOnly = clearOnly;
        run.ClearArea = clearOnly is TileRect only ? new[] { only } : Array.Empty<TileRect>();
        run.Left.Clear();
        run.ChestsLooked = false;
        run.Ask = null;
        run.Errand = null;
        run.SeedKinds.Clear();
        foreach (Item? item in Game1.player.Items)
        {
            if (item is StardewValley.Object { bigCraftable.Value: false } seed && seed.Category == StardewValley.Object.SeedsCategory)
                run.SeedKinds.Add(seed.ItemId);
        }
        SettleIn(run, place);
        run.Input.PlayerSteering = false;
        run.Input.Install();

        Say($"{(clearOnly is null ? "Farming" : "Clearing")} started. {Key()} stops it");
        return true;
    }

    /// <summary>Start afresh on the place the farmer is in: nothing is known about it yet.</summary>
    private static void SettleIn(Run run, GameLocation place)
    {
        run.Place = place;
        run.PlaceName = FieldMarker.NameOf(place);
        if (!run.Tally.Places.Contains(run.PlaceName))
            run.Tally.Places.Add(run.PlaceName);
        run.Booked = false;
        run.Gates.Reset();
        run.GateSince = 0;
        run.Round = 0;
        run.Plan = null;
        run.StationIndex = 0;
        run.ActedThisRound = 0;
        run.TillSet.Clear();
        run.Seeds.Clear();
        run.Placings.Clear();
        run.WillSprinkle.Clear();
        run.PutDown.Clear();
        run.Feed.Clear();
        run.Chasing = run.Tending = null;
        run.TendTries = 0;
        run.Tried.Clear();
        run.Failed.Clear();
        run.Unreached.Clear();
        run.LastJob = Job.None;
        run.Refilling = false;
        run.NoWater = false;
        run.YieldUntil = 0;
        run.LastScan = int.MinValue / 2;
        run.StuckSince = 0;
        run.WaitSince = 0;
        run.StuckAtStation = 0;
        run.SettleSince = 0;
        run.Settled = false;
        run.Health = Game1.player.health;
        run.Dirty = true;
        run.Path.Clear();
        run.FoodsListedAt = int.MinValue / 2;
        run.Touched.Clear();
        run.DropsLeft.Clear();
        run.Fetching = null;
        run.ShuffleSince = 0;
        run.Fields.Clear();
        run.Scanner.Reset();
    }

    /// <summary>Stop this screen's chores, if they're running.</summary>
    public void Stop(string message)
    {
        if (runs.Value.Active)
            Finish(runs.Value, message, done: false);
    }

    /// <summary>Stop every screen's chores without a word (back at the title screen).</summary>
    public void Reset()
    {
        foreach (var pair in runs.GetActiveValues())
        {
            pair.Value.Active = false;
            pair.Value.RestoreUntil = 0;
            pair.Value.TurnedDown.Clear();
            pair.Value.Input.Remove();
        }
    }

    private static bool Refuse(string message)
    {
        Game1.addHUDMessage(new HUDMessage(message) { noIcon = true });
        return false;
    }

    private void Finish(Run run, string message, bool done)
    {
        run.Active = false;
        run.Input.Remove();
        if (run.GoingTo is not null)
        {
            run.GoingTo = null;
            Junimotone.Walking.WalkPilot.Instance?.Stop(quiet: true);
        }
        CloseBooks(run);
        // (The question about the chests goes with the run it was for. A chest it has open is left to the player.)
        if (run.Ask is not null && ReferenceEquals(Game1.activeClickableMenu, run.Ask))
            Game1.exitActiveMenu();
        run.Ask = null;
        if (run.Errand is not null)
            EndErrand(run, run.Errand, cutShort: true);
        run.RestoreUntil = Context.IsWorldReady && !MineActions.RestoreRows(Game1.player, ref run.RowsTurned) ? Game1.ticks + RestoreWait : 0;
        bool clearing = run.ClearOnly is not null;
        if (done && run.Tally.Places.Count > 1)
            message += $" in {run.Tally.Places.Count} places";
        if (clearing && message.StartsWith("Farming", StringComparison.Ordinal))
            message = "Clearing" + message.Substring("Farming".Length);
        Tally t = run.Tally;
        t.RowTurns = MineActions.Turns - run.TurnsAtStart;
        t.OutOfReach = run.OutOfReach.Values.Sum();
        t.Gates += run.Gates.Opened;

        // What it did.
        var did = new List<string>();
        void Count(int n, string what)
        {
            if (n > 0)
                did.Add($"{n} {what}");
        }
        Count(t.Harvested, "harvested");
        Count(t.Cleared, "cleared");
        Count(t.Tilled, "tilled");
        Count(t.Planted, "planted");
        Count(t.Watered, "watered");
        Count(t.Sprinklers, t.Sprinklers == 1 ? "sprinkler placed" : "sprinklers placed");
        Count(t.Scarecrows, t.Scarecrows == 1 ? "scarecrow placed" : "scarecrows placed");
        Count(t.Emptied, t.Emptied == 1 ? "machine emptied" : "machines emptied");
        Count(t.Shaken, t.Shaken == 1 ? "tree or bush picked" : "trees and bushes picked");
        Count(t.Gathered, "picked up");
        Count(t.Dug, "dug up");
        Count(t.Fed, "fed");
        Count(t.Petted, "petted");
        Count(t.Milked, "milked or shorn");
        string summary = did.Count > 0 ? $"{message}: {string.Join(", ", did)}" : done ? $"{message}: nothing needed doing" : message;

        // What it left, and why.
        if (done)
        {
            var kept = new Dictionary<string, int>();
            foreach (KeyValuePair<string, int> pair in run.Kept.Values.SelectMany(place => place))
                kept[pair.Key] = kept.GetValueOrDefault(pair.Key) + pair.Value;
            if (kept.Count > 0)
                t.Notes.Add($"left alone in the {(clearing ? "area" : "fields")}: " + string.Join(", ", kept.Select(pair => pair.Value > 1 ? $"{pair.Value} x {pair.Key}" : pair.Key)));
        }
        if (run.Left.Count > 0)
        {
            var left = new List<LeftItem>();
            foreach (KeyValuePair<(string Name, FarmTool Tool, int Level), HashSet<Point>> pair in run.Left)
                left.Add(new LeftItem(pair.Key.Name, pair.Value.Count, pair.Key.Tool.ToString().ToLowerInvariant(), LevelName(pair.Key.Level)));
            t.Notes.Add(LeftBehind.Describe(left));
        }
        foreach (KeyValuePair<string, int> pair in run.OutOfReach)
        {
            // (Where, if there's any doubt.)
            string where = t.Places.Count == 1 && t.Places[0] == pair.Key ? "" : $" in {Junimotone.Walking.WalkPilot.InASentence(Junimotone.People.Whereabouts.PlaceName(pair.Key))}";
            if (pair.Value > 0)
                t.Notes.Add(pair.Value == 1 ? $"1 tile couldn't be reached{where}" : $"{pair.Value} tiles couldn't be reached{where}");
        }
        if (!clearing && run.Place is not null && getConfig().Farming.Plant && (run.SeedsWantField is not null || (done && run.FieldPlaces.Count > 0)))
        {
            // The seeds that would grow in one of those places and are still in the backpack.
            var held = new Dictionary<string, int>();
            foreach (GameLocation place in run.SeedsWantField is { } bare ? new List<GameLocation> { bare } : run.FieldPlaces)
            {
                foreach (SeedStock seed in SeedsHeld(run, Game1.player, place))
                    held[seed.Id] = seed.Count;
            }
            int left = held.Values.Sum();
            if (left > 0 && run.SeedsWantField is not null)
                t.Notes.Add("seeds left over: mark a field (Farming page) to have new ground dug for them");
            else if (left > 0)
                t.Notes.Add(left == 1 ? "1 seed left over: no more ground for it in the fields" : $"{left} seeds left over: no more ground for them in the fields");
        }

        if (run.ThingsWantField.Length > 0)
            t.Notes.Add($"mark a field (Farming page) to have the {run.ThingsWantField} you carry put down");

        t.Ended = summary;
        Say(summary);
        foreach (string note in t.Notes)
            Say(note);
    }

    private void Say(string message)
    {
        Game1.addHUDMessage(new HUDMessage(message) { noIcon = true });
        monitor.Log(message, LogLevel.Info);
    }

    private string Key()
    {
        var keys = getConfig().FarmKey;
        return keys.IsBound ? keys.ToString() : "The Farming page";
    }

    /*********
    ** Each tick
    *********/
    /// <summary>Once a tick, before the game reads its input.</summary>
    public void Update()
    {
        Run run = runs.Value;
        if (!run.Active)
        {
            if (run.RestoreUntil != 0)
            {
                if (!Context.IsWorldReady || Game1.ticks > run.RestoreUntil || MineActions.RestoreRows(Game1.player, ref run.RowsTurned))
                    run.RestoreUntil = 0;
            }
            return;
        }
        try
        {
            Step(run);
        }
        catch (Exception ex)
        {
            Finish(run, "Farming stopped: something went wrong", done: false);
            if (!loggedError)
            {
                loggedError = true;
                monitor.Log($"The farm chores hit an error and stopped. Please report this.\n{ex}", LogLevel.Error);
            }
        }
    }

    private void Step(Run run)
    {
        Farmer player = Game1.player;
        FarmingSettings settings = getConfig().Farming;
        int tick = Game1.ticks;

        if (run.GoingTo is not null)
        {
            Travel(run);
            return;
        }
        if (!ReferenceEquals(Game1.currentLocation, run.Place))
        {
            Idle(run);
            if (!Game1.eventUp && (Game1.locationRequest is not null || Game1.fadeToBlack))
                return;
            Finish(run, "Farming stopped: you left", done: false);
            return;
        }
        GameLocation place = run.Place!;

        // The question about the chests, and a chest it has opened.
        if (run.Ask is not null)
        {
            HearAnswer(run);
            return;
        }
        if (IsOurChest(run, Game1.activeClickableMenu))
        {
            TakeOut(run, (ItemGrabMenu)Game1.activeClickableMenu, player, tick);
            return;
        }
        if (run.Errand is { Opened: true } && Game1.activeClickableMenu is null)
        {
            // It was open and now it isn't, and it wasn't shut from here: the player did that.
            Finish(run, "Farming stopped", done: false);
            return;
        }

        // The game's own boxes. A message (the work turns things up: a first geode, a lost book, and the
        // game holds each one up and says so) is clicked away after a moment. A question is the player's.
        if (Game1.activeClickableMenu is DialogueBox box)
        {
            Idle(run);
            if (box.isQuestion)
            {
                if (Walking.WalkPilot.RidingHere)
                    return;
                Finish(run, "Farming stopped: the game is asking you something", done: false);
                return;
            }
            if (run.MessageSince == 0)
            {
                run.MessageSince = tick;
                Log?.Invoke($"the game says: {box.getCurrentString()}");
            }
            if (tick - run.MessageSince > MessageWait && !box.transitioning)
                box.receiveLeftClick(0, 0);
            return;
        }
        run.MessageSince = 0;
        if (Game1.activeClickableMenu is not null)
        {
            Log?.Invoke($"a menu opened: {Game1.activeClickableMenu.GetType().Name}");
            Finish(run, "Farming stopped: a menu opened", done: false);
            return;
        }
        if (Game1.fadeToBlack || Game1.globalFade || Game1.locationRequest is not null || Game1.eventUp || Game1.dialogueUp || Game1.IsChatting)
        {
            Idle(run);
            return;
        }

        // While Esc is down the game drops whatever is holding keys for the player. Take that as "stop".
        if (!run.Input.Installed)
        {
            Finish(run, "Farming stopped", done: false);
            return;
        }

        // A field is no place to be hurt: whatever did it needs the player's attention.
        if (player.health < run.Health)
        {
            Finish(run, "Farming stopped: you were hurt", done: false);
            return;
        }
        run.Health = player.health;

        // The player's hands on the keys win.
        if (run.Input.PlayerSteering)
        {
            run.Input.PlayerSteering = false;
            run.YieldUntil = tick + YieldTicks;
        }
        if (tick < run.YieldUntil)
        {
            Idle(run);
            run.Path.Clear();
            run.Dirty = true;
            return;
        }

        // An upgraded hoe or can charges while the tool button is held and acts when it's let go: let go at
        // once, so it acts on the one tile it was aimed at.
        if (player.UsingTool && player.canReleaseTool && player.CurrentTool is Hoe or WateringCan)
            run.Input.ReleaseTool = true;

        bool busy = player.UsingTool || player.isEating || !player.CanMove || player.freezePause > 0;
        if (player.UsingTool && player.CurrentTool is Tool inUse)
            run.Hands.Used(inUse);

        // Energy and the clock.
        if (tick - run.FoodsListedAt >= 30)
        {
            MineActions.ListFood(player, run.Foods);
            run.FoodsListedAt = tick;
        }
        var limits = new ChoreLimits { EatFood = settings.EatFood, EatEnergy = settings.EatEnergy, StopEnergy = settings.StopEnergy, StopByTime = settings.StopByTime };
        bool food = settings.EatFood && MineActions.MayEat(player, place) && DescentRules.PickFood(run.Foods, forHealth: false, forEnergy: true, settings.FoodPriceCap) >= 0;
        switch (ChoreRules.Judge(player.Stamina, Game1.timeOfDay, food, limits, out LeaveReason reason))
        {
            case Verdict.Eat:
                Idle(run);
                if (!busy)
                    Eat(run, player, settings);
                return;

            case Verdict.Leave:
                // Walking costs no energy: what the work dropped is picked up first (below).
                if (run.Leaving is null)
                {
                    run.Leaving = reason == LeaveReason.Late ? "Farming stopped: it's getting late" : "Farming stopped: energy is low and there's nothing to eat";
                    run.Path.Clear();
                    run.Dirty = true;
                    Log?.Invoke($"stopping ({run.Leaving}); picking up first");
                }
                break;
        }
        if (busy)
        {
            Idle(run);
            return;
        }

        // Out of a gate it opened: shut it again.
        if (run.Gates.ShutBehind(place, player))
        {
            Idle(run);
            run.Dirty = true;
            return;
        }

        // Look at the place, and see what the last thing done came to.
        IReadOnlyList<TileRect> fields = run.ClearOnly is not null ? run.ClearArea : FieldsIn(place);
        if (run.Dirty || tick - run.LastScan >= ScanEvery)
        {
            run.Scanner.Scan(place, player, fields, tick, Wanted(run, settings, place));
            OpenForClearing(run, player, settings);
            Point at = player.TilePoint;
            run.Route.Build(run.Scanner.Grid, at.X, at.Y);
            run.LastScan = tick;
            run.Dirty = false;
        }
        CheckLast(run, player);

        if (run.Leaving is not null)
        {
            if (run.Errand is not null)
                EndErrand(run, run.Errand, cutShort: true);
            if (Fetch(run, player, tick))
                return;
            Idle(run);
            Finish(run, run.Leaving, done: false);
            return;
        }

        if (run.Refilling)
        {
            Refill(run, player, tick);
            return;
        }

        if (!run.ChestsLooked)
        {
            run.ChestsLooked = true;
            if (AskAboutChests(run, place, player, settings, fields))
            {
                Idle(run);
                return;
            }
        }
        if (run.Errand is not null && GoToChests(run, place, player, tick))
            return;

        if (run.Plan is null)
        {
            if (run.Round >= MaxRounds || !MakePlan(run, place, player, player.TilePoint, settings, fields))
            {
                if (TendAnimals(run, place, player, settings, tick))
                    return;
                // Nothing more to do but fetch what the work dropped: scythed crops, and wood, stone and fibre.
                if (Fetch(run, player, tick))
                    return;
                if (StepOutOfGate(run, place, player, tick))
                    return;
                Idle(run);
                if (!GoOn(run, place, player, settings))
                    Finish(run, "Farming done", done: true);
                return;
            }
        }
        Work(run, place, player, settings, tick);
    }

    /// <summary>The work here is done, but the farmer is still standing half in a gate that's to be shut: step clear of it. False once there's no need.</summary>
    private bool StepOutOfGate(Run run, GameLocation place, Farmer player, int tick)
    {
        if (run.Gates.InTheWayOf(place, player) is not Point gate)
            return false;
        if (run.GateSince == 0)
            run.GateSince = tick;
        if (tick - run.GateSince > GateWait)
            return false;
        Point to = player.TilePoint;
        if (to == gate && !run.Route.BestSide(gate.X, gate.Y, straightOnly: true, out to.X, out to.Y))
            return false;
        run.Dirty = true;
        WalkTo(run, player, to.X, to.Y, tick, () => run.GateSince = tick - GateWait);
        return true;
    }

    /// <summary>Hold no movement keys (the pilot stays in the game's input slot, to notice the player steering).</summary>
    private static void Idle(Run run)
    {
        run.Input.MoveX = 0;
        run.Input.MoveY = 0;
        run.StuckSince = 0;
    }

    /*********
    ** Planning
    *********/
    private static Tool? ToolOf(Farmer player, FarmTool kind) =>
        FarmScanner.FindTool(player, kind) is int slot and >= 0 ? player.Items[slot] as Tool : null;

    /// <summary>Whether the player's tools can break something, and with which.</summary>
    private static Tool? Breaker(Farmer player, Obstacle obstacle)
    {
        Tool? tool = ToolOf(player, obstacle.Tool);
        if (tool is not null && tool.UpgradeLevel >= obstacle.NeedLevel)
            return tool;
        if (!obstacle.AnyTool)
            return null;
        // Weeds: the scythe costs no energy, but anything with an edge will do.
        return OneTileTool(player);
    }

    /// <summary>A tool that only hits the tile it's aimed at, for weeds where the scythe's swing would reach too far.</summary>
    private static Tool? OneTileTool(Farmer player) =>
        ToolOf(player, FarmTool.Axe) ?? ToolOf(player, FarmTool.Pickaxe) ?? ToolOf(player, FarmTool.Hoe);

    /// <summary>
    /// Which way to face to swing the scythe at a tile from a spot, so that the swing takes nothing along
    /// that this run wouldn't cut, reap or clear anyway: what's past the edge of the fields being cleared,
    /// crops that aren't due. The way the tile lies is tried first. -1 if no way will do.
    /// </summary>
    private int ScytheFacing(Run run, Farmer player, FarmingSettings settings, MeleeWeapon scythe, Point from, Point tile)
    {
        GameLocation place = run.Place!;
        // From where the farmer really is, when it's there: a swing's reach moves with the farmer.
        Rectangle box = player.TilePoint == from ? player.GetBoundingBox() : ScytheSweep.BoxOn(from);
        int first = Walk.Facing(from.X, from.Y, tile.X, tile.Y);
        for (int turn = 0; turn < 4; turn++)
        {
            int facing = (first + turn) % 4;
            ScytheSweep.Tiles(scythe, box, facing, sweep);
            if (!sweep.Contains(tile))
                continue;
            bool clean = true;
            foreach (Point other in sweep)
            {
                if (other != tile && ScytheSweep.Changes(place, other, scythe) && !DueAnyway(run, player, settings, other))
                {
                    clean = false;
                    break;
                }
            }
            if (clean)
                return facing;
        }
        return -1;
    }

    /// <summary>Whether this run would cut, reap or clear what's on a tile anyway, so a scythe's swing may take it along.</summary>
    private static bool DueAnyway(Run run, Farmer player, FarmingSettings settings, Point tile)
    {
        FarmScanner scan = run.Scanner;
        if (scan.Plots.TryGetValue(tile, out Plot? plot))
        {
            if (run.ClearOnly is not null)
                return false;
            return plot.Dead ? settings.Harvest && !run.Failed.Contains((tile, Job.ClearDead))
                : WillPick(plot, settings, player) && !run.Failed.Contains((tile, plot.ByScythe ? Job.Reap : Job.Pick));
        }
        if (scan.Obstacles.TryGetValue(tile, out Obstacle? obstacle))
        {
            return (settings.Clear || run.ClearOnly is not null) && InFields(run, obstacle) && !run.Failed.Contains((tile, Job.Clear))
                && Breaker(player, obstacle) is not null;
        }
        return false;
    }

    private static bool InFields(Run run, Obstacle obstacle)
    {
        foreach (TileRect field in run.Fields)
        {
            if (obstacle.Overlaps(field))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Leave a tile the scythe can't be swung at from the spot it's being worked from without taking what's
    /// beside it along (and that nothing else will do): it's left for the rest of the run, and said why.
    /// </summary>
    private void HoldBack(Run run, Point tile, Job job)
    {
        if (!run.Failed.Add((tile, job)))
            return;
        Log?.Invoke($"{job} at {tile} held back: every swing of the scythe from {Game1.player.TilePoint} takes in something that's to stay");
        Note(run, job == Job.Clear
            ? "some grass or weeds at the edge were left: the scythe's swing would have cut past the edge too"
            : "some crops were left: the scythe's swing would have taken what's next to them too");
    }

    private static string LevelName(int level) => level switch
    {
        1 => "copper",
        2 => "steel",
        3 => "gold",
        4 => "iridium",
        _ => "",
    };

    /// <summary>The seeds in the backpack that the game would plant here today, in backpack order.</summary>
    private static List<SeedStock> SeedsHeld(Run run, Farmer player, GameLocation place)
    {
        var stock = new List<SeedStock>();
        foreach (Item? item in player.Items)
        {
            if (!Plantable(item, place, out CropData? data) || item is not StardewValley.Object seed || !run.SeedKinds.Contains(seed.ItemId))
                continue;
            int at = stock.FindIndex(s => s.Id == seed.ItemId);
            if (at >= 0)
                stock[at] = stock[at] with { Count = stock[at].Count + seed.Stack };
            else
                stock.Add(new SeedStock(seed.ItemId, seed.Stack, data!.IsRaised));
        }
        return stock;
    }

    /// <summary>Whether something is a seed the game would plant here today.</summary>
    private static bool Plantable(Item? item, GameLocation place, out CropData? data)
    {
        data = null;
        if (item is not StardewValley.Object seed || seed.bigCraftable.Value || seed.Category != StardewValley.Object.SeedsCategory || seed.isSapling())
            return false;
        string cropId = Crop.ResolveSeedId(seed.ItemId, place);
        if (!Crop.TryGetData(cropId, out data) || data.Seasons.Count == 0)
            return false;   // (a tree's seed, say)
        // (The game's own test, from HoeDirt.canPlantThisSeedHere.)
        return !place.IsOutdoors || place.SeedsIgnoreSeasonsHere() || data.Seasons.Contains(place.GetSeason());
    }

    /// <summary>Whether something is fertilizer for soil. (Tree Fertilizer is in the same category, and the soil test lets it by, but it only goes on trees.)</summary>
    private static bool IsFertilizer(Item? item) =>
        item is StardewValley.Object { bigCraftable.Value: false } fertilizer && fertilizer.Category == StardewValley.Object.fertilizerCategory && fertilizer.QualifiedItemId != "(O)805";

    private static Item? FindItem(Farmer player, string itemId)
    {
        foreach (Item? item in player.Items)
        {
            if (item is StardewValley.Object && item.ItemId == itemId && item.Stack > 0)
                return item;
        }
        return null;
    }

    /// <summary>Whether a ripe crop is one to pick, with the settings and tools as they are.</summary>
    private static bool WillPick(Plot plot, FarmingSettings settings, Farmer player) =>
        plot.Ripe && settings.Harvest && !(plot.Flower && settings.LeaveFlowers) && (!plot.ByScythe || ToolOf(player, FarmTool.Scythe) is not null);

    /// <summary>Work out the trip: what's to do, where to stand for it, in what order. False if there's nothing to do.</summary>
    /// <param name="at">Where it starts from.</param>
    private bool MakePlan(Run run, GameLocation place, Farmer player, Point at, FarmingSettings settings, IReadOnlyList<TileRect> fields)
    {
        FarmScanner scan = run.Scanner;
        MineRoute route = run.Route;
        if (run.Round > 0 && run.ActedThisRound == 0)
            return false;   // the last trip changed nothing: going round again won't either
        run.Round++;
        run.Tally.Rounds++;
        run.ActedThisRound = 0;
        // What's out of reach is worked out afresh: clearing opens ways to what was shut in before.
        run.Unreached.Clear();

        Tool? can = ToolOf(player, FarmTool.Can), hoe = ToolOf(player, FarmTool.Hoe), scythe = ToolOf(player, FarmTool.Scythe);
        bool clearing = run.ClearOnly is not null;
        bool clear = settings.Clear || clearing;
        List<SeedStock> stock = settings.Plant && !clearing ? SeedsHeld(run, player, place) : new List<SeedStock>();
        int seeds = stock.Sum(s => s.Count);
        bool trellis = stock.Any(s => s.Raised);

        // Soil that's empty, or will be once what's on it is picked or cleared.
        var toPlant = new HashSet<Point>();
        var work = new List<WorkTile>();
        // (A clear-only run leaves every crop and all the soil as they are.)
        foreach (Plot plot in clearing ? Enumerable.Empty<Plot>() : scan.Plots.Values)
        {
            bool wanted = false, beside = false;
            bool empties = false;
            if (plot.Dead)
            {
                if (settings.Harvest && scythe is not null && !run.Failed.Contains((plot.Tile, Job.ClearDead)))
                {
                    wanted = beside = true;
                    empties = true;
                }
            }
            else if (plot.Ripe && plot.ByScythe && scythe is null && settings.Harvest && !(plot.Flower && settings.LeaveFlowers))
                Note(run, "some ripe crops were left: they need a scythe, and there's none in the backpack");
            else if (WillPick(plot, settings, player) && !run.Failed.Contains((plot.Tile, plot.ByScythe ? Job.Reap : Job.Pick)))
            {
                wanted = true;
                beside |= plot.ByScythe;
                empties = !plot.Regrows;
            }
            if (!plot.InPot && (!plot.HasCrop || empties) && seeds > 0)
                toPlant.Add(plot.Tile);
            if (plot.NeedsWater && settings.Water && can is not null && !run.NoWater && !run.Failed.Contains((plot.Tile, Job.Water)))
                wanted = true;
            if (wanted)
                work.Add(new WorkTile(plot.Tile.X, plot.Tile.Y, beside));
        }

        // The fields to clear and dig: all of a field, or none of it. One with something standing in it
        // that the tools in the backpack can't break isn't started on.
        run.Fields.Clear();
        if (clearing)
        {
            // One area, cleared once: what can't be broken is left and listed, and the rest is cleared.
            run.Fields.Add(run.ClearOnly!.Value);
            run.Left.Clear();
            foreach (Obstacle obstacle in scan.Obstacles.Values)
            {
                if (!obstacle.Overlaps(run.ClearOnly.Value) || Breaker(player, obstacle) is not null)
                    continue;
                var kind = (obstacle.Name, obstacle.Tool, obstacle.NeedLevel);
                if (!run.Left.TryGetValue(kind, out HashSet<Point>? tiles))
                    run.Left[kind] = tiles = new HashSet<Point>();
                tiles.Add(obstacle.Tile);
            }
        }
        foreach (TileRect field in clearing ? Array.Empty<TileRect>() : fields)
        {
            Obstacle? stopper = null;
            if (settings.Clear)
            {
                foreach (Obstacle obstacle in scan.Obstacles.Values)
                {
                    if (obstacle.Overlaps(field) && Breaker(player, obstacle) is null)
                    {
                        stopper = obstacle;
                        break;
                    }
                }
            }
            if (stopper is null)
            {
                run.Fields.Add(field);
                continue;
            }
            Tool? weak = ToolOf(player, stopper.Tool);
            string tool = stopper.Tool.ToString().ToLowerInvariant();
            string need = weak is null ? $"there's no {tool} in the backpack" : $"it needs a {LevelName(stopper.NeedLevel)} {tool}";
            Note(run, $"the field at {field.X},{field.Y} wasn't cleared or dug: it has a {stopper.Name} in it, and {need}");
        }

        // The way to everything now goes through what's being cleared in those fields.
        OpenForClearing(run, player, settings);
        route.Build(scan.Grid, at.X, at.Y);

        // What stands in the way in those fields.
        if (clear)
        {
            foreach (Obstacle obstacle in scan.Obstacles.Values)
            {
                if (run.Failed.Contains((obstacle.Tile, Job.Clear)) || Breaker(player, obstacle) is null)
                    continue;
                bool inField = false;
                foreach (TileRect field in run.Fields)
                    inField |= obstacle.Overlaps(field);
                if (inField)
                    work.Add(new WorkTile(obstacle.Tile.X, obstacle.Tile.Y, FromBeside: true));
            }
        }

        // Sprinklers and scarecrows from the backpack: only in those fields too.
        run.Placings.Clear();
        run.WillSprinkle.Clear();
        if (!clearing)
        {
            var sprinklers = new List<SprinklerStock>();
            var scarecrows = new List<ScarecrowStock>();
            CountStock(player.Items, settings, place, sprinklers, scarecrows);
            if (sprinklers.Count + scarecrows.Count > 0 && !run.AnyFields)
                run.ThingsWantField = sprinklers.Count > 0 ? "sprinklers" : "scarecrows";
            foreach (Placing spot in Lay(run, place, player, settings, run.Fields, sprinklers, scarecrows, obstacle => Breaker(player, obstacle) is not null, run.WillSprinkle))
            {
                var tile = new Point(spot.X, spot.Y);
                run.Placings[tile] = spot.Id;
                toPlant.Remove(tile);
                work.Add(new WorkTile(spot.X, spot.Y, FromBeside: true));
            }
        }

        // What there is to collect. (Hay only once there's some to be had, and the hopper only for a trough that's short of it.)
        foreach (Find find in scan.Finds.Values)
        {
            if (PendingFind(run, find, new Point(-1, -1), player, out _) != Job.None)
                work.Add(new WorkTile(find.Tile.X, find.Tile.Y, FromBeside: true));
        }

        // New ground, for the seeds that are left over: only in the marked fields.
        run.TillSet.Clear();
        int leftOver = seeds - toPlant.Count;
        // (On the way round the farm, a field somewhere else may be waiting for them; and nobody wants one in a barn.)
        bool couldHaveField = !run.AnyFields && (!run.Touring || place.IsOutdoors || place.IsGreenhouse);
        if (settings.Till && settings.Plant && leftOver > 0)
        {
            if (hoe is null)
            {
                if (fields.Count > 0 || couldHaveField)
                    Note(run, "no hoe in the backpack: no new ground was dug");
            }
            else if (fields.Count == 0)
            {
                if (couldHaveField)
                    run.SeedsWantField ??= place;
            }
            else if (run.Fields.Count > 0)
            {
                bool CanTill(int x, int y)
                {
                    var tile = new Point(x, y);
                    if (run.Failed.Contains((tile, Job.Hoe)) || run.Placings.ContainsKey(tile))
                        return false;
                    if (scan.Bare.Contains(tile))
                        return true;
                    // (Or it will be bare once what's on it has been cleared: a single-tile thing on diggable ground.)
                    return settings.Clear && scan.Obstacles.TryGetValue(tile, out Obstacle? obstacle) && obstacle.Thing is not ResourceClump and not LargeTerrainFeature
                        && Breaker(player, obstacle) is not null && !run.Failed.Contains((tile, Job.Clear)) && FarmScanner.Diggable(place, x, y);
                }
                foreach ((int x, int y) in TillPlan.Choose(run.Fields, CanTill, (x, y) => scan.Plots.TryGetValue(new Point(x, y), out Plot? plot) && !plot.InPot,
                             (x, y) => scan.Sprinkled.Contains(new Point(x, y)) || run.WillSprinkle.Contains(new Point(x, y)), leftOver, at.X, at.Y))
                {
                    var tile = new Point(x, y);
                    run.TillSet.Add(tile);
                    toPlant.Add(tile);
                    work.Add(new WorkTile(x, y, FromBeside: true));
                }
            }
        }

        // What fertilizer that leaves over, for the crops that are growing.
        FeedGrowing(run, player, settings, toPlant);
        foreach (Point tile in run.Feed.Keys)
            work.Add(new WorkTile(tile.X, tile.Y));

        // Soil that only needs a seed. (A trellis crop mustn't be planted underfoot: it shuts the farmer in.)
        foreach (Point tile in toPlant)
            work.Add(new WorkTile(tile.X, tile.Y, FromBeside: trellis));

        // A spot can be on something that's cleared on the way to it.
        FieldPlan plan = FieldPlan.Make(work, (x, y) => !scan.Grid.IsClosed(x, y) && route.CanReach(x, y) && !scan.Gates.Contains(new Point(x, y)), at.X, at.Y,
            clearedOnArrival: (x, y) => !scan.Grid.IsOpen(x, y));
        foreach ((int x, int y) in plan.OutOfReach)
            run.Unreached.Add(new Point(x, y));
        if (plan.Stations.Count == 0)
            return false;

        // Which seed goes where, along the trip.
        var inOrder = new List<(int X, int Y)>();
        var listed = new HashSet<(int X, int Y)>();
        foreach (Station station in plan.Stations)
        {
            foreach ((int X, int Y) tile in station.Tiles)
            {
                if (toPlant.Contains(new Point(tile.X, tile.Y)) && listed.Add(tile))
                    inOrder.Add(tile);
            }
        }
        run.Seeds = PlantPlan.Assign(inOrder, stock, (_, _, _) => true, (x, y) => !scan.Grid.IsOpen(x, y) && !listed.Contains((x, y)));

        run.Plan = plan;
        run.StationIndex = 0;
        run.StuckAtStation = 0;
        run.Path.Clear();
        run.Tally.Stops += plan.Stations.Count;
        run.Tally.PlannedWalk += (int)plan.Walk;
        Log?.Invoke($"{run.PlaceName}, round {run.Round}: {work.Count} tiles of work from {plan.Stations.Count} spots, {plan.Walk:0} tiles of walking; {run.TillSet.Count} to dig, {run.Seeds.Count} to plant, {plan.OutOfReach.Count} out of reach");
        return true;
    }

    private void Note(Run run, string note)
    {
        if (run.Said.Add(note))
            run.Tally.Notes.Add(note);
    }

    /*********
    ** Working
    *********/
    /// <summary>What's due on a tile right now, and what to do it with.</summary>
    /// <param name="from">The tile the farmer stands on, or will: a hoe, an axe or a scythe can't be used on that one.</param>
    /// <param name="here">Whether <paramref name="from"/> is the spot the tile is worked from (the farmer is there, or on the way there to work): a job the scythe can't do from there without taking too much is then left for good.</param>
    private Job Pending(Run run, Point tile, Point from, Farmer player, FarmingSettings settings, out Item? with, bool here = false)
    {
        with = null;
        FarmScanner scan = run.Scanner;
        bool underfoot = tile == from;
        bool Open(Job job) => !run.Failed.Contains((tile, job));
        // A scythe's swing takes in the tiles round the one it's aimed at: is there a way to swing it from here that takes nothing it shouldn't?
        // (Only judged from beside the tile: from further off, it's judged when the farmer gets there.)
        bool Sweeps(Tool scythe, Job job)
        {
            if (scythe is not MeleeWeapon weapon || FieldPlan.Steps(from.X, from.Y, tile.X, tile.Y) > 1 || ScytheFacing(run, player, settings, weapon, from, tile) >= 0)
                return true;
            if (here)
                HoldBack(run, tile, job);
            return false;
        }

        if (scan.Finds.TryGetValue(tile, out Find? find) && PendingFind(run, find, from, player, out with) is var collect and not Job.None)
            return collect;
        with = null;
        // (Where one's going, whatever is in the way is cleared first.)
        if (run.Placings.TryGetValue(tile, out string? thingId) && !run.PutDown.Contains(tile) && !scan.Obstacles.ContainsKey(tile))
        {
            if (underfoot || !Open(Job.Place) || FindThing(player, thingId) is not { } thing)
                return Job.None;
            with = thing;
            return Job.Place;
        }

        if (scan.Plots.TryGetValue(tile, out Plot? plot))
        {
            if (run.ClearOnly is not null)
                return Job.None;
            Tool? scythe = ToolOf(player, FarmTool.Scythe);
            if (plot.Dead)
            {
                if (settings.Harvest && scythe is not null && !underfoot && Open(Job.ClearDead) && Sweeps(scythe, Job.ClearDead))
                {
                    with = scythe;
                    return Job.ClearDead;
                }
                return Job.None;
            }
            if (plot.Ripe && settings.Harvest && !(plot.Flower && settings.LeaveFlowers))
            {
                if (plot.Yields.Length > 0 && !player.HasRoomFor(plot.Yields, 1))
                    Note(run, "the backpack is full: some crops were left");
                else if (plot.ByScythe)
                {
                    if (scythe is not null && !underfoot && Open(Job.Reap) && Sweeps(scythe, Job.Reap))
                    {
                        with = scythe;
                        return Job.Reap;
                    }
                }
                else if (Open(Job.Pick))
                    return Job.Pick;
            }
            if (!plot.HasCrop && !plot.InPot && settings.Plant && run.Seeds.TryGetValue((tile.X, tile.Y), out string? seedId) && FindItem(player, seedId) is { } seed)
            {
                if (!(underfoot && IsRaised(seed, run.Place!)))
                {
                    if (settings.Fertilize && Open(Job.Fertilize) && FertilizerFor(run, plot, seed, player, settings) is { } fertilizer)
                    {
                        with = fertilizer;
                        return Job.Fertilize;
                    }
                    if (Open(Job.Plant))
                    {
                        with = seed;
                        return Job.Plant;
                    }
                }
            }
            if (plot.HasCrop && !plot.Ripe && Open(Job.Fertilize) && !plot.Dirt.HasFertilizer() && run.Feed.TryGetValue(tile, out string? feedId) && FindThing(player, feedId) is { } feed)
            {
                with = feed;
                return Job.Fertilize;
            }
            if (plot.NeedsWater && settings.Water && !run.NoWater && Open(Job.Water) && ToolOf(player, FarmTool.Can) is WateringCan can)
            {
                with = can;
                return can.WaterLeft > 0 || can.IsBottomless ? Job.Water : Job.Refill;
            }
            return Job.None;
        }

        if (scan.Obstacles.TryGetValue(tile, out Obstacle? obstacle))
        {
            bool inField = false;
            foreach (TileRect field in run.Fields)
                inField |= obstacle.Overlaps(field);
            if (!(settings.Clear || run.ClearOnly is not null) || !inField || !Open(Job.Clear))
                return Job.None;
            if (obstacle.Falling)
                return Job.Wait;
            if (underfoot || Breaker(player, obstacle) is not { } breaker)
                return Job.None;
            if (breaker is MeleeWeapon scythe && FieldPlan.Steps(from.X, from.Y, tile.X, tile.Y) <= 1 && ScytheFacing(run, player, settings, scythe, from, tile) < 0)
            {
                // At the edge, where every swing from here would cut past it: weeds can be cut with a tool
                // that only hits the one tile; grass can't.
                breaker = obstacle.AnyTool ? OneTileTool(player) : null;
                if (breaker is null)
                {
                    if (here)
                        HoldBack(run, tile, Job.Clear);
                    return Job.None;
                }
            }
            with = breaker;
            return Job.Clear;
        }

        if (run.TillSet.Contains(tile) && settings.Till && scan.Bare.Contains(tile) && !underfoot && Open(Job.Hoe) && ToolOf(player, FarmTool.Hoe) is { } hoe)
        {
            with = hoe;
            return Job.Hoe;
        }
        return Job.None;
    }

    private void Work(Run run, GameLocation place, Farmer player, FarmingSettings settings, int tick)
    {
        FieldPlan plan = run.Plan!;
        if (run.StationIndex >= plan.Stations.Count)
        {
            // The trip is over. Look again: clearing and picking leave new things to do.
            run.Plan = null;
            run.Dirty = true;
            Idle(run);
            return;
        }
        Station station = plan.Stations[run.StationIndex];
        Point at = player.TilePoint;

        if (at.X != station.X || at.Y != station.Y)
        {
            // Is there anything left to do there at all? (The last stop may have done it on the way.)
            bool any = false;
            var standing = new Point(station.X, station.Y);
            foreach ((int X, int Y) tile in station.Tiles)
                any |= Pending(run, new Point(tile.X, tile.Y), standing, player, settings, out _, here: true) != Job.None;
            // (The spot itself may be something to clear on the way in.)
            any |= !run.Scanner.Grid.IsOpen(station.X, station.Y) && Pending(run, standing, at, player, settings, out _) != Job.None;
            if (!any)
            {
                NextStation(run);
                return;
            }
            // What the work here dropped, before moving on.
            if (Fetch(run, player, tick, within: PickUpOnTheWay))
                return;
            WalkTo(run, player, station.X, station.Y, tick, () =>
            {
                foreach ((int X, int Y) tile in station.Tiles)
                    run.Unreached.Add(new Point(tile.X, tile.Y));
                NextStation(run);
            });
            return;
        }

        Idle(run);
        if (!MineActions.CanAct(player))
            return;
        if (!run.Settled)
        {
            // Step to the middle of the spot first.
            Box me = MonsterTracker.ToBox(player.GetBoundingBox());
            (int X, int Y) keys = Walk.Keys(me.Center, Walk.Centre(station.X, station.Y), Walk.Slack, quantize: false);
            if (keys != (0, 0) && Settling(run, tick))
            {
                run.Input.MoveX = keys.X;
                run.Input.MoveY = keys.Y;
                return;
            }
            run.Settled = true;
            run.SettleSince = 0;
        }
        // One kind of job at a time over the tiles in reach (all the digging, then all the planting, then
        // all the watering), so the tool in hand changes as seldom as it can.
        bool waiting = false;
        Job next = Job.None;
        Point nextTile = default;
        Item? nextWith = null;
        foreach ((int X, int Y) spot in station.Tiles)
        {
            var tile = new Point(spot.X, spot.Y);
            Job job = Pending(run, tile, at, player, settings, out Item? with, here: true);
            if (job == Job.None)
                continue;
            if (job == Job.Wait)
            {
                waiting = true;
                continue;
            }
            if (next == Job.None || Order(job) < Order(next))
            {
                next = job;
                nextTile = tile;
                nextWith = with;
            }
        }
        if (next == Job.Refill)
        {
            if (BeginRefill(run, place))
                return;
            run.Dirty = true;   // no water to be had: the tiles here have nothing more due
            return;
        }
        if (next != Job.None)
        {
            // The game won't put a trellis seed (or a sprinkler) on a tile the farmer is partly standing on: shuffle clear of it first.
            if ((next == Job.Place || (next == Job.Plant && IsRaised(nextWith!, place))) && Utility.doesRectangleIntersectTile(player.GetBoundingBox(), nextTile.X, nextTile.Y))
            {
                if (run.ShuffleSince == 0)
                    run.ShuffleSince = tick;
                if (tick - run.ShuffleSince < ClearOfTile)
                {
                    run.Input.MoveX = Math.Sign(at.X - nextTile.X);
                    run.Input.MoveY = Math.Sign(at.Y - nextTile.Y);
                    return;
                }
            }
            run.ShuffleSince = 0;
            Do(run, place, player, next, nextTile, nextWith);
            return;
        }
        if (waiting)
        {
            if (run.WaitSince == 0)
                run.WaitSince = tick;
            if (tick - run.WaitSince < FallWait)
            {
                run.Dirty = true;
                return;
            }
        }
        NextStation(run);
    }

    /// <summary>Where a job comes in the order things are done at one stop. (Filling the can comes when watering would.)</summary>
    private static int Order(Job job) => job == Job.Refill ? (int)Job.Water : (int)job;

    private static bool IsRaised(Item seed, GameLocation place) =>
        Crop.TryGetData(Crop.ResolveSeedId(seed.ItemId, place), out CropData? data) && data.IsRaised;

    private static void NextStation(Run run)
    {
        run.ShuffleSince = 0;
        run.SettleSince = 0;
        run.Settled = false;
        run.StationIndex++;
        run.StuckAtStation = 0;
        run.WaitSince = 0;
        run.Path.Clear();
    }

    /// <summary>Whether there's still time to step toward the middle of a tile before working anyway.</summary>
    private static bool Settling(Run run, int tick)
    {
        if (run.SettleSince == 0)
            run.SettleSince = tick;
        return tick - run.SettleSince < SettleTicks;
    }

    /// <summary>Which way to face to swing a tool at a tile: for the scythe, the way that takes nothing along it shouldn't.</summary>
    private int FacingFor(Run run, Farmer player, Point tile, Item? with)
    {
        Point from = player.TilePoint;
        if (with is MeleeWeapon scythe && ScytheFacing(run, player, getConfig().Farming, scythe, from, tile) is var facing and >= 0)
            return facing;
        return Walk.Facing(from.X, from.Y, tile.X, tile.Y);
    }

    /// <summary>Press the button for a job, and note what to look for afterwards.</summary>
    private void Do(Run run, GameLocation place, Farmer player, Job job, Point tile, Item? with)
    {
        if (with is not null ? !TakeInHand(run, player, with, HandUse.Work) : job is Job.Collect or Job.Hay && !FreeHand(run, player))
            return;

        Log?.Invoke($"{job} at {tile} from {player.TilePoint} with the {with?.Name ?? "hand"}");
        run.LastJob = job;
        run.LastTile = tile;
        run.LastThing = null;
        run.LastRipe.Clear();
        run.Touched.Add(tile);
        run.ActedThisRound++;
        run.Dirty = true;
        switch (job)
        {
            case Job.Pick:
            case Job.Reap:
                // (A scythe's swing takes in the tiles beside the one it's aimed at.)
                foreach (Plot plot in run.Scanner.Plots.Values)
                {
                    if (plot.Ripe && FieldPlan.Steps(plot.Tile.X, plot.Tile.Y, tile.X, tile.Y) <= (job == Job.Reap ? 1 : 0))
                        run.LastRipe.Add(plot.Tile);
                }
                if (job == Job.Pick)
                    MineActions.Check(player, tile);
                else
                {
                    run.Hands.Used(with!);
                    MineActions.Swing(player, tile, facing: FacingFor(run, player, tile, with));
                }
                break;

            case Job.Clear:
                if (run.Scanner.Obstacles.TryGetValue(tile, out Obstacle? obstacle))
                {
                    run.LastThing = obstacle.Thing;
                    run.LastHealth = obstacle.Health?.Invoke() ?? 0f;
                }
                run.Hands.Used(with!);
                MineActions.Swing(player, tile, facing: FacingFor(run, player, tile, with));
                break;

            case Job.Collect:
            case Job.Hay:
            case Job.Feed:
                run.LastThing = run.Scanner.Finds.GetValueOrDefault(tile);
                run.LastHealth = CountHeld(player, "(O)178");
                MineActions.Check(player, tile);
                break;

            case Job.Dig:
            case Job.ClearDead:
            case Job.Hoe:
                run.Hands.Used(with!);
                MineActions.Swing(player, tile, facing: FacingFor(run, player, tile, with));
                break;

            case Job.Water:
                run.LastWater = ((WateringCan)with!).WaterLeft;
                run.Hands.Used(with!);
                MineActions.Swing(player, tile);
                break;

            case Job.Place:
                run.LastThing = with!.QualifiedItemId;
                player.Halt();
                Utility.tryToPlaceItem(place, (StardewValley.Object)with, tile.X * 64 + 32, tile.Y * 64 + 32);
                break;

            case Job.Fertilize:
            case Job.Plant:
                player.Halt();
                Utility.tryToPlaceItem(place, (StardewValley.Object)with!, tile.X * 64 + 32, tile.Y * 64 + 32);
                break;
        }
    }

    /// <summary>The first free tick after doing something: did it work?</summary>
    private void CheckLast(Run run, Farmer player)
    {
        Job job = run.LastJob;
        if (job == Job.None)
            return;
        run.LastJob = Job.None;
        FarmScanner scan = run.Scanner;
        Point tile = run.LastTile;
        scan.Plots.TryGetValue(tile, out Plot? plot);
        Tally t = run.Tally;
        bool worked;
        switch (job)
        {
            case Job.Pick:
            case Job.Reap:
                int picked = 0;
                foreach (Point ripe in run.LastRipe)
                {
                    if (!scan.Plots.TryGetValue(ripe, out Plot? was) || !was.Ripe)
                        picked++;
                }
                t.Harvested += picked;
                worked = plot is null || !plot.Ripe;
                break;

            case Job.Collect:
                var collected = (Find)run.LastThing!;
                worked = !scan.Finds.TryGetValue(tile, out Find? still) || !ReferenceEquals(still.Thing, collected.Thing) || still.Kind != collected.Kind;
                if (!worked)
                    break;
                if (collected.Kind == FindKind.Machine)
                    t.Emptied++;
                else if (collected.Kind == FindKind.Lying)
                    t.Gathered++;
                else
                    t.Shaken++;
                break;

            case Job.Hay:
                worked = CountHeld(player, "(O)178") > run.LastHealth;
                break;

            case Job.Feed:
                worked = !scan.Finds.ContainsKey(tile);
                if (worked)
                    t.Fed++;
                break;

            case Job.Dig:
                worked = !scan.Finds.ContainsKey(tile);
                if (worked)
                {
                    t.Dug++;
                    FarmScanner.MarkHole(run.Place!, tile);
                    run.Dirty = true;
                }
                break;

            case Job.Place:
                worked = run.Place!.objects.TryGetValue(new Vector2(tile.X, tile.Y), out StardewValley.Object? stands) && stands.QualifiedItemId == run.LastThing as string;
                if (worked)
                {
                    run.PutDown.Add(tile);
                    if (stands!.IsSprinkler())
                        t.Sprinklers++;
                    else
                        t.Scarecrows++;
                }
                break;

            case Job.ClearDead:
                worked = plot is null || !plot.HasCrop;
                break;

            case Job.Clear:
                if (!scan.Obstacles.TryGetValue(tile, out Obstacle? obstacle) || !ReferenceEquals(obstacle.Thing, run.LastThing))
                {
                    t.Cleared++;
                    worked = true;
                }
                else
                {
                    // Still there: a tree takes many swings, and comes down before its stump goes.
                    float health = obstacle.Health?.Invoke() ?? run.LastHealth;
                    worked = obstacle.Falling || health != run.LastHealth;
                }
                break;

            case Job.Hoe:
                worked = plot is not null;
                if (worked)
                    t.Tilled++;
                break;

            case Job.Fertilize:
                worked = plot is not null && plot.Dirt.HasFertilizer();
                if (worked)
                    t.Fertilized++;
                break;

            case Job.Plant:
                worked = plot is not null && plot.HasCrop;
                if (worked)
                    t.Planted++;
                break;

            case Job.Water:
                worked = plot is not null && !plot.NeedsWater;
                if (worked)
                    t.Watered++;
                break;

            case Job.Refill:
                worked = ToolOf(player, FarmTool.Can) is WateringCan can && can.WaterLeft > run.LastWater;
                if (worked)
                {
                    t.Refills++;
                    run.Refilling = false;
                    run.Path.Clear();
                }
                break;

            default:
                worked = true;
                break;
        }

        var key = (tile, job);
        if (worked)
        {
            run.Tried.Remove(key);
            return;
        }
        int tried = run.Tried.GetValueOrDefault(key) + 1;
        run.Tried[key] = tried;
        Log?.Invoke($"{job} at {tile} came to nothing (try {tried})");
        if (tried < Tries)
            return;
        run.Failed.Add(key);
        t.GaveUp++;
        if (job == Job.Refill)
        {
            run.Refilling = false;
            run.NoWater = true;
            run.Path.Clear();
            Note(run, "the watering can couldn't be filled: the rest wasn't watered");
        }
    }

    /*********
    ** Fetching what was dropped
    *********/
    /// <summary>
    /// Walk to the nearest thing lying on the ground near where a job was done, and stand there until it's
    /// picked up. Returns false when there's nothing (more) to fetch.
    /// </summary>
    /// <param name="within">Only what's this close, in tiles of walking (and clearing) from where the farmer stands.</param>
    private bool Fetch(Run run, Farmer player, int tick, float within = float.PositiveInfinity)
    {
        Point at = player.TilePoint;
        Point? target = null;
        Point stand = default;
        float best = float.PositiveInfinity;
        foreach (Vector2 drop in run.Scanner.Drops)
        {
            var tile = new Point((int)(drop.X / 64f), (int)(drop.Y / 64f));
            if (run.DropsLeft.Contains(tile))
                continue;
            bool near = false;
            foreach (Point touched in run.Touched)
            {
                if (FieldPlan.Steps(touched.X, touched.Y, tile.X, tile.Y) <= DropReach)
                {
                    near = true;
                    break;
                }
            }
            if (!near)
                continue;
            // Stand on it, or (it may have landed on something) next to it: it jumps the last tile by itself.
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = tile.X + dx, y = tile.Y + dy;
                    if (!run.Scanner.Grid.IsOpen(x, y) || !run.Route.CanReach(x, y))
                        continue;
                    float cost = run.Route.CostTo(x, y) + (dx == 0 && dy == 0 ? 0f : 0.75f);
                    if (cost < best && cost <= within)
                    {
                        best = cost;
                        target = tile;
                        stand = new Point(x, y);
                    }
                }
            }
        }
        if (target is not Point goal)
        {
            run.Fetching = null;
            return false;
        }
        if (run.Fetching != goal)
        {
            Log?.Invoke($"fetching what's lying at {goal}, from {stand}");
            run.Fetching = goal;
            run.FetchSince = 0;
            run.Path.Clear();
            run.StuckAtStation = 0;
        }
        run.Dirty = true;
        if (at != stand)
        {
            run.FetchSince = 0;
            WalkTo(run, player, stand.X, stand.Y, tick, () =>
            {
                Log?.Invoke($"couldn't get to what's lying at {goal}");
                run.DropsLeft.Add(goal);
            });
            return true;
        }
        // In reach of it. (It jumps into the backpack by itself; if it hasn't after a while, it won't.)
        Idle(run);
        if (run.FetchSince == 0)
            run.FetchSince = tick;
        else if (tick - run.FetchSince > DropWait)
        {
            Log?.Invoke($"what's lying at {goal} isn't coming");
            run.DropsLeft.Add(goal);
        }
        return true;
    }

    /*********
    ** Water
    *********/
    /// <summary>The can is empty: find the nearest water that can be walked up to. False if there's none.</summary>
    /// <param name="justInCase">Nothing here is waiting for it: it's for a place still to come.</param>
    private bool BeginRefill(Run run, GameLocation place, bool justInCase = false)
    {
        float best = float.PositiveInfinity;
        foreach (Point water in run.Scanner.Water(place))
        {
            for (int d = 0; d < 4; d++)
            {
                int x = water.X + (d == 1 ? 1 : d == 3 ? -1 : 0), y = water.Y + (d == 0 ? -1 : d == 2 ? 1 : 0);
                if (!run.Scanner.Grid.IsOpen(x, y) || !run.Route.CanReach(x, y))
                    continue;
                float cost = run.Route.CostTo(x, y);
                if (cost < best)
                {
                    best = cost;
                    run.RefillStand = new Point(x, y);
                    run.RefillAt = water;
                }
            }
        }
        if (float.IsInfinity(best))
        {
            if (justInCase)
                return false;
            run.NoWater = true;
            Note(run, "no water in reach to fill the can: the rest wasn't watered");
            Log?.Invoke("no water in reach");
            return false;
        }
        run.Refilling = true;
        run.Path.Clear();
        Log?.Invoke($"{(justInCase ? "filling the can for a place with no water" : "the can is empty")}: to the water at {run.RefillAt}, standing at {run.RefillStand} ({best:0} tiles away)");
        return true;
    }

    private void Refill(Run run, Farmer player, int tick)
    {
        Point at = player.TilePoint;
        if (at != run.RefillStand)
        {
            WalkTo(run, player, run.RefillStand.X, run.RefillStand.Y, tick, () =>
            {
                run.Refilling = false;
                run.NoWater = true;
                Note(run, "the water couldn't be got to: the rest wasn't watered");
            });
            return;
        }
        Idle(run);
        if (!MineActions.CanAct(player) || ToolOf(player, FarmTool.Can) is not WateringCan can)
            return;
        if (!TakeInHand(run, player, can, HandUse.Work))
            return;
        run.LastJob = Job.Refill;
        run.LastTile = run.RefillAt;
        run.LastWater = can.WaterLeft;
        run.Hands.Used(can);
        run.Dirty = true;
        MineActions.Swing(player, run.RefillAt);
    }

    /*********
    ** Walking, hands and food
    *********/
    /// <summary>Walk toward a tile. <paramref name="cantGetThere"/> runs when there's no way, or the way keeps being blocked.</summary>
    private void WalkTo(Run run, Farmer player, int x, int y, int tick, Action cantGetThere)
    {
        if (run.Path.Count == 0 || run.Path[^1] != (x, y))
        {
            run.PathIndex = 0;
            if (run.Scanner.Grid.IsClosed(x, y) || !run.Route.PathTo(x, y, run.Path))
            {
                run.Path.Clear();
                Idle(run);
                cantGetThere();
                return;
            }
        }
        Box me = MonsterTracker.ToBox(player.GetBoundingBox());
        int last = LastOpen(run);
        (int X, int Y) keys = Walk.Follow(me, run.Path, ref run.PathIndex, last, run.Solid, out bool offRoute);
        if (offRoute)
        {
            run.Path.Clear();
            run.Dirty = true;
            Idle(run);
            return;
        }
        if (run.PathIndex >= last && last < run.Path.Count - 1)
        {
            // In front of something on the way that's being cleared anyway: step to the middle of the tile,
            // clear it, then go on.
            run.StuckSince = 0;
            if (keys != (0, 0) && Settling(run, tick))
            {
                run.Input.MoveX = keys.X;
                run.Input.MoveY = keys.Y;
                return;
            }
            Idle(run);
            run.SettleSince = 0;
            ClearOnTheWay(run, player, run.Path[last + 1]);
            return;
        }

        run.Input.MoveX = keys.X;
        run.Input.MoveY = keys.Y;
        if (keys == (0, 0))
        {
            run.StuckSince = 0;
            return;
        }
        if (run.StuckSince == 0 || Vector2.Distance(player.Position, run.StuckFrom) > 6f)
        {
            run.StuckSince = tick;
            run.StuckFrom = player.Position;
            return;
        }
        if (tick - run.StuckSince < StuckTicks)
            return;

        // Walking into something the map didn't show. Keep off the tile ahead for a while and plan again.
        run.Tally.Stuck++;
        Point at = player.TilePoint;
        Log?.Invoke($"stuck at {at} holding {keys}");
        run.Scanner.Avoid(new Point(at.X + keys.X, at.Y + keys.Y), tick + 300);
        if (keys.X != 0 && keys.Y != 0)
        {
            run.Scanner.Avoid(new Point(at.X + keys.X, at.Y), tick + 300);
            run.Scanner.Avoid(new Point(at.X, at.Y + keys.Y), tick + 300);
        }
        run.StuckSince = 0;
        run.Path.Clear();
        run.Dirty = true;
        if (++run.StuckAtStation >= 4)
        {
            Idle(run);
            cantGetThere();
        }
    }

    /// <summary>The last tile of the walk that can be stepped on before something on it needs clearing.</summary>
    private static int LastOpen(Run run)
    {
        for (int i = Math.Max(1, run.PathIndex + 1); i < run.Path.Count; i++)
        {
            if (!run.Scanner.Grid.IsOpen(run.Path[i].X, run.Path[i].Y))
                return i - 1;
        }
        return run.Path.Count - 1;
    }

    /// <summary>Clear the thing on the next tile of the walk (it's in a field being cleared, so it was going anyway).</summary>
    private void ClearOnTheWay(Run run, Farmer player, (int X, int Y) next)
    {
        var tile = new Point(next.X, next.Y);
        MineGrid grid = run.Scanner.Grid;
        if (run.Scanner.Gates.Contains(tile))
        {
            if (!MineActions.CanAct(player))
                return;
            Log?.Invoke($"opening the gate at {tile} from {player.TilePoint}");
            // (One that won't move is a fence like the rest of it.)
            if (!run.Gates.Open(run.Place!, player, tile))
            {
                run.Scanner.Avoid(tile, int.MaxValue);
                run.Path.Clear();
            }
            run.Dirty = true;
            return;
        }
        // Gone, given up on, or not what the way was planned through: plan the way again.
        if (run.Leaving is not null || grid.IsOpen(tile.X, tile.Y) || grid.IsClosed(tile.X, tile.Y)
            || !run.Scanner.Obstacles.TryGetValue(tile, out Obstacle? obstacle))
        {
            run.Path.Clear();
            run.Dirty = true;
            return;
        }
        if (obstacle.Falling)
        {
            run.Dirty = true;   // a tree coming down: wait for it
            return;
        }
        if (!MineActions.CanAct(player))
            return;
        if (Breaker(player, obstacle) is not { } breaker || run.Failed.Contains((tile, Job.Clear)))
        {
            run.Path.Clear();
            run.Dirty = true;
            return;
        }
        if (breaker is MeleeWeapon scythe && ScytheFacing(run, player, getConfig().Farming, scythe, player.TilePoint, tile) < 0)
        {
            // Every swing of the scythe from here would cut past the edge too.
            breaker = obstacle.AnyTool ? OneTileTool(player) : null;
            if (breaker is null)
            {
                HoldBack(run, tile, Job.Clear);
                run.Path.Clear();
                run.Dirty = true;
                return;
            }
        }
        Log?.Invoke($"clearing the {obstacle.Name} at {tile} on the way, from {player.TilePoint}");
        Do(run, run.Place!, player, Job.Clear, tile, breaker);
    }

    /// <summary>
    /// Make the things that are being cleared anyway (in the fields being cleared, that the tools in the
    /// backpack break) something the way can go through, at the cost of clearing them, instead of walls.
    /// Not while it's on its way to stop: then nothing more is cleared.
    /// </summary>
    private void OpenForClearing(Run run, Farmer player, FarmingSettings settings)
    {
        if (run.Leaving is not null || run.Fields.Count == 0 || !(settings.Clear || run.ClearOnly is not null))
            return;
        run.Scanner.OpenForClearing(obstacle =>
        {
            bool inField = false;
            foreach (TileRect field in run.Fields)
                inField |= obstacle.Overlaps(field);
            if (!inField || run.Failed.Contains((obstacle.Tile, Job.Clear)) || Breaker(player, obstacle) is null)
                return MineGrid.Closed;
            // In tiles of walking: a weed is quickly cut; a tree takes a while to come down, and its stump after it.
            return obstacle.Thing switch
            {
                Tree { stump.Value: true } => 2f,
                Tree tree when tree.growthStage.Value >= Tree.treeStage => 3f,
                _ when obstacle.AnyTool => 0.5f,
                _ => 1f,
            };
        });
    }

    /// <summary>
    /// Take an item in hand for a purpose. Returns true once it's in hand. An item on another row of the
    /// backpack needs the toolbar turned, which <see cref="HandRules"/> has to allow.
    /// </summary>
    private bool TakeInHand(Run run, Farmer player, Item item, HandUse use)
    {
        if (ReferenceEquals(player.CurrentItem, item))
            return true;
        int tick = Game1.ticks;
        if (MineActions.OnAnotherRow(player, item) && !run.Hands.MayTurn(item, use, tick))
            return false;
        int turns = MineActions.Turns;
        bool held = MineActions.Hold(player, item, ref run.RowsTurned);
        if (MineActions.Turns != turns)
        {
            run.Hands.Turned(item, use, tick);
            run.FoodsListedAt = int.MinValue / 2;
            Log?.Invoke($"toolbar turned for the {item.Name} ({use})");
        }
        return held;
    }

    private void Eat(Run run, Farmer player, FarmingSettings settings)
    {
        int pick = DescentRules.PickFood(run.Foods, forHealth: false, forEnergy: true, settings.FoodPriceCap);
        if (pick < 0)
            return;
        Item? food = player.Items[run.Foods[pick].Slot];
        if (food is not StardewValley.Object { Edibility: > 0 })
        {
            run.FoodsListedAt = int.MinValue / 2;
            return;
        }
        if (!MineActions.CanAct(player) || !TakeInHand(run, player, food, HandUse.Meal))
            return;
        if (MineActions.EatHeld(player))
        {
            run.Hands.Used(food);
            run.Tally.FoodEaten++;
            Log?.Invoke($"ate {food.Name} at energy {player.Stamina:0}");
        }
        run.FoodsListedAt = int.MinValue / 2;
    }
}
