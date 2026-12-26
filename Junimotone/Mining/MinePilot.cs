using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Junimotone.Combat;
using Junimotone.Core;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Enchantments;
using StardewValley.Locations;
using StardewValley.Menus;
using StardewValley.Monsters;
using StardewValley.Tools;

namespace Junimotone.Mining;

/// <summary>
/// Takes the farmer down the Mines or the Skull Cavern by itself. Each tick it does the first of these
/// that applies: look after health and energy (eat, or leave), fight what's close, collect what the
/// player asked for, and get down a floor: take the ladder, or break the rock that will uncover one.
/// <para>
/// It only presses buttons. Walking is the game's own held movement keys (<see cref="PilotInput"/>);
/// everything else is in <see cref="MineActions"/>. Which way to go is worked out in
/// <see cref="MineRoute"/>, which rock hides the ladder in <see cref="LadderOdds"/>, and when to eat or
/// leave in <see cref="DescentRules"/>. Fighting is the combat assist's, unchanged: the pilot only takes
/// the weapon out and walks up to the monster.
/// </para>
/// </summary>
internal sealed class MinePilot
{
    /*********
    ** Tuning
    *********/
    /// <summary>After arriving on a floor, wait this long before doing anything (ticks).</summary>
    private const int SettleTicks = 20;

    /// <summary>After the player touches the movement keys, leave everything to them for this long (ticks).</summary>
    private const int YieldTicks = 60;

    /// <summary>How often the floor is read again (ticks).</summary>
    private const int ScanEvery = 6;

    /// <summary>A monster this close (pixels between hitboxes' centres) is dealt with before anything else.</summary>
    private const float FightRange = 3f * 64f;

    /// <summary>With a clear walk to the way down, only a monster this close is worth stopping for.</summary>
    private const float CloseRange = 1.5f * 64f;

    /// <summary>Once fighting a monster, keep at it until it's this much further off than the range that started it.</summary>
    private const float DropMargin = 2f * 64f;

    /// <summary>A question from the game counts as the answer to the pilot's button press for this long after it (ticks).</summary>
    private const int AnswerWithin = 180;

    /// <summary>At the end of a walk to something on the ground, wait this long for it to be picked up (ticks).</summary>
    private const int PickupWait = 45;

    /// <summary>The gap to leave between you and a monster being fought, in pixels.</summary>
    private const float FightGap = 16f;

    /// <summary>Fighting one monster this long without hurting it means it can't be hurt: pass it over (ticks).</summary>
    /// <summary>On one tile this long with no fight on, half of it spent swinging the weapon: the swings are what's keeping it there.</summary>
    private const int PinnedTicks = 150;

    /// <summary>How long (2 seconds) the weapon is left alone for a meal that's due, so a run of swings can't keep it waiting.</summary>
    private const int MealHoldTicks = 120;

    /// <summary>How long the weapon is then left alone so the walk can go on.</summary>
    private const int HoldFireTicks = 150;

    /// <summary>Needing a second meal with a monster close by inside this long (20 seconds) means food isn't keeping up.</summary>
    private const int OverwhelmedTicks = 1200;

    /// <summary>On the way out, health under this share of the most is the only reason to stop and eat beside a monster.</summary>
    private const int DirePercent = 15;

    /// <summary>A monster this close (pixels, centre to centre) is dealt with before a meal.</summary>
    private const float ThreatRange = 4f * 64f;

    /// <summary>A monster this many steps away (tiles) is one that's near, whichever side of a wall it's on.</summary>
    private const float NearWalk = 6f;

    private const int FoeTimeout = 240;

    /// <summary>Getting this much nearer (pixels) to the monster being fought counts as the fight getting somewhere.</summary>
    private const float ApproachStep = 32f;

    /// <summary>Standing in front of a monster with nowhere better to stand and nothing swung for this long: it can't be got at from here.</summary>
    private const int IdleFightTicks = 45;

    /// <summary>How long a monster that couldn't be got at is left alone.</summary>
    private const int IdleSkipTicks = 300;

    /// <summary>How long a monster that couldn't be hurt, or a goal that couldn't be reached, is passed over (ticks).</summary>
    private const int SkipTicks = 900;

    /// <summary>How many times a monster is gone after in vain before it's only fought if it comes.</summary>
    private const int VainTries = 2;

    /// <summary>A goal that sees no walking and no swinging for this long can't be done (ticks).</summary>
    private const int GoalTimeout = 300;

    /// <summary>Holding movement keys this long without moving means the way is blocked (ticks).</summary>
    private const int StuckTicks = 40;

    /// <summary>Health a fall down a hole can cost, at worst (15 floors at 3 each).</summary>
    private const int WorstFall = 45;

    /// <summary>After a descent ends, keep trying this long to turn the toolbar back, if the game wouldn't let it be turned at once (ticks).</summary>
    private const int RestoreWait = 180;

    /// <summary>How many of a floor's things go into one planned trip (the nearest; the rest follow in the next).</summary>
    private const int TripStops = 20;

    /// <summary>Something on the ground this near (tiles of walking) is picked up before anything else.</summary>
    private const float AtHand = 3f;

    /// <summary>What's dropped within this of the farmer comes to them by itself (pixels; the game pulls from two tiles).</summary>
    private const float OwnReach = 160f;

    /// <summary>What going down a ladder costs on the way out, in tiles walked: the screen going dark and light again.</summary>
    private const float FloorChange = 8f;

    /// <summary>Clearing a floor: this long spent collecting with nothing collected means it isn't getting anywhere (ticks).</summary>
    private const int SweepStallTicks = 3600;

    /// <summary>How long a chest may take to hand over what's in it after the action button (ticks), and how often to press.</summary>
    private const int LootWait = 150;

    /// <summary>What spills out of a cart is in the air for a moment before it can be picked up (ticks), and may roll this far (tiles).</summary>
    private const int SpillWait = 240;
    private const float SpillReach = 10f;
    private const int LootTries = 3;

    private enum GoalKind { None, Ladder, Hole, LadderUp, Thing, Drop, Loot }

    /// <summary>What the pilot is working toward.</summary>
    private struct Goal
    {
        public GoalKind Kind;
        public Point Tile;
        public Vector2 Pixel;
        public int Since;

        /// <summary>A way down (or out) with nothing to clear on the walk to it.</summary>
        public bool OpenWay;

        /// <summary>Part of getting off this floor (a ladder, a hole, the rock that hides a ladder), not something to collect.</summary>
        public bool Down;

        /// <summary>For the trace.</summary>
        public string Why;
    }

    /// <summary>Something to get on a floor, as a stop on a trip.</summary>
    /// <param name="Stand">Where that's got from: the thing's own tile, or beside a chest.</param>
    /// <param name="Pixel">Where an item lies.</param>
    /// <param name="Thing">What's to be cleared, or null for an item, a chest or a cart.</param>
    /// <param name="Extra">How far out of the way it is, in tiles.</param>
    private readonly record struct Find(GoalKind Kind, Point Tile, Point Stand, Vector2 Pixel, Thing? Thing, float Extra)
    {
        /// <summary>Whether it's the same stop as one noted earlier. (Items roll, and those lying together are picked up together.)</summary>
        public bool Is(in Find other) => Kind == other.Kind && (Kind == GoalKind.Drop ? Together(Pixel, other.Pixel) : Tile == other.Tile);
    }

    private static bool Together(Vector2 one, Vector2 other) => Vector2.DistanceSquared(one, other) < 96f * 96f;

    /// <summary>What happened on a descent, for the closing message and for testing.</summary>
    public sealed class Tally
    {
        public int StartFloor, Floor, Floors, Swings, RocksBroken, FoodEaten, Fights, Stuck, GoalsGivenUp;
        public int ShellHits, WeaponSwingsAtThings;

        /// <summary>How many times the toolbar was turned to another row of the backpack.</summary>
        public int RowTurns;

        /// <summary>Wanted things collected: nodes and barrels broken, things picked up from where they grew.</summary>
        public int Collected;

        /// <summary>Wanted things still standing, and within reach, on floors that were left by a ladder or a hole.</summary>
        public int LeftBehind;

        /// <summary>Wanted things on those floors that couldn't be got to, or were given up on.</summary>
        public int OutOfReach;
        public int LadderCallsRight, LadderCallsWrong;
        public string Ended = "";
        public bool ByPlayer;

        /// <summary>Reward chests opened, coal carts emptied, and chests left shut because the backpack had no room.</summary>
        public int ChestsOpened, CartsEmptied, ChestsLeft;

        /// <summary>Why it left the mine, if it did or was about to; and for one with an order, whether there's enough, or no more floors for it.</summary>
        public LeaveReason Left;
        public bool Enough, Arrived;
    }

    /// <summary>One screen's descent.</summary>
    private sealed class Run
    {
        public bool Active;

        /// <summary>What it was sent for by an errand, if it was. The errand does the talking then.</summary>
        public MineOrder? Order;
        public bool Quiet;

        public readonly PilotInput Input = new();
        public readonly MineScanner Scanner = new();
        public readonly MineRoute Route = new();
        public readonly List<(int X, int Y)> Path = new();
        public readonly List<bool> PathWork = new();
        public int PathIndex;
        public Goal Goal;
        public MineShaft? Floor;
        public int FloorTick;
        public bool Leaving;
        public LeaveReason Why;

        /// <summary>Getting out because of health, not because the day's work is done.</summary>
        public bool Fleeing => Leaving && Why is LeaveReason.LowHealth or LeaveReason.Overwhelmed;
        public int YieldUntil;
        public int LastScan = int.MinValue / 2;
        public bool Dirty;
        /// <summary>
        /// The last tick this floor offered some way on: a ladder, a hole or a rock plan in hand, or (where every
        /// monster must die first) a monster gone or being worn down. Things to collect don't count.
        /// </summary>
        public int HopeTick;

        /// <summary>Whether the last look for a way down on this floor found one.</summary>
        public bool DownKnown;

        /// <summary>At the last look round, there was a ladder (or a hole to jump down) that can be got to.</summary>
        public bool DownInReach;

        /// <summary>How many monsters were on the floor last tick.</summary>
        public int Enemies;
        public int RowsTurned;

        /// <summary><see cref="MineActions.Turns"/> when this descent began.</summary>
        public int TurnsAtStart;

        /// <summary>The descent is over but the toolbar isn't back on its row yet: keep trying until this tick (0 = nothing to do).</summary>
        public int RestoreUntil;

        /// <summary>Who may turn the toolbar to another row, and when.</summary>
        public readonly HandRules Hands = new();

        /// <summary>This descent clears each floor before going down (the setting, read every tick).</summary>
        public bool Clearing;

        /// <summary>The player has been told that the backpack has no empty slot.</summary>
        public bool FullSaid;

        /// <summary>What's still to be got on this floor, in the order planned.</summary>
        public readonly List<Find> Trip = new();

        /// <summary>Everything that was known about when that trip was planned.</summary>
        public readonly List<Find> TripKnown = new();

        /// <summary>The items that lay on the ground when the goal was picked.</summary>
        public readonly List<Vector2> DropsAtPick = new();

        /// <summary>Clearing: things given up on, left for the rest of the floor.</summary>
        public readonly HashSet<Point> SweepSkip = new();

        /// <summary>Clearing: ticks spent collecting on this floor since something was last collected.</summary>
        public int SweepIdle;

        /// <summary>Clearing: this floor is done with (cleared, or not getting anywhere).</summary>
        public bool SweepOver;

        /// <summary>How many things lay on the ground at the last look.</summary>
        public int DropsSeen;

        /// <summary>What's left on this floor has been counted (once, when the way down is used).</summary>
        public bool LeftCounted;

        /// <summary>The chest or cart that was pressed last, when, and how often; and the ones on this floor given up on.</summary>
        public Loot? LootPressed;
        public int LootPressedAt, LootPresses;
        public readonly HashSet<Point> LootSkip = new();

        /// <summary>This is the last floor, and only what's to be opened on it is still being done.</summary>
        public bool LastFloor;

        /// <summary>When something on this floor was last opened (0 = not yet).</summary>
        public int LootedAt;

        /// <summary>Distances from one stop of a clearing trip to the others.</summary>
        public readonly MineRoute Hop = new();

        /// <summary>The thing being swung at is one the player asked to have collected.</summary>
        public bool SwingWanted;
        /// <summary>The tick the pilot last used a hole or the ladder up, which the game answers with a question (0 = hasn't).</summary>
        public int AskedTick;

        /// <summary>The question has been answered and its box is closing.</summary>
        public bool Answered;
        public int MessageSince;
        public Vector2 StuckFrom;
        public int StuckSince;
        public bool Fighting;
        public Monster? Foe;
        public int FoeSince;
        public int FoeHealth;
        public bool FoeHurt;

        /// <summary>The nearest the player has got to the monster being fought, in pixels.</summary>
        public float FoeNearest;
        public int FoeIdle;
        public readonly Dictionary<Monster, int> SkipFoe = new();
        /// <summary>How many times a monster has been gone after in vain on this floor.</summary>
        public readonly Dictionary<Monster, int> InVain = new();
        public readonly List<Food> Foods = new();
        public int FoodsListedAt = int.MinValue / 2;

        /// <summary>When the last meal eaten with a monster close by began (0 = none yet).</summary>
        public int LastHardMeal;

        /// <summary>The tile the player is on, since when, and how many of those ticks went on weapon swings.</summary>
        public Point StandTile;
        public int StandSince;
        public int StandSwinging;

        /// <summary>No weapon swings until this tick: they were pinning the player to one tile.</summary>
        public int HoldFireUntil;

        /// <summary>Since when a meal has been due with the hands not yet free for it (0 = none is).</summary>
        public int MealDueSince;

        /// <summary>Health last tick, and the most one hit has taken on this descent.</summary>
        public int LastHealth;
        public int WorstHit;
        public float SwingTicks = 28f;
        public int SwingStarted;

        /// <summary>The swing in progress is the weapon's, at a barrel or a weed.</summary>
        public bool WeaponSwung;
        public Point SwingTile;
        public bool SwingWasLast;
        public bool SwingSaidLadder;
        public bool SwingCounts;
        public Tally Tally = new();

        /// <summary>The last tick the farmer got somewhere or did something toward the goal.</summary>
        public int ProgressTick;

        /// <summary>The tick the farmer got to the end of the walk and found nothing to do there (0 = hasn't).</summary>
        public int ArrivedTick;

        /// <summary>Distances from the way down, to judge how far out of the way something is.</summary>
        public readonly MineRoute Back = new();

        /// <summary>Items on the ground that weren't picked up when walked to, with the tick they may be tried again.</summary>
        public readonly List<(Vector2 At, int Until)> SkipDrops = new();

        /// <summary>Whether a tile can't be walked on, for <see cref="Walk"/>.</summary>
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
    private readonly List<RockOption> rockOptions = new();
    private readonly List<Thing> rockThings = new();
    private bool loggedError;

    public MinePilot(Func<ModConfig> getConfig, IMonitor monitor)
    {
        this.getConfig = getConfig;
        this.monitor = monitor;
        Instance = this;
    }

    /// <summary>Set by test tools to hear what the pilot decides, one line each. Unset in normal play.</summary>
    internal static Action<string>? Log { get; set; }

    /// <summary>The pilot, for the config and for test tools.</summary>
    public static MinePilot? Instance { get; private set; }

    /// <summary>Whether a descent is running on this screen.</summary>
    public static bool ActiveHere => Instance is not null && Instance.runs.Value.Active;

    /// <summary>
    /// Whether this screen's descent wants the weapon left alone right now (blocks are still made): it's
    /// getting out because of its health, where every swing holds the player still and standing still is what
    /// got it there; or a meal is due and a run of swings would keep it waiting; or its own swings had it pinned.
    /// </summary>
    public static bool HoldingFireHere => Instance is not null && Instance.runs.Value is { Active: true } run
        && (run.Fleeing || Game1.ticks < run.HoldFireUntil || (run.MealDueSince != 0 && Game1.ticks - run.MealDueSince < MealHoldTicks));

    /// <summary>What has happened on this screen's descent (the last one, if none is running).</summary>
    public Tally Report => runs.Value.Tally;

    /*********
    ** Starting and stopping
    *********/
    /// <summary>Start or stop a descent on this screen (the key and the menu button).</summary>
    public void Toggle()
    {
        if (runs.Value.Active)
            Finish(runs.Value, "Mine descent stopped", byPlayer: true);
        else
            Start();
    }

    /// <summary>Start a descent here. Returns false, with a message on screen, if it can't.</summary>
    public bool Start()
    {
        Run run = runs.Value;
        if (run.Active)
            return true;
        if (!Context.IsWorldReady)
            return false;

        Farmer player = Game1.player;
        if (Game1.currentLocation is not MineShaft mine)
            return Refuse("Go into the Mines or the Skull Cavern first");
        // (On the last floor there may still be its chest to open.)
        if (!mine.shouldCreateLadderOnThisLevel() && !(getConfig().Mining.OpenChests && MineScanner.HasChest(mine)))
            return Refuse("There's nothing below this floor");
        if (!PilotInput.Available || run.Input.SlotTaken)
            return Refuse("This version of the game doesn't let the mod walk for you");
        if (MineActions.FindPickaxe(player) < 0)
            return Refuse("You need a pickaxe in your backpack");

        Begin(run, mine, null);
        int weaponSlot = MineActions.FindWeapon(player);
        string weapon = weaponSlot < 0 ? " (no weapon in your backpack: it can't fight)" : "";
        Say($"Mine descent started{(run.Clearing ? ", clearing each floor" : "")}{weapon}. {Key()} stops it");
        // Only the row in front can be held: with the two on different rows the toolbar has to be turned
        // every time it goes from rock to monster and back.
        if (weaponSlot >= 0 && weaponSlot / 12 != MineActions.FindPickaxe(player) / 12)
            Game1.addHUDMessage(new HUDMessage("Tip: with the pickaxe and the weapon on the same row of the backpack it works faster") { noIcon = true });
        return true;
    }

    /// <summary>Start a descent for an errand: for one thing, until there's enough of it. Says nothing itself; <see cref="Report"/> has what came of it.</summary>
    public bool Start(MineOrder order)
    {
        Run run = runs.Value;
        if (run.Active || !Context.IsWorldReady || Game1.currentLocation is not MineShaft mine || !PilotInput.Available || run.Input.SlotTaken)
            return false;
        Begin(run, mine, order);
        return true;
    }

    /// <summary>
    /// Take the farmer out of the mines from the floor they're on, for the way-home safeguard or an errand: to
    /// the ladder up, fighting off and eating as on any descent, and out by it. Works with a descent running or
    /// without, and without a pickaxe if the way is clear.
    /// </summary>
    public bool Leave(LeaveReason why = LeaveReason.Home)
    {
        Run run = runs.Value;
        if (!Context.IsWorldReady || Game1.currentLocation is not MineShaft mine || !PilotInput.Available)
            return false;
        if (!run.Active)
        {
            if (run.Input.SlotTaken)
                return false;
            Begin(run, mine, null);
            run.Quiet = why == LeaveReason.Errand;
        }
        if (!run.Leaving)
        {
            run.Leaving = true;
            run.Why = why;
            run.Goal = default;
            run.Path.Clear();
        }
        return true;
    }

    /// <summary>Whether the player ended this screen's last descent themselves.</summary>
    public bool EndedByPlayer => runs.Value.Tally.ByPlayer;

    private readonly PerScreen<(MineScanner Scanner, MineRoute Route)> wayOut = new(() => (new MineScanner(), new MineRoute()));

    /// <summary>How far the ladder up is on the floor the farmer is on, in tiles of walking, what has to be broken on the way included; infinity if there's no way to it.</summary>
    public float TilesToLadderUp(MineShaft mine, Farmer player)
    {
        (MineScanner scanner, MineRoute route) = wayOut.Value;
        scanner.Scan(mine, player, getConfig().Mining, null, Pickaxe(player), swingCost: 3f, Game1.ticks);
        Point at = player.TilePoint;
        route.Build(scanner.Grid, at.X, at.Y);
        if (scanner.LadderUp is not Point up)
            return float.PositiveInfinity;
        int x, y;
        if (!route.BestSide(up.X, up.Y, false, out x, out y))
        {
            // (Large boulders are broken when there's no other way.)
            if (!scanner.OpenBoulders())
                return float.PositiveInfinity;
            route.Build(scanner.Grid, at.X, at.Y);
            if (!route.BestSide(up.X, up.Y, false, out x, out y))
                return float.PositiveInfinity;
        }
        return route.CostTo(x, y);
    }

    private void Begin(Run run, MineShaft mine, MineOrder? order)
    {
        run.Active = true;
        run.Order = order;
        run.Quiet = order is not null;
        run.Leaving = false;
        run.LastHardMeal = 0;
        run.HoldFireUntil = 0;
        run.WorstHit = 0;
        run.LastHealth = Game1.player.health;
        run.MealDueSince = 0;
        run.StandSince = Game1.ticks;
        run.StandSwinging = 0;
        run.Why = LeaveReason.None;
        run.Floor = null;
        run.Goal = default;
        run.Path.Clear();
        run.Foe = null;
        run.SkipFoe.Clear();
        run.InVain.Clear();
        run.AskedTick = 0;
        run.Answered = false;
        run.MessageSince = 0;
        run.YieldUntil = 0;
        run.HopeTick = Game1.ticks;
        run.DownKnown = run.DownInReach = false;
        // (Started again before the toolbar was back: the count carries on from the row it began on.)
        if (run.RestoreUntil == 0)
            run.RowsTurned = 0;
        run.RestoreUntil = 0;
        run.TurnsAtStart = MineActions.Turns;
        run.Hands.Reset();
        run.Clearing = SettingsFor(run, mine).EachFloor == EachFloor.ClearIt;
        run.FullSaid = false;
        ResetSweep(run);
        run.SwingStarted = 0;
        run.WeaponSwung = false;
        run.Scanner.Reset();
        run.Tally = new Tally { StartFloor = ShownFloor(mine), Floor = ShownFloor(mine) };
        run.Input.PlayerSteering = false;
        run.Input.Install();
    }

    /// <summary>The settings a descent goes by: the player's, or what an order makes of them.</summary>
    private MiningSettings SettingsFor(Run run, MineShaft mine) => run.Order is MineOrder order ? order.Settings(getConfig().Mining, mine.mineLevel) : getConfig().Mining;

    /// <summary>
    /// No room for anything it's out for: for an order, for the one thing. Otherwise there's no empty slot, and no
    /// stack that what it mines around here would go on: ten gold ore in a full backpack is room for a lot more of it.
    /// </summary>
    private static bool PackFull(Run run, MineShaft mine, Farmer player, MiningSettings settings)
    {
        if (run.Order is MineOrder order)
            return order.Sample is not null && !player.HasRoomFor(order.Sample);
        return player.isInventoryFull()
            && !MineRocks.RoomForSome(mine.mineLevel, mine.GetAdditionalDifficulty() > 0, what => MineScanner.IsWanted(what, settings), item => player.HasRoomFor(item));
    }

    /// <summary>Stop this screen's descent, if one is running.</summary>
    public void Stop(string message)
    {
        if (runs.Value.Active)
            Finish(runs.Value, message, byPlayer: true);
    }

    /// <summary>Stop every screen's descent without a word (back at the title screen).</summary>
    public void Reset()
    {
        foreach (var pair in runs.GetActiveValues())
        {
            pair.Value.Active = false;
            pair.Value.RestoreUntil = 0;
            pair.Value.Input.Remove();
        }
    }

    private bool Refuse(string message)
    {
        Game1.addHUDMessage(new HUDMessage(message) { noIcon = true });
        return false;
    }

    private void Finish(Run run, string message, bool byPlayer = false)
    {
        run.Active = false;
        // (Esc takes the keys away; a menu that opens by itself doesn't.)
        run.Tally.ByPlayer = byPlayer || !run.Input.Installed;
        run.Input.Remove();
        // The toolbar goes back to the row it started on: now, or as soon as the game lets it be turned
        // (it won't in the middle of a swing).
        run.RestoreUntil = Context.IsWorldReady && !MineActions.RestoreRows(Game1.player, ref run.RowsTurned) ? Game1.ticks + RestoreWait : 0;
        run.Tally.Ended = message;
        Tally t = run.Tally;
        t.Left = run.Leaving ? run.Why : LeaveReason.None;
        t.RowTurns = MineActions.Turns - run.TurnsAtStart;
        string floors = t.Floors == 1 ? "1 floor" : $"{t.Floors} floors";
        string collected = run.Clearing && t.Collected > 0 ? $", {t.Collected} collected" : "";
        CountShut(run);
        var opened = new List<string>();
        if (t.ChestsOpened > 0)
            opened.Add(t.ChestsOpened == 1 ? "1 chest opened" : $"{t.ChestsOpened} chests opened");
        if (t.CartsEmptied > 0)
            opened.Add(t.CartsEmptied == 1 ? "1 coal cart emptied" : $"{t.CartsEmptied} coal carts emptied");
        if (t.ChestsLeft > 0)
            opened.Add($"{(t.ChestsLeft == 1 ? "1 chest" : $"{t.ChestsLeft} chests")} left shut: no room in your backpack");
        string loot = string.Join(", ", opened);
        if (byPlayer || t.Floors == 0)
            Say(loot.Length > 0 ? $"{message} ({loot})" : message);
        else
            Say($"{message} ({floors} down{collected}{(loot.Length > 0 ? ", " + loot : "")})");
        run.Quiet = false;
    }

    private void Say(string message)
    {
        if (runs.Value.Quiet)
        {
            Log?.Invoke($"(not said: {message})");
            return;
        }
        Game1.addHUDMessage(new HUDMessage(message) { noIcon = true });
        monitor.Log(message, LogLevel.Info);
    }

    private string Key()
    {
        var keys = getConfig().MineKey;
        return keys.IsBound ? keys.ToString() : "The Mining page";
    }

    /// <summary>The floor number the game shows (the Skull Cavern counts from 1 again).</summary>
    private static int ShownFloor(MineShaft mine) => mine.mineLevel > 120 ? mine.mineLevel - 120 : mine.mineLevel;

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
            Finish(run, "Mine descent stopped: something went wrong");
            if (!loggedError)
            {
                loggedError = true;
                monitor.Log($"The mine descent hit an error and stopped. Please report this.\n{ex}", LogLevel.Error);
            }
        }
    }

    private void Step(Run run)
    {
        Farmer player = Game1.player;
        int tick = Game1.ticks;

        // Out of the mines: either the way out was the point, or the player went somewhere else.
        if (Game1.currentLocation is not MineShaft mine)
        {
            Idle(run);
            if (!Game1.eventUp && (Game1.locationRequest is not null || Game1.fadeToBlack))
                return;
            Finish(run, run.Leaving ? $"Left the mine: {Reason(run.Why)}" : "Mine descent stopped: you left the mines");
            return;
        }

        MiningSettings settings = SettingsFor(run, mine);

        // How hard things hit down here: the rules for eating and leaving go by it.
        if (player.health < run.LastHealth)
            run.WorstHit = Math.Max(run.WorstHit, run.LastHealth - player.health);
        run.LastHealth = player.health;

        // The game's own boxes.
        if (Game1.activeClickableMenu is DialogueBox box)
        {
            Idle(run);
            if (box.isQuestion)
            {
                // Only the question the pilot's own button press brought up is answered.
                if (run.AskedTick == 0 || tick - run.AskedTick > AnswerWithin)
                {
                    Log?.Invoke($"unexpected question: {box.getCurrentString()} (asked {run.AskedTick}, now {tick})");
                    Finish(run, "Mine descent stopped: the game is asking you something");
                }
                else if (!run.Answered && MineActions.AnswerFirst(box))
                    run.Answered = true;   // the box stays up a moment longer while it closes
                return;
            }
            // A message (the one after a fall): click it away once it has been up for a moment.
            if (run.MessageSince == 0)
                run.MessageSince = tick;
            if (tick - run.MessageSince > 50 && !box.transitioning)
                box.receiveLeftClick(0, 0);
            return;
        }
        run.MessageSince = 0;
        if (run.Answered)
        {
            run.Answered = false;
            run.AskedTick = 0;
        }
        if (Game1.activeClickableMenu is not null)
        {
            Finish(run, "Mine descent stopped: a menu opened");
            return;
        }
        if (Game1.fadeToBlack || Game1.globalFade || mine.isFallingDownShaft || Game1.locationRequest is not null || Game1.eventUp || Game1.dialogueUp || Game1.IsChatting)
        {
            Idle(run);
            return;
        }

        // Esc makes the game drop the input slot, also between two floors, when it doesn't open the menu. Take that as "stop".
        if (!run.Input.Installed)
        {
            Finish(run, "Mine descent stopped");
            return;
        }

        if (!ReferenceEquals(mine, run.Floor))
            EnterFloor(run, mine, tick);
        if (tick - run.FloorTick < SettleTicks)
        {
            Idle(run);
            return;
        }

        // Is this floor still going somewhere? (What to collect doesn't come into it, unless collecting
        // it all is the point.)
        run.Clearing = settings.EachFloor == EachFloor.ClearIt;
        bool sweeping = run.Clearing && !run.SweepOver && !run.Goal.Down && run.Goal.Kind is GoalKind.Thing or GoalKind.Drop;
        int enemies = mine.EnemyCount;
        if (run.DownKnown || run.Goal.Down || sweeping || enemies < run.Enemies || tick < run.YieldUntil || run.Input.PlayerSteering)
            run.HopeTick = tick;
        run.Enemies = enemies;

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
            run.Goal = default;
            return;
        }

        // Pinned to one tile by swing after swing at something that isn't a fight (it can't be hurt, or it
        // can't be reached): leave the weapon alone for a moment and walk on.
        if (player.TilePoint != run.StandTile || run.Foe is not null)
        {
            run.StandTile = player.TilePoint;
            run.StandSince = tick;
            run.StandSwinging = 0;
        }
        else if (player.UsingTool && player.CurrentTool is MeleeWeapon)
            run.StandSwinging++;
        if (tick - run.StandSince >= PinnedTicks && run.StandSwinging * 2 >= PinnedTicks && tick >= run.HoldFireUntil)
        {
            run.HoldFireUntil = tick + HoldFireTicks;
            run.StandSince = tick;
            run.StandSwinging = 0;
            Log?.Invoke($"pinned at {player.TilePoint} by its own swings: holding fire");
        }

        // Mid-swing, eating, or otherwise held: nothing can be pressed. (What to do about health is still
        // worked out: the combat assist can swing again the tick a swing ends, so there may never be a free one.)
        bool busy = player.UsingTool || player.isEating || !player.CanMove || player.freezePause > 0;
        if (!busy)
            AfterSwing(run, mine, tick);
        // What's in hand is being swung (by the pilot or the combat assist): a turn of the toolbar made for it has done its job.
        if (player.UsingTool && player.CurrentTool is Tool inUse)
            run.Hands.Used(inUse);

        // Health, energy, the clock, the backpack.
        if (tick - run.FoodsListedAt >= 30)
        {
            MineActions.ListFood(player, run.Foods);
            run.FoodsListedAt = tick;
        }
        bool mayEat = settings.EatFood && MineActions.MayEat(player, mine);
        var limits = LimitsFor(settings, mine);
        var vitals = new Vitals(
            Health: player.health,
            MaxHealth: player.maxHealth,
            Energy: player.Stamina,
            Time: Game1.timeOfDay,
            Floor: ShownFloor(mine),
            PackFull: PackFull(run, mine, player, settings),
            FoodForHealth: mayEat && DescentRules.PickFood(run.Foods, forHealth: true, forEnergy: false, settings.FoodPriceCap) >= 0,
            FoodForEnergy: mayEat && DescentRules.PickFood(run.Foods, forHealth: false, forEnergy: true, settings.FoodPriceCap) >= 0,
            SecondsWithoutWayDown: Math.Max(0, tick - run.HopeTick) / 60,
            WorstHit: run.WorstHit);
        if (run.Leaving)
        {
            // Already on the way out: only eating still matters.
            limits.LeaveByTime = 0;
            limits.LeaveWhenFull = false;
            limits.NoWayDownSeconds = 0;
            limits.StopAtFloor = 0;
            limits.Bottom = 0;
            limits.LeaveHealthPercent = 0;
            limits.LeaveEnergy = int.MinValue;
        }
        bool mealDue = false;
        switch (DescentRules.Judge(vitals, limits, out LeaveReason reason))
        {
            case Verdict.Eat:
            {
                // Nothing can hurt you while you eat, but a monster that's on you hits again the moment the
                // meal ends, and a small meal is then worth one hit. So with one close by: see it off first,
                // and eat when it's quiet. If health is really low, eat now, and eat what restores the most.
                bool threat = ThreatClose(run, mine, player);
                int share = vitals.Health * 100 / Math.Max(1, vitals.MaxHealth);
                // (Really low: under the leaving mark, or two more hits like the worst so far would be the end.)
                bool critical = DescentRules.Dire(vitals, settings.LeaveHealthPercent) || vitals.Health <= vitals.WorstHit * 2;
                // On the way out, walking is worth more than a meal that will be knocked straight back out.
                if (threat && (run.Leaving ? share >= DirePercent : !critical))
                    break;
                if (threat && !run.Leaving && run.LastHardMeal != 0 && tick - run.LastHardMeal <= OverwhelmedTicks)
                {
                    // The last meal like this bought nothing: get out while there's health to do it.
                    run.Leaving = true;
                    run.Why = LeaveReason.Overwhelmed;
                    run.Goal = default;
                    run.Path.Clear();
                    Say($"Leaving the mine: {Reason(run.Why)}");
                    break;
                }
                // The weapon is left alone until the meal has started.
                mealDue = true;
                if (busy)
                    break;
                Idle(run);
                if (run.MealDueSince == 0)
                    run.MealDueSince = tick;
                if (Eat(run, player, settings, vitals, limits, most: threat))
                {
                    run.MealDueSince = 0;
                    if (threat)
                        run.LastHardMeal = tick;
                }
                return;
            }

            case Verdict.Leave when reason == LeaveReason.PackFull && StillToOpen(run, mine, player, settings, tick, busy):
                // (A stardrop or the Skull Key takes no room: that chest first, then out.)
                run.LastFloor = true;
                break;

            case Verdict.Leave:
                run.Leaving = true;
                run.Why = reason;
                if (reason == LeaveReason.NoWayDown)
                    Log?.Invoke($"no way down: {Picture(run, player.TilePoint)}");
                run.Goal = default;
                run.Path.Clear();
                Say($"Leaving the mine: {Reason(reason)}");
                break;

            case Verdict.Arrived when StillToOpen(run, mine, player, settings, tick, busy):
                // (The Skull Key is in a chest on the very last floor.)
                run.LastFloor = true;
                break;

            case Verdict.Arrived:
                Idle(run);
                run.Tally.Arrived = true;
                Finish(run, $"Mine descent done: floor {ShownFloor(mine)}");
                return;
        }
        if (!mealDue)
            run.MealDueSince = 0;
        else if (run.MealDueSince == 0)
            run.MealDueSince = tick;
        if (!run.FullSaid && !run.Leaving && !run.LastFloor && run.Order is null && player.isInventoryFull())
        {
            run.FullSaid = true;
            Say("Your backpack is full: from here on it collects what still stacks");
        }
        if (busy)
        {
            Idle(run);
            return;
        }

        // What it was sent for is all there.
        if (!run.Leaving && run.Order?.Enough() == true)
        {
            Idle(run);
            run.Tally.Enough = true;
            Finish(run, "Mine descent done: there's enough");
            return;
        }

        // Look at the floor.
        Pickaxe? pickaxe = Pickaxe(player);
        if (run.Dirty || tick - run.LastScan >= ScanEvery)
            Look(run, mine, player, settings, tick);
        CountOpened(run);

        // Fight what's close.
        bool mustKill = mine.mustKillAllMonstersToAdvance() && run.Scanner.Ladders.Count == 0;
        bool hunt = !run.Leaving && (settings.HuntMonsters || mustKill);
        // (Not when getting out for its health: then it keeps walking, and blocks what catches it.)
        bool noFight = run.Fleeing || tick < run.HoldFireUntil;
        if (noFight)
            run.Foe = null;
        Monster? foe = noFight ? null : PickFoe(run, mine, player, tick, hunt, run.Goal.OpenWay ? CloseRange : FightRange);
        if (foe is not null)
        {
            run.Fighting = true;
            run.ProgressTick = tick;   // time spent fighting isn't the goal's fault
            Fight(run, player, foe, tick);
            return;
        }
        if (run.Fighting)
        {
            // The walk was to the monster; the goal needs its own.
            run.Fighting = false;
            run.Path.Clear();
            run.ArrivedTick = 0;
            run.ProgressTick = tick;
        }

        // Work toward the way down (or out).
        if (!GoalStillGood(run, mine, player, tick) || (settings.PickUpItems && Dropped(run, player)))
        {
            run.DropsAtPick.Clear();
            run.DropsAtPick.AddRange(run.Scanner.Drops);
            run.Goal = PickGoal(run, mine, player, settings, tick);
            run.Path.Clear();
            run.ArrivedTick = 0;
            if (run.Goal.Kind != GoalKind.None)
                Log?.Invoke($"goal {run.Goal.Kind} {run.Goal.Tile} ({run.Goal.Why}) from {player.TilePoint}; rocks {run.Scanner.RockCount}, ladders {run.Scanner.Ladders.Count}, holes {run.Scanner.Holes.Count}, drops {run.Scanner.Drops.Count}, hp {player.health}, en {player.Stamina:0}");
        }
        if (run.Goal.Kind == GoalKind.None)
        {
            Idle(run);
            HoldWeapon(run, player, HandUse.Ready);
            if (run.Leaving)
                Finish(run, "Mine descent stopped: no way back to the ladder up");
            return;
        }
        if (run.Clearing && !run.SweepOver && !run.Goal.Down && run.Goal.Kind is GoalKind.Thing or GoalKind.Drop)
        {
            // Something picked up off the ground counts as getting somewhere, as a node broken does.
            if (run.Scanner.Drops.Count < run.DropsSeen)
                run.SweepIdle = 0;
            if (++run.SweepIdle > SweepStallTicks)
            {
                // A minute of collecting with nothing collected: call the floor done.
                run.SweepOver = true;
                run.Goal = default;
                run.Path.Clear();
                Log?.Invoke("clearing this floor isn't getting anywhere: going down");
                Idle(run);
                return;
            }
        }
        run.DropsSeen = run.Scanner.Drops.Count;
        Pursue(run, mine, player, pickaxe, tick);
    }

    private static Pickaxe? Pickaxe(Farmer player) =>
        MineActions.FindPickaxe(player) is int slot and >= 0 ? player.Items[slot] as Pickaxe : null;

    /// <summary>Read the floor as it is now, and work out the ways across it from where the farmer stands.</summary>
    private static void Look(Run run, MineShaft mine, Farmer player, MiningSettings settings, int tick)
    {
        float speed = Math.Max(1f, player.getMovementSpeed());
        float swingCost = Math.Max(1f, run.SwingTicks * speed / 64f);
        run.Scanner.Scan(mine, player, settings, run.Order, Pickaxe(player), swingCost, tick);
        Point at = player.TilePoint;
        run.Route.Build(run.Scanner.Grid, at.X, at.Y);
        if ((WayShutOff(run, mine) || (settings.OpenChests && LootShutOff(run))) && run.Scanner.OpenBoulders())
            run.Route.Build(run.Scanner.Grid, at.X, at.Y);
        run.DownInReach = InReach(run, run.Scanner.Ladders) || (CanFall(player, settings) && InReach(run, run.Scanner.Holes));
        run.LastScan = tick;
        run.Dirty = false;
        if (!PathStillGood(run))
            run.Path.Clear();
    }

    /*********
    ** Chests and coal carts
    *********/
    /// <summary>Whether the floor the descent was to stop on has something left to open (or to pick up from what was opened).</summary>
    private static bool StillToOpen(Run run, MineShaft mine, Farmer player, MiningSettings settings, int tick, bool busy)
    {
        if (!settings.OpenChests)
            return false;
        if (busy)
            return true;
        if (run.LastScan < run.FloorTick)
            Look(run, mine, player, settings, tick);
        return NearestLoot(run, settings, tick, out _).Kind != GoalKind.None
            || (run.LootedAt != 0 && settings.PickUpItems && NearestDrop(run, tick, "from what was opened", out float away).Kind != GoalKind.None && away <= SpillReach);
    }

    private static bool InReach(Run run, List<Point> ways) => ways.Exists(way => run.Route.BestSide(way.X, way.Y, false, out _, out _));

    /// <summary>
    /// Whether the way on (out, when leaving; otherwise down) can't be got to with the large boulders where they are: in a
    /// corridor no wider than one, everything behind it is out of reach.
    /// </summary>
    private static bool WayShutOff(Run run, MineShaft mine)
    {
        MineScanner scan = run.Scanner;
        if (run.Leaving)
            return scan.LadderUp is Point up && !run.Route.BestSide(up.X, up.Y, false, out _, out _);
        if (scan.Ladders.Count > 0 || scan.Holes.Count > 0)
            return !InReach(run, scan.Ladders) && !InReach(run, scan.Holes);
        // (No way down yet: then it's the rocks, one of which will uncover it.)
        return !mine.mustKillAllMonstersToAdvance() && !scan.Things.Exists(thing => thing.Kind == ThingKind.Rock && run.Route.CanReach(thing.Tile.X, thing.Tile.Y));
    }

    /// <summary>For the trace: the floor as the descent sees it from where the farmer stands.</summary>
    private static string Picture(Run run, Point at)
    {
        MineScanner scan = run.Scanner;
        var text = new System.Text.StringBuilder();
        for (int y = 0; y < scan.Grid.Height; y++)
        {
            text.Append('\n');
            for (int x = 0; x < scan.Grid.Width; x++)
            {
                var tile = new Point(x, y);
                bool reach = run.Route.CanReach(x, y);
                text.Append(tile == at ? '@' : tile == scan.LadderUp ? 'U' : scan.Ladders.Contains(tile) ? 'D' : scan.Holes.Contains(tile) ? 'H'
                    : scan.ThingAt.TryGetValue(tile, out Thing? thing) ? (reach ? char.ToLowerInvariant(thing.Kind.ToString()[0]) : thing.Kind.ToString()[0])
                    : scan.Grid.IsClosed(x, y) ? '#' : reach ? '.' : ' ');
            }
        }
        return text.ToString();
    }

    /// <summary>Whether there's a chest or a cart to open that can't be got to with the large boulders where they are.</summary>
    private static bool LootShutOff(Run run)
    {
        foreach (Loot loot in run.Scanner.Loot)
        {
            if (loot.Fits && !run.LootSkip.Contains(loot.Tile) && !run.Route.BestSide(loot.Tile.X, loot.Tile.Y, false, out _, out _))
                return true;
        }
        return false;
    }

    /// <summary>The nearest chest or cart to open, if any: room for what's in it, a way to it, not given up on.</summary>
    private static Goal NearestLoot(Run run, MiningSettings settings, int tick, out float cost)
    {
        Goal best = default;
        cost = float.PositiveInfinity;
        if (!settings.OpenChests)
            return best;
        foreach (Loot loot in run.Scanner.Loot)
        {
            if (!loot.Fits || run.LootSkip.Contains(loot.Tile) || !run.Route.BestSide(loot.Tile.X, loot.Tile.Y, false, out int x, out int y))
                continue;
            float there = run.Route.CostTo(x, y);
            if (there >= cost)
                continue;
            cost = there;
            best = new Goal { Kind = GoalKind.Loot, Tile = loot.Tile, Since = tick, Why = $"{(loot.Chest ? "chest" : "coal cart")}, {there:0.#} away" };
        }
        return best;
    }

    /// <summary>The nearest thing lying on the ground that can be got to.</summary>
    private static Goal NearestDrop(Run run, int tick, string why, out float cost)
    {
        Goal best = default;
        cost = float.PositiveInfinity;
        foreach (Vector2 at in run.Scanner.Drops)
        {
            if (Skipped(run, at, tick))
                continue;
            int x = (int)(at.X / 64f), y = (int)(at.Y / 64f);
            if (!(run.Scanner.Grid.IsOpen(x, y) && run.Route.CanReach(x, y)) && !run.Route.BestSide(x, y, false, out x, out y))
                continue;
            float there = run.Route.CostTo(x, y);
            if (there >= cost)
                continue;
            cost = there;
            best = new Goal { Kind = GoalKind.Drop, Tile = new Point((int)(at.X / 64f), (int)(at.Y / 64f)), Pixel = at, Since = tick, Why = $"{why}, {there:0.#} away" };
        }
        return best;
    }

    /// <summary>Beside a chest or a cart: press the action button, and give the lid time to come up and the game to hand over what's in it.</summary>
    private void Open(Run run, Farmer player, Pickaxe? pickaxe, int tick)
    {
        Point tile = run.Goal.Tile;
        bool pressed = run.LootPressed is Loot last && last.Tile == tile;
        if (pressed && tick - run.LootPressedAt < LootWait)
        {
            run.ProgressTick = tick;
            return;
        }
        if (pressed && run.LootPresses >= LootTries)
        {
            Log?.Invoke($"nothing comes of opening {tile}: left alone");
            run.LootSkip.Add(tile);
            run.LootPressed = null;
            run.Goal = default;
            return;
        }
        // (With something that can be put down in hand, the button means something else.)
        if (player.ActiveObject is not null)
        {
            Item? tool = MineActions.FindWeapon(player) is int slot and >= 0 ? player.Items[slot] : pickaxe;
            if (tool is not null && !TakeInHand(run, player, tool, HandUse.Work))
                return;
        }
        int index = run.Scanner.Loot.FindIndex(loot => loot.Tile == tile);
        if (index < 0)
            return;
        run.LootPresses = pressed ? run.LootPresses + 1 : 1;
        run.LootPressed = run.Scanner.Loot[index];
        run.LootPressedAt = tick;
        run.ProgressTick = tick;
        run.Dirty = true;
        Log?.Invoke($"opening the {(run.Scanner.Loot[index].Chest ? "chest" : "coal cart")} at {tile} from {player.TilePoint}");
        MineActions.Check(player, tile);
    }

    /// <summary>Count a chest or cart once the floor no longer has it down as something to open.</summary>
    private static void CountOpened(Run run)
    {
        if (run.LootPressed is not Loot pressed || run.LastScan <= run.LootPressedAt || run.Scanner.Loot.Exists(loot => loot.Tile == pressed.Tile))
            return;
        run.LootPressed = null;
        run.LootedAt = run.LastScan;
        if (pressed.Chest)
            run.Tally.ChestsOpened++;
        else
            run.Tally.CartsEmptied++;
        Collected(run);
        Log?.Invoke($"opened: {(pressed.Chest ? "chest" : "coal cart")} at {pressed.Tile}");
    }

    /// <summary>Leaving a floor: note a chest on it that stays shut for want of room.</summary>
    private static void CountShut(Run run)
    {
        foreach (Loot loot in run.Scanner.Loot)
        {
            if (loot.Chest && !loot.Fits)
                run.Tally.ChestsLeft++;
        }
        run.Scanner.Loot.Clear();
    }

    private static DescentLimits LimitsFor(MiningSettings settings, MineShaft mine) => new()
    {
        StopAtFloor = settings.StopAtFloor,
        Bottom = mine.mineLevel <= 120 ? 120 : 0,
        EatFood = settings.EatFood,
        EatHealthPercent = settings.EatHealthPercent,
        EatEnergy = settings.EatEnergy,
        LeaveHealthPercent = settings.LeaveHealthPercent,
        LeaveEnergy = settings.LeaveEnergy,
        LeaveByTime = settings.LeaveByTime,
        LeaveWhenFull = settings.LeaveWhenFull,
    };

    public static string Reason(LeaveReason reason) => reason switch
    {
        LeaveReason.LowHealth => "health is low and there's nothing to eat",
        LeaveReason.NoEnergy => "energy is low and there's nothing to eat",
        LeaveReason.Late => "it's getting late",
        LeaveReason.PackFull => "the backpack is full",
        LeaveReason.NoWayDown => "no way down from this floor",
        LeaveReason.Overwhelmed => "monsters are hurting you faster than food can mend",
        LeaveReason.Home => "it's time to go home",
        LeaveReason.Errand => "the errand goes on",
        _ => "time to go",
    };

    /// <summary>Hold no movement keys (the pilot stays in the game's input slot, to notice the player steering).</summary>
    private static void Idle(Run run)
    {
        run.Input.MoveX = 0;
        run.Input.MoveY = 0;
        run.StuckSince = 0;
    }

    private void EnterFloor(Run run, MineShaft mine, int tick)
    {
        if (run.Floor is not null)
            run.Tally.Floors += Math.Max(1, mine.mineLevel - run.Floor.mineLevel);
        CountShut(run);
        run.LootPressed = null;
        run.LootSkip.Clear();
        run.LastFloor = false;
        run.LootedAt = 0;
        run.Floor = mine;
        run.FloorTick = tick;
        run.Tally.Floor = ShownFloor(mine);
        run.Scanner.Reset();
        run.Goal = default;
        run.Path.Clear();
        run.Foe = null;
        run.Fighting = false;
        run.SkipFoe.Clear();
        run.InVain.Clear();
        run.SkipDrops.Clear();
        ResetSweep(run);
        run.HopeTick = tick;
        run.DownKnown = run.DownInReach = false;
        run.Enemies = mine.EnemyCount;
        run.SwingStarted = 0;
        run.WeaponSwung = false;
        run.ProgressTick = tick;
        run.Dirty = true;
        Log?.Invoke($"floor {mine.mineLevel}: stones {mine.stonesLeftOnThisLevel}, monsters {mine.EnemyCount}, mustKill {mine.mustKillAllMonstersToAdvance()}, at {Game1.player.TilePoint}");
    }

    /// <summary>Forget what was planned for clearing the last floor.</summary>
    private static void ResetSweep(Run run)
    {
        run.Trip.Clear();
        run.TripKnown.Clear();
        run.DropsAtPick.Clear();
        run.SweepSkip.Clear();
        run.SweepIdle = 0;
        run.SweepOver = false;
        run.DropsSeen = 0;
        run.LeftCounted = false;
    }

    /*********
    ** Eating
    *********/
    /// <summary>Whether a monster that can hurt is close enough to be on the player within a moment.</summary>
    private static bool ThreatClose(Run run, MineShaft mine, Farmer player)
    {
        Vector2 me = player.GetBoundingBox().Center.ToVector2();
        foreach (NPC npc in mine.characters)
        {
            if (npc is not Monster monster || monster.Health <= 0 || monster.IsInvisible || monster.DamageToFarmer <= 0)
                continue;
            // (A crab sitting in its shell stays there until it's woken.)
            if (monster is RockCrab crab && MineScanner.IsTucked(crab))
                continue;
            // (A mummy that's down counts: it's up again before a meal is over.)
            if (Vector2.DistanceSquared(monster.GetBoundingBox().Center.ToVector2(), me) > ThreatRange * ThreatRange)
                continue;
            if (monster.isGlider.Value || CanWalkTo(run, monster.TilePoint, 2f * ThreatRange / Walk.Tile))
                return true;
        }
        return false;
    }

    /// <summary>Eat something. Returns true once a meal has begun.</summary>
    private bool Eat(Run run, Farmer player, MiningSettings settings, in Vitals vitals, DescentLimits limits, bool most = false)
    {
        bool forHealth = vitals.Health * 100 < limits.EatHealthPercent * Math.Max(1, vitals.MaxHealth);
        int pick = DescentRules.PickFood(run.Foods, forHealth, forEnergy: !forHealth, settings.FoodPriceCap, most);
        if (pick < 0)
            return false;
        // (The list holds slot numbers, and a slot can hold something else by now: the backpack has
        // been rearranged, or the toolbar turned. Then it's listed again before anything is taken in hand.)
        Item? food = player.Items[run.Foods[pick].Slot];
        if (food is not StardewValley.Object { Edibility: > 0 })
        {
            run.FoodsListedAt = int.MinValue / 2;
            return false;
        }
        if (!MineActions.CanAct(player) || !TakeInHand(run, player, food, most ? HandUse.UrgentMeal : HandUse.Meal))
            return false;
        bool ate = MineActions.EatHeld(player);
        if (ate)
        {
            run.Hands.Used(food);
            run.Tally.FoodEaten++;
            Log?.Invoke($"ate {food.Name} at hp {vitals.Health}, en {vitals.Energy:0}{(most ? " (monster close)" : "")}");
        }
        run.FoodsListedAt = int.MinValue / 2;
        return ate;
    }

    /*********
    ** Fighting
    *********/
    /// <summary>The monster to deal with now, if any: the one already being fought, or the nearest that's close (any, when hunting).</summary>
    private Monster? PickFoe(Run run, MineShaft mine, Farmer player, int tick, bool hunt, float range)
    {
        int weaponSlot = MineActions.FindWeapon(player);
        if (weaponSlot < 0 || player.Items[weaponSlot] is not MeleeWeapon weapon)
            return null;
        Vector2 me = player.GetBoundingBox().Center.ToVector2();

        if (run.Foe is { } current)
        {
            bool gone = current.Health <= 0 || current.currentLocation != mine || !mine.characters.Contains(current);
            float distance = gone ? 0f : Away(run, player, current, hunt);
            if (!gone && current.Health < run.FoeHealth)
            {
                // It's being hurt: the fight is going somewhere.
                run.FoeHealth = current.Health;
                run.FoeSince = tick;
                run.FoeHurt = true;
                run.FoeIdle = 0;
                // (And so is the floor, unless it's a mummy that will only get up again.)
                if (current is not Mummy || CanFinishMummies(weapon))
                    run.HopeTick = tick;
            }
            if (!gone && distance < run.FoeNearest - ApproachStep)
            {
                // Still closing on it: that's getting somewhere too (a walk across the floor takes a while).
                run.FoeNearest = distance;
                run.FoeSince = tick;
            }
            // A mummy that's down gets up again in ten seconds whatever is done to it: time to move on.
            // A crab that has shut itself in its shell again is the pickaxe's job (see the scanner), not a fight.
            if (gone || (!hunt && distance > range + DropMargin) || (current is Mummy && CombatAssist.CannotBeHurt(current, weapon))
                || (current is RockCrab shut && MineScanner.IsTucked(shut))
                || (current is Mummy && !CanFinishMummies(weapon) && distance > CloseRange + DropMargin))
                run.Foe = null;
            else if (run.FoeIdle > IdleFightTicks)
            {
                // Something is in the way of both the walk and the swing: come back to it later.
                run.SkipFoe[current] = tick + IdleSkipTicks;
                NoteInVain(run, current);
                run.Foe = null;
                Log?.Invoke($"can't get at {current.Name} at {current.TilePoint} from {player.TilePoint}");
            }
            else if (tick - run.FoeSince > FoeTimeout)
            {
                // Not once hurt in all that time: leave it be for the rest of the floor (for a while, on a
                // floor that only opens when it's dead).
                run.SkipFoe[current] = run.FoeHurt || hunt ? tick + SkipTicks : int.MaxValue;
                NoteInVain(run, current);
                run.Foe = null;
                Log?.Invoke($"gave up fighting {current.Name} at {current.TilePoint}");
            }
            else
                return current;
        }

        Monster? pick = null;
        float best = float.MaxValue;
        foreach (NPC npc in mine.characters)
        {
            if (npc is not Monster monster || monster.Health <= 0 || monster.IsInvisible)
                continue;
            if (run.SkipFoe.TryGetValue(monster, out int until))
            {
                if (tick < until)
                    continue;
                run.SkipFoe.Remove(monster);
            }
            if (!hunt && (monster.DamageToFarmer <= 0 || Vector2.Distance(monster.GetBoundingBox().Center.ToVector2(), me) > range))
                continue;
            float distance = Away(run, player, monster, hunt);
            if (float.IsInfinity(distance) || (!hunt && distance > range))
                continue;
            // One that has been gone after in vain (a bat over solid rock) isn't gone after again. It's fought if it comes.
            if (distance > range && !mine.mustKillAllMonstersToAdvance() && run.InVain.GetValueOrDefault(monster) >= VainTries)
                continue;
            // A mummy gets up again whatever a sword does to it: knock it down when it arrives, don't go to it.
            if (monster is Mummy && !CanFinishMummies(weapon) && distance > CloseRange)
                continue;
            // Sent after one kind: the others are fought when they come.
            if (distance > range && !mine.mustKillAllMonstersToAdvance() && run.Order?.Prey is { } prey && !prey(monster.Name))
                continue;
            // A crab in its shell, a mummy that's down, a spiker: nothing a weapon can do.
            if (CombatAssist.CannotBeHurt(monster, weapon))
                continue;
            if (distance < best)
            {
                best = distance;
                pick = monster;
            }
        }
        if (pick is not null)
        {
            run.Foe = pick;
            run.FoeSince = tick;
            run.FoeHealth = pick.Health;
            run.FoeHurt = false;
            run.FoeNearest = best;
            run.FoeIdle = 0;
            run.Tally.Fights++;
            run.Path.Clear();
            Log?.Invoke($"fight {pick.Name} at {pick.TilePoint} ({best / 64f:0.0} tiles), hp {player.health}");
        }
        return pick;
    }

    private static void NoteInVain(Run run, Monster foe) => run.InVain[foe] = run.InVain.GetValueOrDefault(foe) + 1;

    /// <summary>Whether this weapon kills a mummy for good (only the Crusader enchantment does).</summary>
    private static bool CanFinishMummies(MeleeWeapon weapon) => weapon.hasEnchantmentOfType<CrusaderEnchantment>();

    /// <summary>
    /// How far off a monster is, in pixels, the way it matters: on foot. One behind a wall may be two tiles away and a walk
    /// round the whole floor, for it as much as for the farmer. Infinite if it can't be got at.
    /// </summary>
    private static float Away(Run run, Farmer player, Monster monster, bool hunt)
    {
        Box me = MonsterTracker.ToBox(player.GetBoundingBox()), it = MonsterTracker.ToBox(monster.GetBoundingBox());
        float straight = (it.Center - me.Center).Length;
        bool flies = monster.isGlider.Value;
        if (straight <= CloseRange && (flies || CanWalkTo(run, monster.TilePoint, NearWalk)))
            return straight;
        if (Walk.PathClear(me, it.Center, run.Solid, 0f))
            return straight;
        Point tile = monster.TilePoint;
        if (!CanWalkTo(run, tile))
        {
            // (It can't be walked to. One that doesn't fly can't get at the farmer either; one that does comes by itself.)
            return flies && hunt ? straight : float.PositiveInfinity;
        }
        float walk = WalkTo(run, tile) * Walk.Tile;
        return flies && !hunt && walk > straight + NearWalk * Walk.Tile ? float.PositiveInfinity : Math.Max(straight, walk);
    }

    /// <summary>The walk to a tile, or to beside it, in tiles.</summary>
    private static float WalkTo(Run run, Point tile) =>
        run.Scanner.Grid.IsOpen(tile.X, tile.Y) && run.Route.CanReach(tile.X, tile.Y) ? run.Route.CostTo(tile.X, tile.Y)
        : run.Route.BestSide(tile.X, tile.Y, straightOnly: false, out int x, out int y) ? run.Route.CostTo(x, y) : float.PositiveInfinity;

    private static bool CanWalkTo(Run run, Point tile, float within) => CanWalkTo(run, tile) && WalkTo(run, tile) <= within;

    /// <summary>Whether a tile (or a tile beside it) can be walked to over open ground, with nothing to clear on the way.</summary>
    private static bool CanWalkTo(Run run, Point tile)
    {
        MineGrid grid = run.Scanner.Grid;
        if (grid.IsOpen(tile.X, tile.Y) && run.Route.CanReach(tile.X, tile.Y))
            return run.Route.ClearedOnTheWay(tile.X, tile.Y) == 0;
        return run.Route.BestSide(tile.X, tile.Y, straightOnly: false, out int x, out int y)
            && grid.IsOpen(x, y) && run.Route.ClearedOnTheWay(x, y) == 0;
    }

    /// <summary>Weapon out, and walk up to the monster. The combat assist does the swinging and blocking.</summary>
    private void Fight(Run run, Farmer player, Monster foe, int tick)
    {
        HoldWeapon(run, player, HandUse.Fight);

        Box me = MonsterTracker.ToBox(player.GetBoundingBox());
        Box it = MonsterTracker.ToBox(foe.GetBoundingBox());
        Func<int, int, bool> solid = run.Solid;

        // Stand a little off it, on the side you're already on.
        Vec away = (me.Center - it.Center).Normalized();
        if (away == default)
            away = new Vec(0f, 1f);
        float halfW = (me.W + it.W) / 2f, halfH = (me.H + it.H) / 2f;
        float alongX = MathF.Abs(away.X) < 1e-4f ? float.MaxValue : halfW / MathF.Abs(away.X);
        float alongY = MathF.Abs(away.Y) < 1e-4f ? float.MaxValue : halfH / MathF.Abs(away.Y);
        Vec stand = it.Center + away * (MathF.Min(alongX, alongY) + FightGap);

        (int X, int Y) keys = (0, 0);
        if (Walk.PathClear(me, stand, solid, 0f))
            keys = Walk.Keys(me.Center, stand, 8f, quantize: true);
        else
        {
            // Not in a straight line: walk the route to it.
            Point tile = foe.TilePoint;
            int x = tile.X, y = tile.Y;
            if ((run.Scanner.Grid.IsOpen(x, y) && run.Route.CanReach(x, y)) || run.Route.BestSide(tile.X, tile.Y, false, out x, out y))
            {
                if (run.Path.Count == 0 || run.Path[^1] != (x, y))
                    SetPath(run, x, y);
                if (run.Path.Count > 0)
                {
                    keys = Walk.Follow(me, run.Path, ref run.PathIndex, LastOpen(run), solid, out bool offRoute);
                    if (offRoute)
                        run.Path.Clear();
                }
            }
        }
        if (Log is not null && tick % 10 == 0)
            Log($"  fighting {foe.Name} hp {foe.Health} inv {foe.isInvincible()} it({it.Center.X:0},{it.Center.Y:0}) me({me.Center.X:0},{me.Center.Y:0}) stand({stand.X:0},{stand.Y:0}) keys {keys} clear {Walk.PathClear(me, stand, solid, 0f)} tool {player.CurrentTool?.Name}");
        run.FoeIdle = keys == (0, 0) ? run.FoeIdle + 1 : 0;
        Hold(run, player, keys, tick);
    }

    private void HoldWeapon(Run run, Farmer player, HandUse use)
    {
        int slot = MineActions.FindWeapon(player);
        if (slot >= 0 && player.Items[slot] is Item weapon)
            TakeInHand(run, player, weapon, use);
    }

    /// <summary>
    /// Take an item in hand for a purpose. Returns true once it's in hand. An item on another row of the
    /// backpack needs the toolbar turned, which <see cref="HandRules"/> has to allow: until it does, this
    /// returns false and leaves the toolbar alone.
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
            // Every slot number is twelve off now: what was listed by slot has to be listed again.
            run.FoodsListedAt = int.MinValue / 2;
            Log?.Invoke($"toolbar turned for the {item.Name} ({use})");
        }
        return held;
    }

    /*********
    ** Goals
    *********/
    private bool GoalStillGood(Run run, MineShaft mine, Farmer player, int tick)
    {
        Goal goal = run.Goal;
        MineScanner scan = run.Scanner;
        if (goal.Kind != GoalKind.None && tick - Math.Max(goal.Since, run.ProgressTick) > GoalTimeout)
        {
            // It isn't getting done: leave it for a while.
            GiveUp(run, goal, tick);
            return false;
        }
        switch (goal.Kind)
        {
            case GoalKind.Ladder:
                return scan.Ladders.Contains(goal.Tile);
            case GoalKind.Hole:
                return scan.Holes.Contains(goal.Tile);
            case GoalKind.LadderUp:
                return run.Leaving && scan.LadderUp == goal.Tile;
            case GoalKind.Thing:
                if (run.Leaving || !scan.ThingAt.TryGetValue(goal.Tile, out Thing? thing))
                    return false;
                // A ladder turning up ends the search for one (if it can be got to); things worth having are still finished.
                return thing.Wanted || !run.DownInReach;
            case GoalKind.Loot:
                return !run.Leaving && !run.LootSkip.Contains(goal.Tile) && scan.Loot.Exists(loot => loot.Tile == goal.Tile && loot.Fits);
            case GoalKind.Drop:
                if (run.Leaving)
                    return false;
                foreach (Vector2 drop in scan.Drops)
                {
                    if (Vector2.DistanceSquared(drop, goal.Pixel) < 96f * 96f)
                    {
                        run.Goal.Pixel = drop;
                        var rolledTo = new Point((int)(drop.X / 64f), (int)(drop.Y / 64f));
                        if (rolledTo != goal.Tile)
                        {
                            // (It's still rolling: go where it is, not where it was.)
                            run.Goal.Tile = rolledTo;
                            run.Path.Clear();
                            run.ArrivedTick = 0;
                        }
                        return true;
                    }
                }
                return false;
            default:
                return false;
        }
    }

    /// <summary>
    /// Whether something has come to lie on the ground since the goal was picked (a monster fell, a rock on the way had
    /// something in it) that doesn't come to the farmer by itself: it may be worth a step aside now, and not a walk back later.
    /// </summary>
    private static bool Dropped(Run run, Farmer player)
    {
        if (run.Leaving || run.LastFloor || run.Goal.Kind == GoalKind.None)
            return false;
        Vector2 me = player.StandingPixel.ToVector2();
        foreach (Vector2 drop in run.Scanner.Drops)
        {
            if (Vector2.DistanceSquared(drop, me) > OwnReach * OwnReach && !run.DropsAtPick.Exists(known => Together(known, drop)))
                return true;
        }
        return false;
    }

    /// <summary>Pass over a goal that can't be done from here, for a while.</summary>
    private static void GiveUp(Run run, Goal goal, int tick)
    {
        // (When a floor is being cleared, what can't be done is left for good: coming back to it every
        // quarter of a minute would keep the floor from ever being finished.)
        if (goal.Kind == GoalKind.Drop)
            run.SkipDrops.Add((goal.Pixel, run.Clearing ? int.MaxValue : tick + SkipTicks));
        else if (goal.Kind == GoalKind.Thing)
        {
            run.Scanner.Avoid(goal.Tile, tick + SkipTicks);
            if (run.Clearing && !goal.Down)
                run.SweepSkip.Add(goal.Tile);
        }
        else if (goal.Kind == GoalKind.Loot)
            run.LootSkip.Add(goal.Tile);
        run.Tally.GoalsGivenUp++;
        run.Dirty = true;
        Log?.Invoke($"gave up on {goal.Kind} {goal.Tile}");
    }

    private static bool Skipped(Run run, Vector2 drop, int tick)
    {
        for (int i = run.SkipDrops.Count - 1; i >= 0; i--)
        {
            if (tick >= run.SkipDrops[i].Until)
                run.SkipDrops.RemoveAt(i);
            else if (Vector2.DistanceSquared(run.SkipDrops[i].At, drop) < 48f * 48f)
                return true;
        }
        return false;
    }

    private Goal PickGoal(Run run, MineShaft mine, Farmer player, MiningSettings settings, int tick)
    {
        MineScanner scan = run.Scanner;
        MineRoute route = run.Route;

        if (run.Leaving)
        {
            Goal way = default;
            float wayCost = float.PositiveInfinity;
            if (scan.LadderUp is Point up && route.BestSide(up.X, up.Y, false, out int ux, out int uy))
            {
                way = new Goal { Kind = GoalKind.LadderUp, Tile = up, Since = tick, Down = true, OpenWay = IsOpenWalk(run, ux, uy), Why = "leaving" };
                wayCost = route.CostTo(ux, uy);
            }
            // A ladder down comes out right beside the next floor's ladder up: when it's that much nearer, it's the
            // quicker way out. (Running for it, all that counts is to be off this floor.)
            float change = run.Fleeing ? 2f : FloorChange;
            foreach (Point ladder in scan.Ladders)
            {
                if (!route.BestSide(ladder.X, ladder.Y, false, out int lx, out int ly) || (run.Fleeing && route.ClearedOnTheWay(lx, ly) != 0))
                    continue;
                float cost = route.CostTo(lx, ly) + change;
                if (cost < wayCost)
                {
                    way = new Goal { Kind = GoalKind.Ladder, Tile = ladder, Since = tick, Down = true, OpenWay = IsOpenWalk(run, lx, ly), Why = "leaving, by the ladder down: it's the nearer one" };
                    wayCost = cost;
                }
            }
            return way;
        }

        if (run.LastFloor)
        {
            Goal loot = NearestLoot(run, settings, tick, out _);
            if (loot.Kind != GoalKind.None)
                return loot;
            Goal spilled = settings.PickUpItems ? NearestDrop(run, tick, "from what was opened", out _) : default;
            return spilled.Kind != GoalKind.None ? spilled : default;
        }

        // The way down: a hole or a ladder that's already there, or else the rock that will uncover one.
        Goal down = WayDown(run, mine, player, settings, tick, out Point downStand, out float downCost);
        run.DownKnown = down.Kind != GoalKind.None;

        bool measured = down.Kind != GoalKind.None;
        if (measured)
            run.Back.Build(scan.Grid, downStand.X, downStand.Y);

        // What to get on the way there, in one planned trip: everything that's wanted if the floor is to be cleared,
        // otherwise what isn't far out of the way.
        ListStops(run, settings, tick, measured, downCost);
        Goal next = NextStop(run, mine, tick, measured);
        return next.Kind != GoalKind.None ? next : down;
    }

    private readonly List<Find> stops = new();
    private readonly List<int> stopOrder = new();

    /// <summary>Fill <see cref="stops"/> with what's to be got on this floor.</summary>
    /// <param name="measured">There's a way down, <paramref name="downCost"/> from here, and <see cref="Run.Back"/> has how far everything is from it.</param>
    private void ListStops(Run run, MiningSettings settings, int tick, bool measured, float downCost)
    {
        MineScanner scan = run.Scanner;
        MineRoute route = run.Route;
        stops.Clear();

        // (A chest or a cart is never too far.)
        if (settings.OpenChests)
        {
            foreach (Loot loot in scan.Loot)
            {
                if (loot.Fits && !run.LootSkip.Contains(loot.Tile) && route.BestSide(loot.Tile.X, loot.Tile.Y, false, out int x, out int y))
                    stops.Add(new Find(GoalKind.Loot, loot.Tile, new Point(x, y), default, null, 0f));
            }
        }
        if (run.Clearing && run.SweepOver)
            return;

        // What a stop adds to the way: there, then on to the way down, less going straight down.
        float Extra(int x, int y)
        {
            float there = route.CostTo(x, y);
            return measured ? there + run.Back.CostTo(x, y) - scan.Grid[x, y] - downCost : there;
        }

        foreach (Thing thing in scan.Things)
        {
            if (!Collectable(run, thing))
                continue;
            float extra = Extra(thing.Tile.X, thing.Tile.Y);
            // (A crab to crack is never too far out of the way: it's wanted only when every monster has to go.)
            if (run.Clearing || thing.Kind == ThingKind.Crab || extra <= settings.DetourTiles)
                stops.Add(new Find(GoalKind.Thing, thing.Tile, thing.Tile, default, thing, extra));
        }
        if (!settings.PickUpItems)
            return;
        foreach (Vector2 drop in scan.Drops)
        {
            var tile = new Point((int)(drop.X / 64f), (int)(drop.Y / 64f));
            int x = tile.X, y = tile.Y;
            if (Skipped(run, drop, tick) || (!(scan.Grid.IsOpen(x, y) && route.CanReach(x, y)) && !route.BestSide(x, y, false, out x, out y)))
                continue;
            float extra = Extra(x, y);
            var stop = new Find(GoalKind.Drop, tile, new Point(x, y), drop, null, extra);
            if ((run.Clearing || extra <= settings.DetourTiles) && !stops.Exists(other => other.Is(stop)))
                stops.Add(stop);
        }
    }

    /// <summary>Whether a thing on the floor is one to collect: asked for, room for it, within reach, not given up on.</summary>
    private static bool Collectable(Run run, Thing thing)
    {
        if (!thing.Wanted)
            return false;
        Point tile = thing.Tile;
        return !run.Scanner.Grid.IsClosed(tile.X, tile.Y) && !run.SweepSkip.Contains(tile) && run.Route.CanReach(tile.X, tile.Y);
    }

    /// <summary>
    /// What to get next: what lies at hand, otherwise the next stop of a trip planned through everything in
    /// <see cref="stops"/> (<see cref="SweepPlan"/>), ending at the way down if there is one yet. Nothing (the
    /// default goal) once there's nothing left to get.
    /// </summary>
    private Goal NextStop(Run run, MineShaft mine, int tick, bool wayDownKnown)
    {
        MineRoute route = run.Route;
        if (stops.Count == 0)
        {
            run.Trip.Clear();
            run.TripKnown.Clear();
            return default;
        }

        // Right here on the ground: that needs no planning.
        int next = -1;
        float nearest = AtHand;
        for (int i = 0; i < stops.Count; i++)
        {
            float there = route.CostTo(stops[i].Stand.X, stops[i].Stand.Y);
            if (stops[i].Kind != GoalKind.Drop || there > nearest)
                continue;
            nearest = there;
            next = i;
        }
        if (next < 0)
        {
            // The trip in hand stands until it's finished or something turns up that it didn't know about.
            run.TripKnown.RemoveAll(known => !stops.Exists(stop => stop.Is(known)));
            run.Trip.RemoveAll(planned => !stops.Exists(stop => stop.Is(planned)));
            if (run.Trip.Count == 0 || stops.Exists(stop => !run.TripKnown.Exists(known => known.Is(stop))))
                PlanTrip(run, wayDownKnown);
            next = stops.FindIndex(stop => stop.Is(run.Trip[0]));
        }

        Find to = stops[next];
        bool crab = to.Thing?.Kind == ThingKind.Crab;
        string what = to.Kind switch { GoalKind.Drop => "item on the ground", GoalKind.Loot => "chest or cart", _ => $"{to.Thing!.Kind} {to.Thing.Name}" };
        return new Goal
        {
            Kind = to.Kind,
            Tile = to.Tile,
            Pixel = to.Pixel,
            Since = tick,
            // On a floor that opens when the last monster dies, the crab is the way down.
            Down = crab && mine.mustKillAllMonstersToAdvance(),
            Why = crab ? $"{to.Thing!.Name} in its shell ({to.Thing.Hits} to crack it)"
                : $"{(run.Clearing ? "clearing: " : "")}{what}, {route.CostTo(to.Stand.X, to.Stand.Y):0.#} away, {to.Extra:0.#} out of the way, {run.Trip.Count} on this trip, {stops.Count} on the floor",
        };
    }

    /// <summary>Plan the trip through <see cref="stops"/> (the nearest <see cref="TripStops"/> of them).</summary>
    private void PlanTrip(Run run, bool wayDownKnown)
    {
        long started = Log is null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();
        MineScanner scan = run.Scanner;
        MineRoute route = run.Route;
        run.TripKnown.Clear();
        run.TripKnown.AddRange(stops);

        stops.Sort((a, b) => route.CostTo(a.Stand.X, a.Stand.Y).CompareTo(route.CostTo(b.Stand.X, b.Stand.Y)));
        int count = Math.Min(stops.Count, TripStops);
        var fromStart = new float[count];
        float[]? toEnd = wayDownKnown ? new float[count] : null;
        var between = new float[count, count];
        for (int i = 0; i < count; i++)
        {
            Point at = stops[i].Stand;
            fromStart[i] = route.CostTo(at.X, at.Y);
            // (From the way down to the thing, less the work on the thing itself: that's done by then.)
            if (toEnd is not null)
                toEnd[i] = run.Back.CostTo(at.X, at.Y) - scan.Grid[at.X, at.Y];
            run.Hop.Build(scan.Grid, at.X, at.Y);
            for (int j = 0; j < count; j++)
                between[i, j] = i == j ? 0f : run.Hop.CostTo(stops[j].Stand.X, stops[j].Stand.Y);
        }
        float length = SweepPlan.Order(fromStart, between, toEnd, stopOrder);

        run.Trip.Clear();
        foreach (int index in stopOrder)
            run.Trip.Add(stops[index]);
        if (Log is not null)
        {
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            Log($"planned a trip through {count} of {stops.Count} things, {length:0} tiles of walking and work{(wayDownKnown ? ", ending at the way down" : "")} ({ms:0.0} ms)");
        }
    }

    /// <summary>Count what's being left on a floor, the moment the way down is used.</summary>
    private static void CountLeftBehind(Run run)
    {
        if (run.LeftCounted)
            return;
        run.LeftCounted = true;
        int left = 0, out_ = 0;
        foreach (Thing thing in run.Scanner.Things)
        {
            if (!thing.Wanted || thing.Kind == ThingKind.Crab)
                continue;
            if (Collectable(run, thing))
                left++;
            else
                out_++;
        }
        run.Tally.LeftBehind += left;
        run.Tally.OutOfReach += out_;
        if (left + out_ > 0)
            Log?.Invoke($"leaving the floor with {left} wanted things within reach and {out_} out of reach or given up on");
    }

    /// <summary>
    /// The next step toward the floor below: a hole or ladder that's there, else the next rock to break for
    /// one. <paramref name="stand"/> is where that ends (beside the ladder, or beside the rock that will
    /// uncover it) and <paramref name="cost"/> the walking and work to get there.
    /// </summary>
    private Goal WayDown(Run run, MineShaft mine, Farmer player, MiningSettings settings, int tick, out Point stand, out float cost)
    {
        MineScanner scan = run.Scanner;
        MineRoute route = run.Route;
        stand = default;
        cost = float.PositiveInfinity;
        Goal down = default;

        if (CanFall(player, settings))
        {
            foreach (Point hole in scan.Holes)
            {
                if (route.BestSide(hole.X, hole.Y, false, out int sx, out int sy) && route.CostTo(sx, sy) < cost)
                {
                    cost = route.CostTo(sx, sy);
                    stand = new Point(sx, sy);
                    down = new Goal { Kind = GoalKind.Hole, Tile = hole, Since = tick, Down = true, OpenWay = IsOpenWalk(run, sx, sy), Why = "hole" };
                }
            }
        }
        if (down.Kind == GoalKind.None)
        {
            foreach (Point ladder in scan.Ladders)
            {
                if (route.BestSide(ladder.X, ladder.Y, false, out int sx, out int sy) && route.CostTo(sx, sy) < cost)
                {
                    cost = route.CostTo(sx, sy);
                    stand = new Point(sx, sy);
                    down = new Goal { Kind = GoalKind.Ladder, Tile = ladder, Since = tick, Down = true, OpenWay = IsOpenWalk(run, sx, sy), Why = "ladder" };
                }
            }
        }
        if (down.Kind != GoalKind.None)
            return down;

        // No way down yet. On a floor that wants every monster dead, rocks won't help.
        if (mine.mustKillAllMonstersToAdvance() || !mine.shouldCreateLadderOnThisLevel())
            return default;

        // Break the rock that uncovers the ladder soonest.
        LadderLuck luck = LuckNow(mine, player);
        bool know = settings.KnowLadderRock && !mine.ladderHasSpawned;
        rockOptions.Clear();
        rockThings.Clear();
        foreach (Thing thing in scan.Things)
        {
            if (thing.Kind != ThingKind.Rock)
                continue;
            float there = route.CostTo(thing.Tile.X, thing.Tile.Y);
            int first = know ? LadderOdds.RocksFirst(thing.Roll, luck) : 0;
            rockThings.Add(thing);
            rockOptions.Add(new RockOption(there, scan.Grid[thing.Tile.X, thing.Tile.Y], route.ClearedOnTheWay(thing.Tile.X, thing.Tile.Y), first));
        }
        int next = LadderPlan.Next(rockOptions, out int goal, out float estimate);
        if (next < 0)
            return default;
        Thing target = rockThings[goal >= 0 ? goal : next];
        route.BestSide(target.Tile.X, target.Tile.Y, straightOnly: true, out int tx, out int ty);
        stand = new Point(tx, ty);
        cost = float.IsFinite(estimate) ? estimate : rockOptions[next].Cost;
        // (No rock at all is due to uncover the ladder when the floor's rolls are all too high: the nearest, then.)
        string why = !know || goal < 0 ? "nearest rock" : next == goal ? "ladder rock" : $"rock on the way to the ladder rock at {target.Tile}, {rockOptions[goal].RocksFirst} to go first";
        return new Goal { Kind = GoalKind.Thing, Tile = rockThings[next].Tile, Since = tick, Down = true, Why = why };
    }

    private static bool CanFall(Farmer player, MiningSettings settings) =>
        settings.JumpDownHoles && player.health - WorstFall > player.maxHealth * settings.LeaveHealthPercent / 100;

    /// <summary>Whether the walk to a tile is over open ground all the way.</summary>
    private static bool IsOpenWalk(Run run, int x, int y) =>
        run.Scanner.Grid.IsOpen(x, y) && run.Route.CanReach(x, y) && run.Route.ClearedOnTheWay(x, y) == 0;

    private static LadderLuck LuckNow(MineShaft mine, Farmer player) =>
        new(mine.stonesLeftOnThisLevel, player.LuckLevel, player.DailyLuck, mine.EnemyCount == 0, player.hasBuff("dwarfStatue_1"));

    /*********
    ** Walking and working
    *********/
    private void Pursue(Run run, MineShaft mine, Farmer player, Pickaxe? pickaxe, int tick)
    {
        Goal goal = run.Goal;
        MineScanner scan = run.Scanner;
        Point at = player.TilePoint;

        if (goal.Kind == GoalKind.Loot && Math.Abs(goal.Tile.X - at.X) <= 1 && Math.Abs(goal.Tile.Y - at.Y) <= 1)
        {
            Idle(run);
            if (MineActions.CanAct(player))
                Open(run, player, pickaxe, tick);
            return;
        }

        // Something to use from beside it: close enough already?
        if (goal.Kind is GoalKind.Ladder or GoalKind.Hole or GoalKind.LadderUp
            && Math.Abs(goal.Tile.X - at.X) <= 1 && Math.Abs(goal.Tile.Y - at.Y) <= 1)
        {
            Idle(run);
            if (!MineActions.CanAct(player))
                return;
            if (goal.Kind != GoalKind.LadderUp)
                CountLeftBehind(run);
            if (MineActions.Check(player, goal.Tile))
            {
                run.AskedTick = goal.Kind != GoalKind.Ladder ? tick : 0;
                run.Goal = default;
                run.Path.Clear();
            }
            return;
        }

        // Standing on the thing's own tile (a crab that was knocked up against the farmer and shut itself
        // in there): step off to the side away from it, then turn to it.
        if (goal.Kind == GoalKind.Thing && goal.Tile == at)
        {
            Box self = MonsterTracker.ToBox(player.GetBoundingBox());
            Vec it = scan.ThingAt.TryGetValue(at, out Thing? under) && under.Crab is not null
                ? MonsterTracker.ToBox(under.Crab.GetBoundingBox()).Center
                : Walk.Centre(at.X, at.Y);
            Vec? side = null;
            float farthest = -1f;
            for (int d = 0; d < 4; d++)
            {
                int sx = at.X + (d == 1 ? 1 : d == 3 ? -1 : 0), sy = at.Y + (d == 0 ? -1 : d == 2 ? 1 : 0);
                if (!scan.Grid.IsOpen(sx, sy))
                    continue;
                Vec centre = Walk.Centre(sx, sy);
                float apart = (centre - it).Length;
                if (apart > farthest)
                {
                    farthest = apart;
                    side = centre;
                }
            }
            run.Path.Clear();
            if (side is not Vec to)
            {
                GiveUp(run, goal, tick);
                run.Goal = default;
                Idle(run);
                return;
            }
            Hold(run, player, Walk.Keys(self.Center, to, 4f, quantize: true), tick);
            return;
        }

        // Where to walk to.
        if (run.Path.Count == 0)
        {
            int x = goal.Tile.X, y = goal.Tile.Y;
            bool ok = goal.Kind switch
            {
                GoalKind.Thing => run.Route.CanReach(x, y),
                GoalKind.Drop => (scan.Grid.IsOpen(x, y) && run.Route.CanReach(x, y)) || run.Route.BestSide(goal.Tile.X, goal.Tile.Y, false, out x, out y),
                _ => run.Route.BestSide(goal.Tile.X, goal.Tile.Y, false, out x, out y),
            };
            if (!ok || !SetPath(run, x, y))
            {
                GiveUp(run, goal, tick);
                run.Goal = default;
                Idle(run);
                return;
            }
        }

        Box me = MonsterTracker.ToBox(player.GetBoundingBox());
        int last = LastOpen(run);
        (int X, int Y) keys = Walk.Follow(me, run.Path, ref run.PathIndex, last, run.Solid, out bool offRoute);
        if (offRoute)
        {
            run.Path.Clear();
            Idle(run);
            return;
        }

        if (run.PathIndex >= last && last < run.Path.Count - 1)
        {
            // Standing in front of something that needs clearing.
            (int X, int Y) next = run.Path[last + 1];
            var tile = new Point(next.X, next.Y);
            Idle(run);
            if (!scan.ThingAt.TryGetValue(tile, out Thing? thing))
            {
                run.Path.Clear();   // it's gone, or it isn't what the route thought
                run.Dirty = true;
                return;
            }
            WorkOn(run, mine, player, thing, pickaxe, tick);
            return;
        }

        if (keys == (0, 0) && run.PathIndex >= last)
        {
            // At the end of the walk with nothing left to clear: something on the ground that hasn't been
            // drawn in yet. Give it a moment, then leave it.
            Idle(run);
            if (run.ArrivedTick == 0)
                run.ArrivedTick = tick;
            else if (tick - run.ArrivedTick > PickupWait && (run.LootedAt == 0 || tick - run.LootedAt > SpillWait))
            {
                GiveUp(run, goal, tick);
                run.Goal = default;
            }
            return;
        }
        // Weapon in hand while walking, so a block is there if something turns up (if it's on the row in
        // front: this isn't worth turning the toolbar for).
        if (mine.EnemyCount > 0)
            HoldWeapon(run, player, HandUse.Ready);
        Hold(run, player, keys, tick);
    }

    /// <summary>Swing at, or pick up, the thing on the tile in front.</summary>
    private void WorkOn(Run run, MineShaft mine, Farmer player, Thing thing, Pickaxe? pickaxe, int tick)
    {
        if (!MineActions.CanAct(player))
            return;
        if (thing.Kind == ThingKind.Forage)
        {
            if (MineActions.Check(player, thing.Tile))
            {
                run.ProgressTick = tick;
                if (thing.Wanted)
                    Collected(run);
            }
            else
            {
                run.Scanner.Avoid(thing.Tile, tick + SkipTicks);
                if (run.Clearing)
                    run.SweepSkip.Add(thing.Tile);
            }
            run.Dirty = true;
            return;
        }
        // Barrels, crates and weeds go to the weapon: a swing lands several hits where the pickaxe lands
        // one, and it costs no energy.
        if (thing.Kind is ThingKind.Barrel or ThingKind.Weed && MineActions.FindWeapon(player) is int weaponSlot and >= 0
            && player.Items[weaponSlot] is Item weapon)
        {
            if (!TakeInHand(run, player, weapon, HandUse.Work))
                return;
            run.Hands.Used(weapon);
            run.WeaponSwung = true;
            run.SwingTile = thing.Tile;
            run.SwingWanted = thing.Wanted;
            run.Tally.WeaponSwingsAtThings++;
            run.ProgressTick = tick;
            Log?.Invoke($"weapon at {thing.Kind} at {thing.Tile} from {player.TilePoint}");
            MineActions.Swing(player, thing.Tile);
            return;
        }
        if (pickaxe is null || player.Stamina < 3f)
            return;
        if (!TakeInHand(run, player, pickaxe, HandUse.Work))
            return;
        run.Hands.Used(pickaxe);

        if (thing.Kind == ThingKind.Crab && thing.Crab is RockCrab crab)
        {
            // The pickaxe knocks a piece off the shell and wakes the crab; once it moves, or the shell is
            // gone, it's the weapon's turn.
            run.SwingStarted = tick;
            run.SwingTile = thing.Tile;
            run.SwingWasLast = false;
            run.SwingCounts = false;
            run.SwingSaidLadder = false;
            run.SwingWanted = false;
            run.Tally.Swings++;
            run.Tally.ShellHits++;
            run.ProgressTick = tick;
            Log?.Invoke($"pickaxe at {crab.Name} at {thing.Tile}, shell {crab.shellHealth.Value}");
            MineActions.Swing(player, thing.Tile, crab.GetBoundingBox().Center.ToVector2());
            return;
        }

        // Note what this swing should do, to check afterwards.
        run.SwingStarted = tick;
        run.SwingTile = thing.Tile;
        run.SwingWasLast = thing.Hits <= 1 && thing.Kind != ThingKind.Boulder;
        run.SwingWanted = thing.Wanted;
        run.SwingCounts = thing.Kind == ThingKind.Rock && run.SwingWasLast && !mine.ladderHasSpawned
            && !mine.mustKillAllMonstersToAdvance() && mine.shouldCreateLadderOnThisLevel();
        run.SwingSaidLadder = run.SwingCounts && LadderOdds.Gives(thing.Roll, LuckNow(mine, player));
        run.Tally.Swings++;
        run.ProgressTick = tick;
        if (thing.Kind != ThingKind.Rock)
            Log?.Invoke($"pickaxe at {thing.Kind} at {thing.Tile} from {player.TilePoint}");
        MineActions.Swing(player, thing.Tile);
    }

    /// <summary>One of the things the player asked for has been collected.</summary>
    private static void Collected(Run run)
    {
        run.Tally.Collected++;
        run.SweepIdle = 0;
    }

    /// <summary>The first tick after a pickaxe swing ends: time it, and see whether the ladder call was right.</summary>
    private void AfterSwing(Run run, MineShaft mine, int tick)
    {
        if (run.WeaponSwung)
        {
            // (A weapon swing at a barrel: look again, and see whether that was the end of it.)
            run.WeaponSwung = false;
            run.Dirty = true;
            if (run.SwingWanted && !mine.objects.ContainsKey(new Vector2(run.SwingTile.X, run.SwingTile.Y)))
                Collected(run);
            run.SwingWanted = false;
        }
        if (run.SwingStarted == 0)
            return;
        int took = tick - run.SwingStarted;
        run.SwingStarted = 0;
        run.WeaponSwung = false;
        if (took is > 5 and < 120)
            run.SwingTicks += (took - run.SwingTicks) * 0.2f;
        run.Dirty = true;

        var key = new Vector2(run.SwingTile.X, run.SwingTile.Y);
        if (!run.SwingWasLast || mine.objects.ContainsKey(key))
            return;
        run.Tally.RocksBroken++;
        if (run.SwingWanted)
            Collected(run);
        if (!run.SwingCounts)
            return;
        int index = mine.getTileIndexAt(run.SwingTile.X, run.SwingTile.Y, "Buildings", "mine");
        bool ladder = index is 173 or 174;
        if (ladder == run.SwingSaidLadder)
            run.Tally.LadderCallsRight++;
        else
            run.Tally.LadderCallsWrong++;
    }

    /// <summary>Hold these movement keys, and notice if they aren't getting the farmer anywhere.</summary>
    private void Hold(Run run, Farmer player, (int X, int Y) keys, int tick)
    {
        run.Input.MoveX = keys.X;
        run.Input.MoveY = keys.Y;
        if (keys == (0, 0))
        {
            run.StuckSince = 0;
            return;
        }
        if (run.StuckSince == 0 || Vector2.Distance(player.Position, run.StuckFrom) > 6f)
        {
            if (run.StuckSince != 0)
                run.ProgressTick = tick;
            run.StuckSince = tick;
            run.StuckFrom = player.Position;
            return;
        }
        if (tick - run.StuckSince < StuckTicks)
            return;

        // Walking into something the map didn't show. Keep off the tile ahead for a while and plan again.
        run.Tally.Stuck++;
        Point at = player.TilePoint;
        if (Log is not null)
            Log($"stuck at {at} (pos {player.Position}) holding {keys}: {DescribeAround(run, player, keys)}");
        run.Scanner.Avoid(new Point(at.X + keys.X, at.Y + keys.Y), tick + 300);
        if (keys.X != 0 && keys.Y != 0)
        {
            run.Scanner.Avoid(new Point(at.X + keys.X, at.Y), tick + 300);
            run.Scanner.Avoid(new Point(at.X, at.Y + keys.Y), tick + 300);
        }
        run.StuckSince = 0;
        run.Path.Clear();
        run.Dirty = true;
    }

    /// <summary>For the trace: what the game and the pilot's map each say about the tiles the farmer is pushing into.</summary>
    private static string DescribeAround(Run run, Farmer player, (int X, int Y) keys)
    {
        GameLocation location = player.currentLocation;
        Rectangle box = player.GetBoundingBox();
        var text = new System.Text.StringBuilder($"box {box.X},{box.Y}");
        foreach ((int dx, int dy) in new[] { (keys.X, 0), (0, keys.Y), (keys.X, keys.Y) })
        {
            if (dx == 0 && dy == 0)
                continue;
            Rectangle next = box;
            next.Offset(dx * 4, dy * 4);
            bool hits = location.isCollidingPosition(next, Game1.viewport, isFarmer: true, 0, glider: false, player);
            text.Append($"; move({dx},{dy}) collides {hits}");
        }
        Point at = player.TilePoint;
        for (int y = at.Y - 1; y <= at.Y + 1; y++)
        {
            for (int x = at.X - 1; x <= at.X + 1; x++)
            {
                var tile = new Vector2(x, y);
                string what = location.objects.TryGetValue(tile, out StardewValley.Object? obj) ? obj.Name : "";
                if (location.terrainFeatures.TryGetValue(tile, out var feature))
                    what += "+" + feature.GetType().Name;
                int built = location.getTileIndexAt(x, y, "Buildings");
                if (built >= 0)
                    what += "+b" + built;
                float work = run.Scanner.Grid.Inside(x, y) ? run.Scanner.Grid[x, y] : -1f;
                text.Append($"; ({x},{y}) grid {(float.IsInfinity(work) ? "closed" : work.ToString("0.#"))} {what}");
            }
        }
        foreach (NPC npc in location.characters)
        {
            if (Vector2.Distance(npc.Position, player.Position) < 160f)
                text.Append($"; {npc.Name} box {npc.GetBoundingBox()}");
        }
        return text.ToString();
    }

    /// <summary>Set the walk to a tile from where the player is. False if there's no way.</summary>
    private static bool SetPath(Run run, int x, int y)
    {
        run.PathIndex = 0;
        run.PathWork.Clear();
        if (!run.Route.PathTo(x, y, run.Path))
            return false;
        foreach ((int X, int Y) tile in run.Path)
            run.PathWork.Add(!run.Scanner.Grid.IsOpen(tile.X, tile.Y));
        if (run.PathWork.Count > 0)
            run.PathWork[0] = false;   // the tile you're standing on
        return true;
    }

    /// <summary>The last tile of the walk that can be stepped on before something needs clearing.</summary>
    private static int LastOpen(Run run)
    {
        for (int i = Math.Max(1, run.PathIndex + 1); i < run.Path.Count; i++)
        {
            if (!run.Scanner.Grid.IsOpen(run.Path[i].X, run.Path[i].Y))
                return i - 1;
        }
        return run.Path.Count - 1;
    }

    /// <summary>Whether the walk still matches the floor: nothing new in the way, nothing it meant to clear already gone.</summary>
    private static bool PathStillGood(Run run)
    {
        for (int i = run.PathIndex + 1; i < run.Path.Count && i < run.PathWork.Count; i++)
        {
            (int X, int Y) tile = run.Path[i];
            if (run.Scanner.Grid.IsClosed(tile.X, tile.Y) || run.Scanner.Grid.IsOpen(tile.X, tile.Y) == run.PathWork[i])
                return false;
        }
        return true;
    }
}
