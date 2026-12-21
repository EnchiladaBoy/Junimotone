using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Junimotone.Combat;
using Junimotone.Core;
using Junimotone.Farming;
using Junimotone.Mining;
using Junimotone.Walking;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Minigames;
using StardewValley.Objects;
using StardewValley.Tools;

namespace Junimotone.Festivals;

/// <summary>The festival contests the helper plays.</summary>
internal enum Contest
{
    None,

    /// <summary>The Egg Festival's egg hunt: 52 seconds to collect more eggs than anyone.</summary>
    EggHunt,

    /// <summary>Spirit's Eve: the maze, with a chest at the end of it.</summary>
    Maze,

    /// <summary>The Festival of Ice's fishing contest: two minutes at the holes in the ice.</summary>
    IceFishing,

    /// <summary>The Stardew Valley Fair's fishing booth.</summary>
    FairFishing,

    /// <summary>The Stardew Valley Fair's strength test: stop the bar at the top.</summary>
    Strength,
}

/// <summary>
/// Plays the festivals' contests: the egg hunt, the Spirit's Eve maze, the ice-fishing contest, and the
/// fair's fishing booth and strength test.
/// <para>
/// Like the rest of the mod it only presses buttons. It walks with the game's own held movement keys
/// (<see cref="PilotInput"/>), picks an egg up and opens the maze's chest with the action button
/// (<c>Game1.tryToCheckAt</c>), casts with the tool button and leaves the hooking and reeling to the
/// fishing helper, and stops the strength test's bar with the click the game is waiting for. It never
/// sets a score.
/// </para>
/// <para>
/// The timed contests start by themselves the moment the game starts them (a switch each on the Festivals
/// tab), because their clocks are running. The maze isn't timed, and starts from a button.
/// </para>
/// </summary>
internal sealed class FestivalPilot
{
    /*********
    ** Tuning
    *********/
    /// <summary>After the player touches the movement keys, leave everything to them for this long (ticks).</summary>
    private const int YieldTicks = 60;

    /// <summary>How often the place is read again (ticks). People walk about at a festival.</summary>
    private const int ScanEvery = 8;

    /// <summary>Holding movement keys this long without moving means the way is blocked (ticks).</summary>
    private const int StuckTicks = 24;

    /// <summary>A tile the farmer got stuck at is kept off for this long (ticks).</summary>
    private const int KeepOffTicks = 180;

    /// <summary>Stuck this many times on the way to one thing, and that thing is given up.</summary>
    private const int StuckLimit = 5;

    /// <summary>What stopping for an egg costs, in tiles of walking, when the order to collect them in is worked out.</summary>
    private const float EggStop = 0.6f;

    /// <summary>Of the time left in the egg hunt, how much is counted on for walking (the rest is for people getting in the way).</summary>
    private const float EggHaste = 0.92f;

    /// <summary>With other players in the hunt, how often the plan is looked at again (ticks): they move.</summary>
    private const int RivalLook = 45;

    /// <summary>How many tiles nearer an egg another player has to be for it to be left to them.</summary>
    private const int RivalLead = 2;

    /// <summary>How long the rod can sit idle before it's cast again (ticks), where nothing is said otherwise.</summary>
    private const int IdleBeforeCast = 30;

    /// <summary>
    /// The same in the ice contest (ticks). Five fish win it and the wait for a bite is anything up to
    /// twenty seconds, so in two minutes there's time for five or six: every half second between casts counts.
    /// </summary>
    private const int ContestIdle = 4;

    /// <summary>The same at the fair's booth (ticks).</summary>
    private const int BoothIdle = 6;

    /// <summary>The action button pressed on the maze's chest this many times for nothing, and it's left to the player.</summary>
    private const int PressLimit = 8;

    /// <summary>How long between those presses (ticks): the lid takes a moment to come up.</summary>
    private const int PressEvery = 20;

    /// <summary>Another player is only reckoned to be after an egg within this many tiles of them.</summary>
    private const int RivalReach = 10;

    /// <summary>What standing at water only one tile wide costs, in tiles of walking, when a fishing spot is chosen.</summary>
    private const float NarrowWater = 8f;

    /// <summary>Casts in a row from one spot that never reached water, and another spot is tried.</summary>
    private const int BadCasts = 2;

    /// <summary>
    /// The strength test: how many times the bar moves between the click and the hammer landing. Measured
    /// in the game: a swing from 22 going down by 3 lands at 3 (nine moves, the turn at the bottom among
    /// them), and one from 60 going down by 4 lands at 24.
    /// </summary>
    internal static int HammerUpdates = 9;

    /// <summary>What happened, for testing.</summary>
    public sealed class Tally
    {
        public string Contest = "";
        public bool ByItself;
        public int Eggs, Casts, Spots, Stuck, Replans, HammerAt = -1;

        /// <summary>The most eggs left, at one planning, to another player who was nearer them.</summary>
        public int LeftToOthers;
        /// <summary>How long the hunt's first plan took: measuring the walks between the eggs, and the first order.</summary>
        public double PlanMs;

        /// <summary>The longest any one choosing of the next egg took after that.</summary>
        public double ChooseMs;
        public string Ended = "";
    }

    private sealed class Run
    {
        public bool Active;
        public Contest Contest;

        /// <summary>The hunt, the game or the menu this run is for: a new one is a new contest.</summary>
        public object? Thing;

        /// <summary>The contest last seen on offer, and whether the player turned it down (stopped it, or said not now).</summary>
        public Contest Seen;
        public object? SeenThing;
        public bool Declined;

        public readonly PilotInput Input = new();
        public readonly GroundScanner Ground = new();
        public readonly MineRoute Route = new();
        public readonly List<(int X, int Y)> Path = new();
        public int PathIndex;

        /// <summary>Tiles people and props were on at the last look: asked of the game afresh at the next.</summary>
        public readonly HashSet<Point> Moving = new();

        public int YieldUntil, LastScan = int.MinValue / 2, StuckSince, StuckCount;
        public Vector2 StuckFrom;
        public bool Dirty = true;

        // The egg hunt.
        public readonly List<Point> Eggs = new();
        public readonly Dictionary<Point, int> EggNumber = new();
        public float[,]? EggWalk;
        public Point? Egg;
        public Point Stand;
        public int EggsWhenPlanned, EggPlannedAt;
        public readonly HashSet<Point> EggsOutOfReach = new();

        /// <summary>Eggs the action button didn't pick up from beside them (it's not pressed on them again from there).</summary>
        public readonly HashSet<(Point Egg, Point From)> EggsNotTaken = new();

        // The maze.
        public Point Chest;
        public int Presses, NextPress;

        // Fishing.
        public Point? Spot;
        public int SpotFacing;
        public readonly HashSet<Point> BadSpots = new();
        public int IdleSince, CastTick, CastsWithoutWater;
        public bool CastReachedWater, Forcing;
        public string RodWas = "";

        public Tally Tally = new();
        public readonly Func<int, int, bool> Solid;

        public Run()
        {
            MineGrid grid = Ground.Grid;
            Solid = (x, y) => !grid.IsOpen(x, y);
        }
    }

    private static readonly FieldInfo? PropBounds = AccessTools.Field(typeof(Prop), "boundingRect");
    private static readonly FieldInfo? GameStartTimer = AccessTools.Field(typeof(FishingGame), "timerToStart");
    private static readonly FieldInfo? GameResultsTimer = AccessTools.Field(typeof(FishingGame), "showResultsTimer");
    private static readonly FieldInfo? HammerPower = AccessTools.Field(typeof(StrengthGame), "power");
    private static readonly FieldInfo? HammerSpeed = AccessTools.Field(typeof(StrengthGame), "changeSpeed");
    private static readonly FieldInfo? HammerClicked = AccessTools.Field(typeof(StrengthGame), "clicked");

    private readonly Func<ModConfig> getConfig;
    private readonly IMonitor monitor;
    private readonly IModHelper helper;
    private readonly PerScreen<Run> runs = new(() => new Run());
    private readonly MineRoute scratch = new();
    private bool loggedError;

    public FestivalPilot(IModHelper helper, Func<ModConfig> getConfig, IMonitor monitor)
    {
        this.helper = helper;
        this.getConfig = getConfig;
        this.monitor = monitor;
        Instance = this;
    }

    /// <summary>Set by test tools to hear what the pilot decides, one line each. Unset in normal play.</summary>
    internal static Action<string>? Log { get; set; }

    public static FestivalPilot? Instance { get; private set; }

    /// <summary>Whether a contest is being played for the player on this screen.</summary>
    public static bool ActiveHere => Instance is not null && Instance.runs.Value.Active;

    /// <summary>What has happened in this screen's contest (the last one, if none is being played).</summary>
    public Tally Report => runs.Value.Tally;

    /// <summary>The contest that's on right now on this screen and could be played, if any.</summary>
    public Contest OnOffer => Detect(out _);

    /*********
    ** What's on
    *********/
    /// <summary>The contest the game is holding right now, and the thing (hunt, game, menu) that is it.</summary>
    private static Contest Detect(out object? thing)
    {
        thing = null;
        if (!Context.IsWorldReady)
            return Contest.None;
        if (Game1.currentMinigame is FishingGame booth)
        {
            thing = booth;
            return Contest.FairFishing;
        }
        if (Game1.activeClickableMenu is StrengthGame hammer)
        {
            thing = hammer;
            return Contest.Strength;
        }
        if (Game1.CurrentEvent is not { isFestival: true, playerControlSequence: true } fest || Game1.currentMinigame is not null)
            return Contest.None;
        thing = fest;
        switch (fest.playerControlSequenceID)
        {
            case "eggHunt" when fest.festivalTimer > 0:
                return Contest.EggHunt;
            case "iceFishing" when fest.festivalTimer > 0:
                return Contest.IceFishing;
            case "halloween" when PrizeChest(Game1.currentLocation) is not null:
                return Contest.Maze;
        }
        thing = null;
        return Contest.None;
    }

    /// <summary>The chest the Spirit's Eve maze leads to, while its prize is still in it.</summary>
    private static Chest? PrizeChest(GameLocation? place)
    {
        if (place is null)
            return null;
        foreach (StardewValley.Object thing in place.objects.Values)
        {
            // The festival puts one plain chest out, with a Golden Pumpkin in it (a Prize Ticket in even years).
            // (The town's map has gift boxes of its own tucked away, which are no part of the maze.)
            if (thing is Chest { playerChest.Value: false, giftbox.Value: false } chest && !chest.isEmpty())
                return chest;
        }
        return null;
    }

    private bool Wanted(Contest contest)
    {
        FestivalSettings settings = getConfig().Festivals;
        return contest switch
        {
            Contest.EggHunt => settings.EggHunt,
            Contest.IceFishing => settings.IceFishing,
            Contest.FairFishing => settings.FairFishing,
            Contest.Strength => settings.StrengthTest,
            _ => false,   // (the maze is started by hand)
        };
    }

    /*********
    ** Starting and stopping
    *********/
    /// <summary>Play the contest that's on, at the player's word (a button). Returns false if there's none to play.</summary>
    public bool Start()
    {
        Run run = runs.Value;
        if (run.Active)
            return true;
        Contest contest = Detect(out object? thing);
        if (contest == Contest.None)
        {
            Game1.addHUDMessage(new HUDMessage("There's no contest to play right now") { noIcon = true });
            return false;
        }
        return Begin(run, contest, thing, byItself: false);
    }

    /// <summary>Stop playing, at the player's word. The contest isn't taken up again unless they say so.</summary>
    public void Stop()
    {
        Run run = runs.Value;
        if (run.Active)
            Finish(run, "you stopped it");
    }

    /// <summary>Stop every screen's contest without a word (back at the title screen).</summary>
    public void Reset()
    {
        foreach (var pair in runs.GetActiveValues())
        {
            Run run = pair.Value;
            run.Active = false;
            run.Input.Remove();
            run.Seen = Contest.None;
            run.SeenThing = null;
            run.Declined = false;
        }
        ModConfig.ContestFishing = false;
        ModConfig.ContestQuickCasts = false;
    }

    private bool Begin(Run run, Contest contest, object? thing, bool byItself)
    {
        bool walks = contest is Contest.EggHunt or Contest.Maze or Contest.IceFishing;
        if (walks && (!PilotInput.Available || run.Input.SlotTaken))
        {
            if (!byItself)
                Game1.addHUDMessage(new HUDMessage("This version of the game doesn't let the mod walk for you") { noIcon = true });
            run.Declined = true;
            return false;
        }
        if (contest == Contest.EggHunt && PropBounds is null)
        {
            run.Declined = true;
            monitor.LogOnce("This game version keeps its festival props differently, so the egg hunt is left to you.", LogLevel.Warn);
            return false;
        }
        // Only one thing walks for the player at a time.
        WalkPilot.Instance?.Stop();
        FarmPilot.Instance?.Stop("Farming stopped");

        run.Active = true;
        run.Contest = contest;
        run.Thing = thing;
        run.Seen = contest;
        run.SeenThing = thing;
        run.Declined = false;
        run.Path.Clear();
        run.Moving.Clear();
        run.YieldUntil = 0;
        run.LastScan = int.MinValue / 2;
        run.StuckSince = 0;
        run.StuckCount = 0;
        run.Dirty = true;
        run.Eggs.Clear();
        run.EggNumber.Clear();
        run.EggWalk = null;
        run.Egg = null;
        run.EggsOutOfReach.Clear();
        run.EggsNotTaken.Clear();
        run.Presses = 0;
        run.NextPress = 0;
        run.Spot = null;
        run.BadSpots.Clear();
        run.IdleSince = 0;
        run.CastTick = 0;
        run.CastsWithoutWater = 0;
        run.CastReachedWater = true;
        run.Ground.Reset();
        run.Tally = new Tally { Contest = contest.ToString(), ByItself = byItself };
        run.Input.PlayerSteering = false;
        if (walks)
            run.Input.Install();
        run.Forcing = contest is Contest.IceFishing or Contest.FairFishing;
        if (run.Forcing)
            ModConfig.ContestFishing = true;
        // (The ice contest counts fish and nothing else; the booth scores their size too, so it keeps the fishing helper's usual casts.)
        ModConfig.ContestQuickCasts = contest == Contest.IceFishing;

        monitor.Log($"Festival helper: playing the {Name(contest)}{(byItself ? " (started by itself)" : "")}.", LogLevel.Info);
        Log?.Invoke($"begin {contest}");
        return true;
    }

    private void Finish(Run run, string why)
    {
        run.Active = false;
        run.Input.Remove();
        if (run.Forcing)
        {
            run.Forcing = false;
            ModConfig.ContestFishing = false;
            ModConfig.ContestQuickCasts = false;
        }
        // (Whatever ended it, this hunt, game or menu isn't taken up again unless the player says so.)
        run.Declined = true;
        run.Tally.Ended = why;
        monitor.Log($"Festival helper: the {Name(run.Contest)} is over for it ({why}).", LogLevel.Info);
        Log?.Invoke($"end: {why}");
    }

    private static string Name(Contest contest) => contest switch
    {
        Contest.EggHunt => "egg hunt",
        Contest.Maze => "maze",
        Contest.IceFishing => "ice-fishing contest",
        Contest.FairFishing => "fishing booth",
        Contest.Strength => "strength test",
        _ => "contest",
    };

    /*********
    ** Each tick
    *********/
    /// <summary>Once a tick, before the game reads its input.</summary>
    public void Update()
    {
        Run run = runs.Value;
        Contest now = Detect(out object? thing);
        if (!run.Active)
        {
            if (now != run.Seen || !ReferenceEquals(thing, run.SeenThing))
            {
                run.Seen = now;
                run.SeenThing = thing;
                run.Declined = false;
            }
            if (now == Contest.None || run.Declined || !Wanted(now))
                return;
            if (!Begin(run, now, thing, byItself: true))
                return;
        }
        else if (now != run.Contest || !ReferenceEquals(thing, run.Thing))
        {
            // (A menu over the maze isn't the end of the maze: it's dealt with below.)
            if (!(run.Contest is Contest.Maze or Contest.EggHunt or Contest.IceFishing && ReferenceEquals(Game1.CurrentEvent, run.Thing) && Game1.activeClickableMenu is not null && StillOn(run)))
            {
                Finish(run, run.Contest == Contest.Maze && run.Presses > 0 ? "the chest is open" : "it's over");
                return;
            }
        }

        if (Log is not null && run.Forcing && Game1.player.CurrentTool is FishingRod traced)
            TraceRod(run, traced);
        try
        {
            switch (run.Contest)
            {
                case Contest.EggHunt:
                    if (Common(run, out Event? hunt))
                        StepEggs(run, hunt!);
                    break;
                case Contest.Maze:
                    if (Common(run, out Event? eve))
                        StepMaze(run, eve!);
                    break;
                case Contest.IceFishing:
                    if (Common(run, out Event? ice))
                        StepIce(run, ice!);
                    break;
                case Contest.FairFishing:
                    StepBooth(run, (FishingGame)run.Thing!);
                    break;
                case Contest.Strength:
                    StepHammer(run, (StrengthGame)run.Thing!);
                    break;
            }
        }
        catch (Exception ex)
        {
            Finish(run, "something went wrong");
            if (!loggedError)
            {
                loggedError = true;
                monitor.Log($"The festival helper hit an error and stopped. Please report this.\n{ex}", LogLevel.Error);
            }
        }
    }

    /// <summary>Whether the festival contest a run is for is still going on underneath whatever's on screen.</summary>
    private static bool StillOn(Run run)
    {
        if (run.Thing is not Event fest || !fest.playerControlSequence)
            return false;
        return run.Contest switch
        {
            Contest.EggHunt => fest.playerControlSequenceID == "eggHunt" && fest.festivalTimer > 0,
            Contest.IceFishing => fest.playerControlSequenceID == "iceFishing" && fest.festivalTimer > 0,
            Contest.Maze => fest.playerControlSequenceID == "halloween",
            _ => false,
        };
    }

    /// <summary>
    /// What every walking contest checks first: a menu, Esc, the player's own keys. Returns false if this
    /// tick is spent (or the run is over).
    /// </summary>
    private bool Common(Run run, out Event? fest)
    {
        fest = run.Thing as Event;
        Farmer player = Game1.player;
        int tick = Game1.ticks;
        if (fest is null || Game1.currentLocation is null)
        {
            Finish(run, "it's over");
            return false;
        }
        // The catch from a fishing contest comes in a menu of its own, which the fishing helper deals with.
        if (Game1.activeClickableMenu is not null)
        {
            Idle(run);
            if (run.Contest == Contest.IceFishing && Game1.activeClickableMenu is BobberBar or ItemGrabMenu)
                return false;
            Finish(run, "a menu opened");
            return false;
        }
        if (Game1.fadeToBlack || Game1.globalFade || Game1.dialogueUp)
        {
            Idle(run);
            return false;
        }
        // While Esc is down the game drops whatever is holding keys for the player. Take that as "stop".
        if (!run.Input.Installed)
        {
            Finish(run, "you stopped it");
            return false;
        }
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
            run.Egg = null;
            run.Spot = null;
            run.Dirty = true;
            return false;
        }
        return true;
    }

    /// <summary>Hold no movement keys (the pilot stays in the game's input slot, to notice the player steering).</summary>
    private static void Idle(Run run)
    {
        run.Input.MoveX = 0;
        run.Input.MoveY = 0;
        run.StuckSince = 0;
    }

    /// <summary>Whether the game would take a button press from the farmer right now.</summary>
    private static bool CanAct(Farmer player) =>
        player.CanMove && !player.UsingTool && !player.isEating && player.freezePause <= 0 && !player.IsSitting()
        && !Game1.fadeToBlack && !Game1.globalFade && !Game1.dialogueUp && Game1.activeClickableMenu is null;

    /*********
    ** Reading the place
    *********/
    /// <summary>Read the festival ground as it is now: the map, and the people and props standing on it.</summary>
    private void Look(Run run, Event fest, GameLocation place, Farmer player, int tick)
    {
        // People walk about, and eggs get picked up: the tiles they were on and are on are asked of the game afresh.
        foreach (Point tile in run.Moving)
            run.Ground.Forget(tile.X, tile.Y);
        run.Moving.Clear();
        foreach (NPC actor in fest.actors)
            AddTiles(run.Moving, actor.GetBoundingBox());
        foreach (Farmer other in place.farmers)
        {
            if (!ReferenceEquals(other, player))
                AddTiles(run.Moving, other.GetBoundingBox());
        }
        if (PropBounds is not null)
        {
            foreach (Prop prop in fest.festivalProps)
                AddTiles(run.Moving, (Rectangle)PropBounds.GetValue(prop)!);
        }
        foreach (Point tile in run.Moving)
            run.Ground.Forget(tile.X, tile.Y);

        run.Ground.Read(place, player);
        MineGrid grid = run.Ground.Grid;
        // The edge of the map is where the game asks whether to leave the festival: stay a tile clear of it.
        for (int x = 0; x < grid.Width; x++)
        {
            grid[x, 0] = MineGrid.Closed;
            grid[x, grid.Height - 1] = MineGrid.Closed;
        }
        for (int y = 0; y < grid.Height; y++)
        {
            grid[0, y] = MineGrid.Closed;
            grid[grid.Width - 1, y] = MineGrid.Closed;
        }
        run.Ground.KeepOff(tick);

        Point at = player.TilePoint;
        run.Route.Build(grid, at.X, at.Y);
        run.LastScan = tick;
        run.Dirty = false;
    }

    private static void AddTiles(HashSet<Point> tiles, Rectangle box)
    {
        for (int y = box.Top / 64; y <= (box.Bottom - 1) / 64; y++)
        {
            for (int x = box.Left / 64; x <= (box.Right - 1) / 64; x++)
                tiles.Add(new Point(x, y));
        }
    }

    /*********
    ** The egg hunt
    *********/
    private void StepEggs(Run run, Event hunt)
    {
        Farmer player = Game1.player;
        GameLocation place = Game1.currentLocation;
        int tick = Game1.ticks;
        Point at = player.TilePoint;

        // The eggs that are left.
        run.Eggs.Clear();
        foreach (Prop prop in hunt.festivalProps)
        {
            var box = (Rectangle)PropBounds!.GetValue(prop)!;
            run.Eggs.Add(new Point(box.X / 64, box.Y / 64));
        }
        if (run.Eggs.Count == 0)
        {
            Idle(run);
            return;   // every egg is found: wait for the clock
        }

        // One in reach is picked up at once, whichever one was being walked to.
        if (CanAct(player))
        {
            foreach (Point egg in run.Eggs)
            {
                if (Math.Abs(egg.X - at.X) > 1 || Math.Abs(egg.Y - at.Y) > 1 || run.EggsNotTaken.Contains((egg, at)))
                    continue;
                int before = player.festivalScore;
                if (Game1.tryToCheckAt(new Vector2(egg.X, egg.Y), player) && player.festivalScore > before)
                {
                    run.Tally.Eggs++;
                    Log?.Invoke($"t{tick} egg at {egg.X},{egg.Y} ({player.festivalScore} so far, {hunt.festivalTimer / 1000}s left)");
                }
                else
                {
                    // (Never seen, but a press that does nothing mustn't be made again and again from the same spot.)
                    run.EggsNotTaken.Add((egg, at));
                    Log?.Invoke($"t{tick} the egg at {egg.X},{egg.Y} wasn't picked up from {at.X},{at.Y}");
                }
                if (run.Egg == egg)
                    run.Egg = null;
                run.Dirty = true;
                return;
            }
        }

        if (run.Dirty || tick - run.LastScan >= ScanEvery)
            Look(run, hunt, place, player, tick);
        if (run.EggWalk is null)
            MeasureEggs(run);

        // Which egg next. Worked out again when the one being walked to is gone, or somebody else has taken one.
        if (run.Egg is Point going && !run.Eggs.Contains(going))
            run.Egg = null;
        bool others = Game1.getOnlineFarmers().Count > 1;
        if (run.Egg is null || run.EggsWhenPlanned != run.Eggs.Count || (others && tick - run.EggPlannedAt >= RivalLook))
        {
            ChooseEgg(run, hunt, player);
            if (run.Egg is null)
            {
                Idle(run);
                return;   // none can be got to from here
            }
        }

        Point target = run.Egg!.Value;
        if (!run.Route.BestSide(target.X, target.Y, straightOnly: false, out int sideX, out int sideY) || !run.Ground.Grid.IsOpen(sideX, sideY))
        {
            // Walled in now (somebody is standing in the way): another one, and this one again later.
            run.EggsOutOfReach.Add(target);
            run.Egg = null;
            return;
        }
        // (Keep to the side being walked to unless another is a good deal nearer: no dithering between two.)
        if (run.Path.Count == 0 || run.Path[^1] != (run.Stand.X, run.Stand.Y) || FieldPlan.Steps(run.Stand.X, run.Stand.Y, target.X, target.Y) > 1
            || !run.Ground.Grid.IsOpen(run.Stand.X, run.Stand.Y) || run.Route.CostTo(sideX, sideY) + 2f < run.Route.CostTo(run.Stand.X, run.Stand.Y))
            run.Stand = new Point(sideX, sideY);

        WalkTo(run, player, run.Stand.X, run.Stand.Y, tick, () =>
        {
            run.EggsOutOfReach.Add(target);
            run.Egg = null;
        });
    }

    /// <summary>How far it is on foot from every egg to every other, measured once as the hunt begins.</summary>
    private void MeasureEggs(Run run)
    {
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        int count = run.Eggs.Count;
        run.EggNumber.Clear();
        var walk = new float[count, count];
        for (int i = 0; i < count; i++)
            run.EggNumber[run.Eggs[i]] = i;
        for (int i = 0; i < count; i++)
        {
            // (An egg can't be stood on, but the route builder counts the tile it starts from as open.)
            scratch.Build(run.Ground.Grid, run.Eggs[i].X, run.Eggs[i].Y);
            for (int j = 0; j < count; j++)
            {
                walk[i, j] = i == j ? 0f
                    : scratch.BestSide(run.Eggs[j].X, run.Eggs[j].Y, straightOnly: false, out int x, out int y) ? Math.Max(0f, scratch.CostTo(x, y) - 1f)
                    : float.PositiveInfinity;
            }
        }
        run.EggWalk = walk;
        run.Tally.PlanMs = (System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        Log?.Invoke($"{count} eggs measured in {run.Tally.PlanMs:0.0} ms");
    }

    /// <summary>Pick the egg to go for next: the first of the order that collects the most in the time that's left.</summary>
    private void ChooseEgg(Run run, Event hunt, Farmer player)
    {
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        Point? was = run.Egg;
        run.Egg = null;
        run.EggsWhenPlanned = run.Eggs.Count;
        run.EggPlannedAt = Game1.ticks;
        float[,] walk = run.EggWalk!;
        int known = walk.GetLength(0);
        var fromHere = new float[known];
        Array.Fill(fromHere, float.PositiveInfinity);
        bool any = false;
        for (int pass = 0; pass < 2 && !any; pass++)
        {
            foreach (Point egg in run.Eggs)
            {
                if (!run.EggNumber.TryGetValue(egg, out int number) || run.EggsOutOfReach.Contains(egg))
                    continue;
                if (run.Route.BestSide(egg.X, egg.Y, straightOnly: false, out int x, out int y) && run.Ground.Grid.IsOpen(x, y))
                {
                    fromHere[number] = run.Route.CostTo(x, y);
                    any = true;
                }
            }
            // Nothing in reach but the ones given up on: try those again.
            if (!any)
                run.EggsOutOfReach.Clear();
        }
        if (!any)
            return;

        // Another player who's close to an egg, and nearer it, will have it first: those are left to them, unless
        // that leaves nothing. (Someone standing about at the far end of town isn't reckoned to be after anything.)
        int left = 0, kept = 0;
        var mine = (float[])fromHere.Clone();
        foreach (Farmer rival in Game1.getOnlineFarmers())
        {
            if (rival.IsLocalPlayer)
                continue;
            Point them = rival.TilePoint;
            foreach (Point egg in run.Eggs)
            {
                if (!run.EggNumber.TryGetValue(egg, out int number) || float.IsInfinity(mine[number]))
                    continue;
                int theirs = FieldPlan.Steps(them.X, them.Y, egg.X, egg.Y);
                if (theirs <= RivalReach && theirs + RivalLead < fromHere[number])
                {
                    mine[number] = float.PositiveInfinity;
                    left++;
                }
            }
        }
        foreach (float cost in mine)
        {
            if (float.IsFinite(cost))
                kept++;
        }
        if (left > 0 && kept > 0)
        {
            fromHere = mine;
            run.Tally.LeftToOthers = Math.Max(run.Tally.LeftToOthers, left);
        }

        // How far there's time to walk.
        float tilesPerTick = Math.Max(1f, player.getMovementSpeed()) / 64f;
        float budget = hunt.festivalTimer / 16f * tilesPerTick * EggHaste;
        // (The first plan of a hunt is searched wider than the ones made on the way: a few milliseconds once, about one each time after.)
        bool first = run.Tally.Replans == 0;
        List<int> order = StopOrder.Most(fromHere, (a, b) => walk[a, b], budget, EggStop, beam: first ? 600 : 300, branch: first ? 8 : 6);
        if (first)
            run.Tally.PlanMs += (System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        else
            run.Tally.ChooseMs = Math.Max(run.Tally.ChooseMs, (System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
        if (order.Count == 0)
            return;
        run.Tally.Replans++;
        foreach (KeyValuePair<Point, int> pair in run.EggNumber)
        {
            if (pair.Value == order[0])
            {
                run.Egg = pair.Key;
                break;
            }
        }
        if (run.Egg == was)
            return;   // still the same egg: keep walking
        run.Path.Clear();
        run.StuckCount = 0;
        Log?.Invoke($"t{Game1.ticks} next egg {run.Egg}, first of {order.Count} there's time for ({hunt.festivalTimer / 1000}s, {budget:0} tiles{(left > 0 && kept > 0 ? $", {left} left to others" : "")})");
    }

    /*********
    ** The maze
    *********/
    private void StepMaze(Run run, Event eve)
    {
        Farmer player = Game1.player;
        GameLocation place = Game1.currentLocation;
        int tick = Game1.ticks;
        Point at = player.TilePoint;
        Chest? chest = PrizeChest(place);
        if (chest is null)
        {
            Idle(run);
            Finish(run, "the prize is yours");
            return;
        }
        run.Chest = new Point((int)chest.TileLocation.X, (int)chest.TileLocation.Y);

        // In reach: open it, the way the action button does.
        if (Math.Abs(run.Chest.X - at.X) <= 1 && Math.Abs(run.Chest.Y - at.Y) <= 1)
        {
            Idle(run);
            if (!CanAct(player))
                return;
            // (At a festival the game doesn't say whether a press did anything, so it's the chest that's watched:
            // the lid comes up, the prize is handed over, and the chest is gone. That ends the run, in Update.)
            if (tick < run.NextPress)
                return;
            if (run.Presses >= PressLimit)
            {
                Game1.addHUDMessage(new HUDMessage("The maze's chest wouldn't open: it's yours to press") { noIcon = true });
                Finish(run, "the chest wouldn't open");
                return;
            }
            player.Halt();
            Game1.tryToCheckAt(new Vector2(run.Chest.X, run.Chest.Y), player);
            run.Presses++;
            run.NextPress = tick + PressEvery;
            return;
        }

        if (run.Dirty || tick - run.LastScan >= ScanEvery)
            Look(run, eve, place, player, tick);
        if (!run.Route.BestSide(run.Chest.X, run.Chest.Y, straightOnly: false, out int x, out int y) || !run.Ground.Grid.IsOpen(x, y))
        {
            Idle(run);
            Log?.Invoke($"t{tick} no way from {at} to the chest at {run.Chest}");
            Game1.addHUDMessage(new HUDMessage("Can't find a way to the maze's prize from here") { noIcon = true });
            Finish(run, "no way to the prize from here");
            return;
        }
        if (run.Path.Count == 0 || run.Path[^1] != (run.Stand.X, run.Stand.Y) || FieldPlan.Steps(run.Stand.X, run.Stand.Y, run.Chest.X, run.Chest.Y) > 1 || !run.Ground.Grid.IsOpen(run.Stand.X, run.Stand.Y))
            run.Stand = new Point(x, y);
        WalkTo(run, player, run.Stand.X, run.Stand.Y, tick, () =>
        {
            Game1.addHUDMessage(new HUDMessage("Something is in the way to the maze's prize") { noIcon = true });
            Finish(run, "the way is blocked");
        });
    }

    /*********
    ** The ice-fishing contest
    *********/
    private void StepIce(Run run, Event ice)
    {
        Farmer player = Game1.player;
        GameLocation place = Game1.currentLocation;
        int tick = Game1.ticks;
        Point at = player.TilePoint;
        var rod = player.CurrentTool as FishingRod;
        if (rod is null)
        {
            Idle(run);
            return;   // the game hands the rod over as the contest begins
        }
        bool busy = RodBusy(player, rod);

        if (run.Spot is null && !busy)
        {
            if (run.Dirty || tick - run.LastScan >= ScanEvery)
                Look(run, ice, place, player, tick);
            if (!ChooseSpot(run, place, at))
            {
                Idle(run);
                Finish(run, "no hole in the ice can be got to");
                return;
            }
        }
        if (run.Spot is not Point spot)
            return;

        if (at != spot && !busy)
        {
            if (run.Dirty || tick - run.LastScan >= ScanEvery)
                Look(run, ice, place, player, tick);
            WalkTo(run, player, spot.X, spot.Y, tick, () =>
            {
                run.BadSpots.Add(spot);
                run.Spot = null;
            });
            return;
        }
        Idle(run);
        Fish(run, player, rod, tick, idle: ContestIdle, cast: () =>
        {
            player.faceDirection(run.SpotFacing);
            // (The festival's own rule for when a tool may be used, which the tool button asks.)
            if (ice.canPlayerUseTool())
                player.BeginUsingTool();
        });

        // A spot whose casts never reach water is no spot.
        if (run.CastsWithoutWater >= BadCasts)
        {
            Log?.Invoke($"t{tick} the casts from {spot} don't reach water");
            run.BadSpots.Add(spot);
            run.Spot = null;
            run.CastsWithoutWater = 0;
            run.Dirty = true;
        }
    }

    /// <summary>The nearest place to stand beside a hole in the ice, where the contest counts a catch.</summary>
    private static bool ChooseSpot(Run run, GameLocation place, Point at)
    {
        MineGrid grid = run.Ground.Grid;
        float best = float.PositiveInfinity;
        (int X, int Y)[] sides = { (0, -1), (1, 0), (0, 1), (-1, 0) };
        for (int y = Math.Max(1, at.Y - 24); y < Math.Min(grid.Height - 1, at.Y + 24); y++)
        {
            for (int x = Math.Max(1, at.X - 24); x < Math.Min(grid.Width - 1, at.X + 24); x++)
            {
                if (!place.isTileFishable(x, y))
                    continue;
                for (int d = 0; d < 4; d++)
                {
                    // Standing on the far side of the water from direction d, facing it.
                    int standX = x - sides[d].X, standY = y - sides[d].Y;
                    var stand = new Point(standX, standY);
                    // (The game only counts a fish caught by someone standing in this part of the map.)
                    if (standX >= 79 || standY >= 43 || run.BadSpots.Contains(stand) || !grid.IsOpen(standX, standY) && stand != at)
                        continue;
                    float cost = run.Route.CostTo(standX, standY);
                    // The shortest cast lands two tiles out, so a second tile of water in line is worth a walk; more
                    // behind that is a little better again (a cast that goes long still has somewhere to land).
                    int depth = 0;
                    while (depth < 4 && place.isTileFishable(x + sides[d].X * (depth + 1), y + sides[d].Y * (depth + 1)))
                        depth++;
                    cost -= depth * 0.5f;
                    if (depth == 0)
                        cost += NarrowWater;
                    if (cost < best)
                    {
                        best = cost;
                        run.Spot = stand;
                        run.SpotFacing = d;
                    }
                }
            }
        }
        if (float.IsInfinity(best))
            return false;
        run.Tally.Spots++;
        run.Path.Clear();
        run.StuckCount = 0;
        Log?.Invoke($"fishing spot {run.Spot}, facing {run.SpotFacing}");
        return true;
    }

    /*********
    ** The fair's fishing booth
    *********/
    private void StepBooth(Run run, FishingGame booth)
    {
        Farmer player = Game1.player;
        int tick = Game1.ticks;
        if (booth.gameDone || player.CurrentTool is not FishingRod rod)
            return;
        // Not before the game says go, and not once it's showing the result.
        if (GameStartTimer?.GetValue(booth) is int start && start > 0)
            return;
        if (GameResultsTimer?.GetValue(booth) is int results && results >= 0)
            return;
        Fish(run, player, rod, tick, cast: () => booth.receiveLeftClick(0, 0), idle: BoothIdle, needsToMove: false);
    }

    /*********
    ** Fishing, in either contest
    *********/
    private static bool RodBusy(Farmer player, FishingRod rod) =>
        player.UsingTool || rod.isTimingCast || rod.isCasting || rod.castedButBobberStillInAir || rod.isFishing || rod.isNibbling
        || rod.hit || rod.isReeling || rod.pullingOutOfWater || rod.fishCaught || rod.showingTreasure;

    /// <summary>
    /// Keep a line in the water: cast whenever the rod has sat idle for a moment. Everything after the cast
    /// (its power, the hook, the reel, putting the catch away, the next cast) is the fishing helper's, which
    /// is switched on for the contest; this only makes sure a cast follows whenever nothing else is going on.
    /// </summary>
    /// <param name="idle">How long the rod sits idle before the cast (ticks).</param>
    /// <param name="needsToMove">Whether the farmer has to be free to walk for a cast to be made (the fair's booth casts from where the farmer is stood, free or not).</param>
    private void Fish(Run run, Farmer player, FishingRod rod, int tick, Action cast, int idle = IdleBeforeCast, bool needsToMove = true)
    {
        if (rod.isFishing || rod.isNibbling || rod.hit || rod.isReeling)
            run.CastReachedWater = true;

        if (RodBusy(player, rod) || Game1.activeClickableMenu is not null || (needsToMove && !player.CanMove) || Game1.dialogueUp)
        {
            run.IdleSince = 0;
            return;
        }
        if (run.IdleSince == 0)
        {
            run.IdleSince = tick;
            // The last cast is over: did it ever reach water?
            if (run.CastTick != 0)
            {
                run.CastsWithoutWater = run.CastReachedWater ? 0 : run.CastsWithoutWater + 1;
                run.CastTick = 0;
            }
            return;
        }
        if (tick - run.IdleSince < idle)
            return;
        run.IdleSince = 0;
        run.CastTick = tick;
        run.CastReachedWater = false;
        run.Tally.Casts++;
        Log?.Invoke($"t{tick} cast {run.Tally.Casts}");
        cast();
    }

    /// <summary>For the trace: what the rod is doing, each time that changes.</summary>
    private static void TraceRod(Run run, FishingRod rod)
    {
        string menu = Game1.activeClickableMenu?.GetType().Name ?? "";
        string now = (rod.fishCaught ? $"landed {rod.whichFish?.QualifiedItemId} size {rod.fishSize}" : rod.pullingOutOfWater ? "pulling out" : rod.isReeling ? "reeling" : rod.hit ? "hooked"
            : rod.isNibbling ? "bite" : rod.isFishing ? "waiting" : rod.isTimingCast || rod.isCasting || rod.castedButBobberStillInAir ? "casting" : "idle") + (menu.Length > 0 ? $" [{menu}]" : "");
        if (now == run.RodWas)
            return;
        run.RodWas = now;
        Log!($"t{Game1.ticks} rod: {now}{(now == "waiting" ? $", {rod.clearWaterDistance} from shore" : "")}");
    }

    /*********
    ** The strength test
    *********/
    private void StepHammer(Run run, StrengthGame hammer)
    {
        if (HammerPower is null || HammerSpeed is null || HammerClicked is null)
        {
            Finish(run, "this game version's strength test is built differently");
            return;
        }
        float power = (float)HammerPower.GetValue(hammer)!, speed = (float)HammerSpeed.GetValue(hammer)!;
        if ((bool)HammerClicked.GetValue(hammer)!)
        {
            // Swung: nothing more to do but see where it lands.
            if (speed != 0f)
                return;
            Log?.Invoke($"t{Game1.ticks} landed at {power}, {Game1.ticks - run.CastTick} ticks after the swing");
            Finish(run, power >= HammerTiming.Win ? "the bell rang" : "the hammer fell short");
            return;
        }
        // Where the bar will be when the hammer lands, if it's swung now.
        if (speed == 0f)
            return;
        float landing = HammerTiming.After(power, speed, HammerUpdates);
        if (landing < HammerTiming.Win)
            return;
        run.Tally.HammerAt = (int)power;
        run.CastTick = Game1.ticks;
        Log?.Invoke($"t{Game1.ticks} swing at {power} moving {speed}: should land at {landing}");
        hammer.receiveLeftClick(0, 0);
    }

    /*********
    ** Walking
    *********/
    /// <summary>Walk toward a tile. <paramref name="cantGetThere"/> runs when there's no way, or the way keeps being blocked.</summary>
    private void WalkTo(Run run, Farmer player, int x, int y, int tick, Action cantGetThere)
    {
        if (run.Path.Count == 0 || run.Path[^1] != (x, y))
        {
            run.PathIndex = 0;
            if (!run.Ground.Grid.IsOpen(x, y) || !run.Route.PathTo(x, y, run.Path))
            {
                run.Path.Clear();
                Idle(run);
                cantGetThere();
                return;
            }
        }
        Box me = MonsterTracker.ToBox(player.GetBoundingBox());
        (int X, int Y) keys = Walk.Follow(me, run.Path, ref run.PathIndex, run.Path.Count - 1, run.Solid, out bool offRoute);
        if (offRoute)
        {
            run.Path.Clear();
            run.Dirty = true;
            Idle(run);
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

        // Walking into something the map didn't show (someone stepped in the way). Keep off the tile ahead for a while and go round.
        run.Tally.Stuck++;
        Point here = player.TilePoint;
        Log?.Invoke($"t{tick} stuck at {here} holding {keys}");
        run.Ground.Avoid(new Point(here.X + keys.X, here.Y + keys.Y), tick + KeepOffTicks);
        if (keys.X != 0 && keys.Y != 0)
        {
            run.Ground.Avoid(new Point(here.X + keys.X, here.Y), tick + KeepOffTicks);
            run.Ground.Avoid(new Point(here.X, here.Y + keys.Y), tick + KeepOffTicks);
        }
        run.StuckSince = 0;
        run.Path.Clear();
        run.Dirty = true;
        if (++run.StuckCount >= StuckLimit)
        {
            Idle(run);
            run.StuckCount = 0;
            cantGetThere();
        }
    }

    /*********
    ** On screen
    *********/
    /// <summary>The bar's one button, where it is on screen (in the HUD's pixels), or null when there's no bar.</summary>
    public Rectangle? Button => Bar(out Rectangle button, out _, out _, out _) ? button : null;

    /// <summary>
    /// What the bar says and where it is. There's a bar when a contest is being played (to say so, and how to
    /// stop), and when one is on that could be played and isn't (with a button to play it).
    /// </summary>
    private bool Bar(out Rectangle button, out Rectangle panel, out string text, out string label)
    {
        button = default;
        panel = default;
        text = "";
        label = "";
        if (!Context.IsWorldReady || Game1.activeClickableMenu is not null || Game1.currentMinigame is not null)
            return false;
        Run run = runs.Value;
        if (run.Active)
        {
            text = run.Contest switch
            {
                Contest.EggHunt => $"Hunting eggs for you  ·  {Game1.player.festivalScore} so far  ·  Esc stops",
                Contest.Maze => "Walking to the maze's prize  ·  Esc stops",
                Contest.IceFishing => $"Fishing the contest for you  ·  {Game1.player.festivalScore} caught  ·  Esc stops",
                _ => "",
            };
        }
        else
        {
            if (!getConfig().Festivals.ShowButton)
                return false;
            Contest offered = Detect(out _);
            if (offered == Contest.None)
                return false;
            (text, label) = offered switch
            {
                Contest.EggHunt => ("The egg hunt is on", "Hunt for me"),
                Contest.IceFishing => ("The fishing contest is on", "Fish for me"),
                Contest.Maze => ("The maze has a prize at the end of it", "Walk me to it"),
                _ => ("", ""),
            };
        }
        if (text.Length == 0)
            return false;

        SpriteFont font = Game1.smallFont;
        Vector2 size = font.MeasureString(text);
        const int edge = 24, gap = 20, padX = 18, padY = 10, clock = 316;
        int buttonWidth = label.Length > 0 ? (int)font.MeasureString(label).X + padX * 2 : 0;
        int width = (int)size.X + edge * 2 + (buttonWidth > 0 ? buttonWidth + gap : 0), height = (int)size.Y + edge * 2;
        int x = Math.Max(8, Math.Min((Game1.uiViewport.Width - width) / 2, Game1.uiViewport.Width - clock - width));
        // (Below the score and the clock the egg hunt and the ice contest draw in the corner.)
        panel = new Rectangle(x, 12, width, height);
        if (buttonWidth > 0)
            button = new Rectangle(panel.Right - edge - buttonWidth, panel.Y + (height - (int)size.Y - padY * 2) / 2, buttonWidth, (int)size.Y + padY * 2);
        return true;
    }

    /// <summary>Draw the bar.</summary>
    public void DrawHud(SpriteBatch batch)
    {
        if (!Bar(out Rectangle button, out Rectangle panel, out string text, out string label))
            return;
        SpriteFont font = Game1.smallFont;
        IClickableMenu.drawTextureBox(batch, panel.X, panel.Y, panel.Width, panel.Height, Color.White);
        Utility.drawTextWithShadow(batch, text, font, new Vector2(panel.X + 24, panel.Y + 24), Game1.textColor, 1f, 0.1f);
        if (label.Length == 0)
            return;
        bool hover = button.Contains(Game1.getMouseX(ui_scale: true), Game1.getMouseY(ui_scale: true));
        IClickableMenu.drawTextureBox(batch, Game1.mouseCursors, new Rectangle(432, 439, 9, 9), button.X, button.Y, button.Width, button.Height, hover ? Color.Wheat : Color.White, 4f, drawShadow: false);
        Utility.drawTextWithShadow(batch, label, font, new Vector2(button.X + 18, button.Y + 10), Game1.textColor, 1f, 0.1f);
    }

    /// <summary>A button went down. Returns true if it was a click on the bar's button (the game then doesn't get it).</summary>
    public bool OnButtonPressed(ButtonPressedEventArgs e)
    {
        if (e.Button != SButton.MouseLeft || !Bar(out Rectangle button, out _, out _, out string label) || label.Length == 0)
            return false;
        // (The bar is drawn in the interface's pixels, which aren't the world's when Zoom and UI Scale differ.)
        if (!button.Contains(Game1.getMouseX(ui_scale: true), Game1.getMouseY(ui_scale: true)))
            return false;
        helper.Input.Suppress(e.Button);
        Game1.playSound("smallSelect");
        Start();
        return true;
    }
}
