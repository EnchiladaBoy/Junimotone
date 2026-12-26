using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Junimotone.Combat;
using Junimotone.Core;
using Junimotone.Menu;
using Junimotone.Farming;
using Junimotone.Foraging;
using Junimotone.Mining;
using Junimotone.People;
using Junimotone.Quests;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Menus;

namespace Junimotone.Walking;

/// <summary>
/// Walks the farmer to a person picked on the People list: across the valley, through the roads and doors
/// the game has, and up to where they stand. Where they are is looked up again as it goes, so someone who
/// moves on is followed.
/// <para>
/// It only presses buttons. Walking is the game's own held movement keys (<see cref="PilotInput"/>): a way
/// out at the edge of a map is walked into, as a player walks into it. A door, to another place or inside
/// a house, gets the action button (<c>Game1.tryToCheckAt</c>), and if the game answers with a message
/// instead of opening it (a shop that's shut, a room that needs friendship) that way is given up, another
/// is tried if there is one, and the game's own words are what the walk ends with.
/// </para>
/// </summary>
internal sealed class WalkPilot
{
    /*********
    ** Tuning
    *********/
    /// <summary>After the player touches the movement keys, leave everything to them for this long (ticks).</summary>
    private const int YieldTicks = 60;

    /// <summary>How often the place is read again (ticks).</summary>
    private const int ScanEvery = 20;

    /// <summary>How often the person is looked for again (ticks).</summary>
    private const int LookEvery = 30;

    /// <summary>Holding movement keys this long without moving means the way is blocked (ticks).</summary>
    private const int StuckTicks = 40;

    /// <summary>On the way home: how long to push against someone who's standing in the way (ticks; the game lets the farmer through after 90).</summary>
    private const int PushPastTicks = 130;

    /// <summary>A tile the farmer got stuck at is kept off for this long (ticks).</summary>
    private const int KeepOffTicks = 300;

    /// <summary>Stuck this many times on the way to one thing, and that thing is given up.</summary>
    private const int StuckLimit = 6;

    /// <summary>How long to walk into a way out before deciding it doesn't lead anywhere (ticks).</summary>
    private const int PushTicks = 120;

    /// <summary>How long after pressing a door to wait for it to open or to answer (ticks).</summary>
    private const int DoorWait = 150;

    /// <summary>How long a door inside a house takes to swing open (ticks).</summary>
    private const int DoorSwing = 20;

    /// <summary>How many times a route is worked out again because two of its ways turned out not to connect.</summary>
    private const int RouteTries = 60;

    /// <summary>
    /// Coming to one place for more than this many times ends a walk (not the way home): it's going round in circles, for whatever
    /// reason. No route goes through a place more than twice, but the person it's to may be on their way through the town too.
    /// </summary>
    private const int MostVisits = 6;

    /// <summary>How far apart (tiles) two ways can be and still count as one: an edge of a map is a row of them.</summary>
    private const int BesideReach = 6;

    /// <summary>How long a tick may spend on checking a route before the rest waits for the next one (milliseconds).</summary>
    private const double CheckBudget = 5.0;

    /// <summary>How long one of the game's message boxes stays up before it's clicked away (ticks).</summary>
    private const int MessageWait = 90;

    /// <summary>What walking through a shut door inside a house costs, in tiles (it has to be opened first).</summary>
    internal const float DoorWork = 3f;

    /// <summary>On the way home: how long to stand on the tile that asks about the ride before stepping off and on again (ticks).</summary>
    private const int RideWait = 90;

    /// <summary>On the way home: how much longer it may turn out to be, on coming into a place, before the whole way is worked out again (ticks).</summary>
    private const float Surprise = 240f;

    /// <summary>On the way home: how long to push into the bed (ticks).</summary>
    private const int BedWait = 180;

    /// <summary>On the way home: how long after a menu or a cutscene the keys can be missing without it meaning "stop" (ticks).</summary>
    private const int AfterInterruption = 45;

    private enum Phase
    {
        /// <summary>Walking.</summary>
        Walk,

        /// <summary>Walking into a way out at the edge of the map.</summary>
        Push,

        /// <summary>The action button was pressed on a door to another place.</summary>
        Knock,

        /// <summary>The action button was pressed on a door inside this place.</summary>
        Inside,

        /// <summary>Standing where the game asks whether to go (the bus back, the boat), or on the way there.</summary>
        Ride,

        /// <summary>Stepping into bed.</summary>
        Bed,
    }

    /// <summary>How a walk ended.</summary>
    public enum WalkEnd
    {
        None,
        Reached,

        /// <summary>There's no way there (any more).</summary>
        NoWay,

        /// <summary>The player stopped it.</summary>
        ByPlayer,

        /// <summary>Something else did.</summary>
        Interrupted,
    }

    /// <summary>What happened, for the closing message and for testing.</summary>
    public sealed class Tally
    {
        /// <summary>Every place walked through, the one it started in first.</summary>
        public readonly List<string> Places = new();
        public int Doors, InsideDoors, Gates, Stuck, Replans;
        public bool Reached;

        /// <summary>It ended because there's no way there (and not because it was stopped), and what's in the way.</summary>
        public bool NoWay;
        public string Why = "";
        public string Ended = "";

        /// <summary>What the game said about the last door that wouldn't open.</summary>
        public string Shut = "";
        public WalkEnd How;

        /// <summary>Rides taken: the bus, the boat, minecarts.</summary>
        public int Rides;
    }

    private sealed class Run
    {
        public bool Active;
        public readonly PilotInput Input = new();
        public readonly GroundScanner Ground = new();
        public readonly MineRoute Route = new();
        public readonly List<(int X, int Y)> Path = new();
        public int PathIndex;

        /// <summary>Who: a villager by the game's name for them, or another player by number.</summary>
        public string? Villager;
        public long Player;
        public string Name = "";

        /// <summary>Set when it's a place it's going to and not a person: that place, by the game's name for it. The farm chores do that.</summary>
        public string? Target;

        /// <summary>It's part of an errand (<see cref="Items.ErrandPilot"/>): that says what's going on, and this walk says nothing.</summary>
        public bool Errand;

        /// <summary>On an errand to a tile: to stand on it, and not beside it; or beside it straight on, and not cornerwise.</summary>
        public bool OnTile, Straight;

        /// <summary>Being hurt doesn't end the walk.</summary>
        public bool Brave;

        /// <summary>Set on the way home: how long it still takes from every tile of every place. Ways are picked by it.</summary>
        public HomeField? Field;

        /// <summary>On the way home: also get into bed.</summary>
        public bool ToBed;

        /// <summary>On the way home: when a menu, a question or a cutscene was last in the way.</summary>
        public int InterruptedAt;

        /// <summary>A tile to step to first, so that the one that asks about the ride can be stepped on again.</summary>
        public Point? StepOff;

        /// <summary>On the way home: just come into this place, and the way out of it is still to be chosen.</summary>
        public bool JustIn;

        public readonly GateKeeper Gates = new();
        public GameLocation? Place;
        public PlaceGraph Graph = new();
        public readonly HashSet<Way> Shut = new();

        /// <summary>What places look like, read beforehand by whoever sent the farmer: a place with its walls already asked about is read in no time.</summary>
        public Dictionary<string, GroundScanner>? Pool;
        public readonly HashSet<(string Place, Point Door)> ShutInside = new();

        /// <summary>
        /// How far it is on foot from where one way lands to where the next one leaves: from the farmer if the first is null,
        /// to the tile to get to if the second is. Infinite if it can't be walked: they're on different sides of a cliff or a river.
        /// </summary>
        public readonly Dictionary<(Way? From, Way? To), float> Legs = new();

        /// <summary>The place where a way on couldn't be walked to (something there is in the way), or null; of several, the one nearest to the end of the way.</summary>
        public string? BlockedIn;
        public int BlockedLeft;

        /// <summary>How far every tile of a place is from where a way lands there, worked out when a route through it is checked.</summary>
        public readonly Dictionary<(string Place, int X, int Y), MineRoute> Landings = new();

        /// <summary>The same by place, each with how far the ways out are from there, as far as that's been asked.</summary>
        public readonly Dictionary<string, List<(MineRoute From, Dictionary<Way, float> Out)>> Seen = new();
        public readonly Dictionary<string, GroundScanner> Grounds = new();

        /// <summary>The place the farmer is in, while the game is still being asked about its tiles.</summary>
        public GroundScanner? Asking;

        /// <summary>Places being read for that, some each tick.</summary>
        public readonly Dictionary<string, GroundScanner> Reading = new();

        /// <summary>A route is being checked, and there was more to look at than one tick has room for: it goes on in the next.</summary>
        public bool Unfinished;
        public (string, string, Point?) CheckedFor;
        public int RouteTry;
        public List<Way>? Shortest, RouteFound;
        public (Point, int, int) RouteKnown;
        public long CheckBegan;
        public bool CheckedAny;

        public Spot Spot;
        public int LookedAt = int.MinValue / 2;

        /// <summary>The way out being taken, and where to stand for it.</summary>
        public Way? Going;
        public Point Stand;

        /// <summary>Where to stand to be with the person, and whether standing there is as near as can be got (a shop counter between).</summary>
        public Point? Goal;
        public Point GoalFor;
        public bool GoalIsNear;

        public Phase Phase;
        public int PhaseSince;
        public Point Door;
        public int Tries;

        public int YieldUntil, LastScan = int.MinValue / 2, StuckSince, StuckCount, Health, MessageSince;
        public Vector2 StuckFrom;
        public bool Dirty = true, MessageNoted;

        public Tally Tally = new();
        public readonly Func<int, int, bool> Solid;

        public Run()
        {
            MineGrid grid = Ground.Grid;
            Solid = (x, y) => !grid.IsOpen(x, y);
        }
    }

    private readonly IMonitor monitor;
    private readonly PerScreen<Run> runs = new(() => new Run());
    private bool loggedError;

    public WalkPilot(IMonitor monitor)
    {
        this.monitor = monitor;
        Instance = this;
    }

    /// <summary>Set by test tools to hear what the pilot decides, one line each. Unset in normal play.</summary>
    internal static Action<string>? Log { get; set; }

    public static WalkPilot? Instance { get; private set; }

    /// <summary>Whether a walk is on, on this screen.</summary>
    public static bool ActiveHere => Instance is not null && Instance.runs.Value.Active;

    /// <summary>What has happened on this screen's walk (the last one, if none is on).</summary>
    public Tally Report => runs.Value.Tally;

    /*********
    ** Starting and stopping
    *********/
    /// <summary>Set off to a person from the People list. Returns false, with a message on screen, if it can't.</summary>
    public bool Start(Person person) =>
        person.Player is Farmer farmer ? Start(null, farmer.UniqueMultiplayerID, person.Name) : person.Npc is NPC npc && Start(npc.Name, 0, person.Name);

    /// <summary>Set off to a villager (by the game's name for them) or to another player (by number).</summary>
    public bool Start(string? villager, long otherPlayer, string shownName)
    {
        Run run = runs.Value;
        if (!Context.IsWorldReady || Game1.currentLocation is not { } place)
            return false;
        if (FarmPilot.ActiveHere)
            return Refuse("Stop the farm chores first");
        QuestPilot.Instance?.Stop(quiet: true);
        ForagePilot.Instance?.Stop(quiet: true);
        if (run.Active)
            Finish(run, "Walking stopped", reached: false, quiet: true);
        if (MinePilot.ActiveHere)
            return Refuse("Stop the mine descent first");
        if (Game1.eventUp || Game1.isFestival())
            return Refuse("Not while something is going on");
        if (Game1.player.isRidingHorse())
            return Refuse("Get off your horse first");
        if (!PilotInput.Available || run.Input.SlotTaken)
            return Refuse("This version of the game doesn't let the mod walk for you");

        Spot spot = Whereabouts.Locate(villager, otherPlayer);
        if (spot.Problem.Length > 0 || spot.Place is null)
            return Refuse($"Can't walk to {shownName}: {(spot.Problem.Length > 0 ? spot.Problem : "nobody knows where they are")}");

        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        PlaceGraph graph = PlaceMap.Build(Game1.player);
        Point at = Game1.player.TilePoint;
        if (!ReferenceEquals(spot.Place, place) && graph.Route(place.NameOrUniqueName, at.X, at.Y, spot.Place.NameOrUniqueName) is null)
            return Refuse($"Can't walk to {shownName}: there's no way on foot to {Whereabouts.PlaceName(spot.Place)}");

        run.Villager = villager;
        run.Player = otherPlayer;
        run.Target = null;
        SetOff(run, shownName, spot, place, graph);
        Log?.Invoke($"{graph.Count} ways between places read in {(System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency:0.0} ms");
        Say($"Walking to {shownName} ({Whereabouts.PlaceName(spot.Place)}{(spot.Guess ? ", by schedule" : "")}). Esc stops it");
        return true;
    }

    /// <summary>
    /// Set off to a place, for the farm chores: into the greenhouse, out of a barn. It says nothing on
    /// screen when it ends; <see cref="Report"/> has whether it got there, and if not, why.
    /// </summary>
    public bool StartFor(GameLocation target, PlaceGraph graph, Dictionary<string, GroundScanner>? pool = null)
    {
        Run run = runs.Value;
        if (run.Active || !Context.IsWorldReady || Game1.currentLocation is not { } place || Game1.player.isRidingHorse() || !PilotInput.Available || run.Input.SlotTaken)
            return false;
        run.Villager = null;
        run.Player = 0;
        run.Target = target.NameOrUniqueName;
        SetOff(run, InASentence(Whereabouts.PlaceName(target)), new Spot(target, null, false, "", null), place, graph);
        run.Pool = pool;
        return true;
    }

    /// <summary>
    /// Set off to a tile in any place, for an errand: to beside it, or onto it. It says nothing on screen;
    /// <see cref="Report"/> has whether it got there, and if not, why.
    /// </summary>
    /// <param name="onTile">Stand on the tile, and not beside it.</param>
    /// <param name="brave">Being hurt doesn't end it: whoever sent the farmer sees to that.</param>
    /// <param name="shut">Ways already found shut, or null.</param>
    /// <param name="straight">Beside it, but not cornerwise.</param>
    public bool StartTo(GameLocation target, Point tile, bool onTile, bool straight, PlaceGraph graph, bool brave = false, IEnumerable<Way>? shut = null, Dictionary<string, GroundScanner>? pool = null)
    {
        Run run = runs.Value;
        if (run.Active || !Context.IsWorldReady || Game1.currentLocation is not { } place || Game1.player.isRidingHorse() || !PilotInput.Available || run.Input.SlotTaken)
            return false;
        run.Villager = null;
        run.Player = 0;
        run.Target = null;
        SetOff(run, InASentence(Whereabouts.PlaceName(target)), new Spot(target, tile, false, "", null), place, graph);
        run.Errand = true;
        run.OnTile = onTile;
        run.Straight = straight;
        run.Brave = brave;
        run.Pool = pool;
        if (shut is not null)
            run.Shut.UnionWith(shut);
        return true;
    }

    /// <summary>Set off to a villager, for an errand: like picking them on the People list, without a word on screen.</summary>
    /// <param name="problem">Why not, if it can't.</param>
    public bool StartToVillager(string villager, string shownName, PlaceGraph graph, out string problem)
    {
        Run run = runs.Value;
        problem = "";
        if (run.Active || !Context.IsWorldReady || Game1.currentLocation is not { } place || Game1.player.isRidingHorse() || !PilotInput.Available || run.Input.SlotTaken)
            return false;
        Spot spot = Whereabouts.Locate(villager, 0);
        if (spot.Problem.Length > 0 || spot.Place is null)
        {
            problem = spot.Problem.Length > 0 ? spot.Problem : "nobody knows where they are";
            return false;
        }
        run.Villager = villager;
        run.Player = 0;
        run.Target = null;
        SetOff(run, shownName, spot, place, graph);
        run.Errand = true;
        return true;
    }

    /// <summary>
    /// Set off home, for the way-home safeguard: to beside the bed (or into it), by whichever ways are the
    /// quickest. This walk doesn't let go: cutscenes, menus and being hurt only hold it up, and nothing but
    /// the player ends it before it's there or there's no way left. It says nothing on screen itself.
    /// </summary>
    /// <param name="ways">The ways it may take.</param>
    /// <param name="field">How long home is from everywhere, worked out over the same ways.</param>
    /// <param name="shut">Ways already found shut.</param>
    /// <param name="shutDoors">Doors inside houses already found shut.</param>
    /// <param name="busyAt">When a menu, a question or a cutscene was last in the way.</param>
    public bool StartHome(GameLocation house, Point bed, bool toBed, PlaceGraph ways, HomeField field, IEnumerable<Way> shut, IEnumerable<(string Place, Point Door)> shutDoors, int busyAt)
    {
        Run run = runs.Value;
        if (run.Active || !Context.IsWorldReady || Game1.currentLocation is not { } place || Game1.player.isRidingHorse() || !PilotInput.Available || run.Input.SlotTaken)
            return false;
        run.Villager = null;
        run.Player = 0;
        run.Target = null;
        SetOff(run, "home", new Spot(house, bed, false, "", null), place, ways);
        run.Field = field;
        run.ToBed = toBed;
        run.Ground.OverTouchTiles = true;
        run.InterruptedAt = busyAt;
        foreach (Way way in shut)
            run.Shut.Add(way);
        run.ShutInside.UnionWith(shutDoors);
        return true;
    }

    /// <summary>The ways the last walk found shut, and the doors inside houses that wouldn't open.</summary>
    public IReadOnlyCollection<Way> ShutWays => runs.Value.Shut;
    public IReadOnlyCollection<(string Place, Point Door)> ShutDoors => runs.Value.ShutInside;

    /// <summary>The way the last walk was taking, or took last.</summary>
    public Way? LastWay => runs.Value.Going;

    /// <summary>Whether the walk that's on, on this screen, is part of an errand.</summary>
    public static bool ErrandHere => Instance is not null && Instance.runs.Value is { Active: true, Errand: true };

    /// <summary>Whether the walk that's on, on this screen, is the way home.</summary>
    public static bool HomewardHere => Instance is not null && Instance.runs.Value is { Active: true, Field: not null };

    /// <summary>A place's name for the middle of a sentence: "the greenhouse", not "The greenhouse".</summary>
    internal static string InASentence(string name) =>
        name.StartsWith("The ", StringComparison.Ordinal) || name.StartsWith("A ", StringComparison.Ordinal) ? char.ToLowerInvariant(name[0]) + name.Substring(1) : name;

    private static void SetOff(Run run, string name, Spot spot, GameLocation place, PlaceGraph graph)
    {
        run.Active = true;
        run.Field = null;
        run.ToBed = false;
        run.Errand = false;
        run.OnTile = false;
        run.Straight = false;
        run.Brave = false;
        run.StepOff = null;
        run.JustIn = false;
        run.Ground.OverTouchTiles = false;
        run.Name = name;
        run.Gates.Reset();
        run.Place = place;
        run.Graph = graph;
        run.Shut.Clear();
        run.Pool = null;
        run.ShutInside.Clear();
        run.Legs.Clear();
        run.BlockedIn = null;
        run.BlockedLeft = int.MaxValue;
        run.Landings.Clear();
        run.Seen.Clear();
        run.Grounds.Clear();
        run.Reading.Clear();
        run.Unfinished = false;
        run.Shortest = run.RouteFound = null;
        run.Spot = spot;
        run.LookedAt = Game1.ticks;
        run.Going = null;
        run.Goal = null;
        run.Phase = Phase.Walk;
        run.Tries = 0;
        run.YieldUntil = 0;
        run.LastScan = int.MinValue / 2;
        run.StuckSince = 0;
        run.StuckCount = 0;
        run.MessageSince = 0;
        run.MessageNoted = false;
        run.Health = Game1.player.health;
        run.Dirty = true;
        run.Path.Clear();
        run.Ground.Reset();
        run.Asking = null;
        run.Tally = new Tally();
        run.Tally.Places.Add(place.NameOrUniqueName);
        run.Input.PlayerSteering = false;
        run.Input.Install();
    }

    /// <summary>Stop this screen's walk, if one is on.</summary>
    public void Stop(string message = "Walking stopped", bool quiet = false)
    {
        if (runs.Value.Active)
            Finish(runs.Value, message, reached: false, quiet, how: WalkEnd.ByPlayer);
    }

    /// <summary>Stop every screen's walk without a word (back at the title screen, or the day is over).</summary>
    public void Reset()
    {
        foreach (var pair in runs.GetActiveValues())
        {
            pair.Value.Active = false;
            pair.Value.Input.Remove();
        }
    }

    private static bool Refuse(string message)
    {
        Game1.addHUDMessage(new HUDMessage(message) { noIcon = true });
        return false;
    }

    private void Finish(Run run, string message, bool reached, bool quiet = false, bool noWay = false, WalkEnd how = WalkEnd.Interrupted)
    {
        run.Active = false;
        run.Input.Remove();
        run.Tally.How = reached ? WalkEnd.Reached : noWay ? WalkEnd.NoWay : how;
        run.Tally.Reached = reached;
        run.Tally.NoWay = noWay;
        run.Tally.Gates = run.Gates.Opened;
        run.Tally.Ended = message;
        if (run.Field is not null)
            Log?.Invoke($"the way home ended: {run.Tally.How}, {message}");
        else if (!quiet && run.Target is null && !run.Errand)
            Say(message);
    }

    private void Say(string message)
    {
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
        if (!run.Active)
            return;
        try
        {
            Step(run);
        }
        catch (Exception ex)
        {
            Finish(run, "Walking stopped: something went wrong", reached: false);
            if (!loggedError)
            {
                loggedError = true;
                monitor.Log($"The walk to a person hit an error and stopped. Please report this.\n{ex}", LogLevel.Error);
            }
        }
    }

    private void Step(Run run)
    {
        Farmer player = Game1.player;
        int tick = Game1.ticks;
        bool homeward = run.Field is not null;
        // The bus is driving in, or the boat: the farmer is on board, wherever the game says they stand.
        if (homeward && (Game1.freezeControls || !Game1.displayFarmer))
        {
            Hold(run, tick);
            return;
        }
        // Between two places (a farmhand's game waits for the host to send the one it's walking into): nothing to do yet.
        if (!Context.IsWorldReady || Game1.currentLocation is not { } place)
        {
            Idle(run);
            return;
        }

        // A cutscene: whatever started it wants the player's attention.
        if (Game1.eventUp)
        {
            if (homeward)
                Hold(run, tick);   // (The boat's crossing is one of these.)
            else
                Finish(run, "Walking stopped: something is happening here", reached: false);
            return;
        }

        // The game's own boxes. After a door was tried, a message is the door's answer: it's shut, and why.
        if (Game1.activeClickableMenu is DialogueBox box)
        {
            Idle(run);
            if (box.isQuestion)
            {
                if (homeward)
                {
                    Hold(run, tick);
                    AnswerForRide(run, place, box);
                }
                else if (Riding(run) && !run.Input.Installed)
                    // (Esc, as below: the question is left to the player.)
                    Finish(run, "Walking stopped", reached: false, how: WalkEnd.ByPlayer);
                else if (Riding(run) && (box.transitioning || AnswerForRide(run, place, box) || tick - run.PhaseSince < DoorWait))
                    return;
                else
                    Finish(run, "Walking stopped: the game is asking you something", reached: false);
                return;
            }
            if (run.MessageSince == 0)
            {
                run.MessageSince = tick;
                run.MessageNoted = false;
            }
            // (Only while still outside the door: a box that comes up on the far side of it is about something else.)
            if (!run.MessageNoted && run.Phase is Phase.Knock or Phase.Inside or Phase.Push && ReferenceEquals(place, run.Place))
            {
                run.MessageNoted = true;
                GiveUp(run, Tidy(box.getCurrentString()));
            }
            if (tick - run.MessageSince > MessageWait && !box.transitioning)
                box.receiveLeftClick(0, 0);
            return;
        }
        run.MessageSince = 0;
        if (Game1.activeClickableMenu is not null)
        {
            // (Esc opens the game's menu too, and takes the keys away as it does: that's the player saying stop.)
            if (homeward && (run.Input.Installed || tick - run.InterruptedAt <= 1))
                Hold(run, tick);
            else if (homeward || run.Input.Installed)
                Finish(run, "Walking stopped: a menu opened", reached: false, how: homeward ? WalkEnd.ByPlayer : WalkEnd.Interrupted);
            else
                Finish(run, "Walking stopped", reached: false, how: WalkEnd.ByPlayer);
            return;
        }
        if (Game1.fadeToBlack || Game1.globalFade || Game1.locationRequest is not null || Game1.dialogueUp || Game1.IsChatting)
        {
            Idle(run);
            return;
        }

        // While Esc is down the game drops whatever is holding keys for the player. Take that as "stop".
        if (!run.Input.Installed)
        {
            // (Esc can also have been for the menu that was just open, or to skip a cutscene.)
            if (!homeward || tick - run.InterruptedAt > AfterInterruption || !run.Input.Install())
            {
                Finish(run, "Walking stopped", reached: false, how: WalkEnd.ByPlayer);
                return;
            }
        }
        if (player.health < run.Health && !homeward && !run.Brave)
        {
            Finish(run, "Walking stopped: you were hurt", reached: false);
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
            Replan(run);
            return;
        }

        // Somewhere new: through the way that was being taken, or any other way.
        if (!ReferenceEquals(place, run.Place))
        {
            run.Place = place;
            run.Tally.Places.Add(place.NameOrUniqueName);
            if (!homeward && run.Tally.Places.Count(name => name == place.NameOrUniqueName) > MostVisits)
            {
                run.Tally.Why = "the way there kept leading back";
                Finish(run, $"Couldn't get to {run.Name}: the way there kept leading back to {Whereabouts.PlaceName(place.NameOrUniqueName)}", reached: false, noWay: run.Errand || run.Target is not null);
                return;
            }
            run.Ground.Reset();
            run.Asking = null;
            run.StuckCount = 0;
            run.LookedAt = int.MinValue / 2;
            run.StepOff = null;
            run.JustIn = true;
            if (run.Going is Way taken && taken.Kind is WayKind.Ride or WayKind.Cart)
                run.Tally.Rides++;
            Replan(run);
            Log?.Invoke($"t{tick} now in {place.NameOrUniqueName} at {player.TilePoint}");
        }
        if (run.Target == place.NameOrUniqueName)
        {
            Idle(run);
            Finish(run, $"Reached {run.Name}", reached: true);
            return;
        }
        if (!player.CanMove || player.UsingTool || player.isEating || player.freezePause > 0)
        {
            Idle(run);
            return;
        }
        // Someone who has the game set to walk still runs home.
        if (homeward && !player.running && player.Stamina > 0f && !player.bathingClothes.Value && !player.canOnlyWalk)
            player.setRunning(isRunning: true);
        if (run.Phase == Phase.Walk && run.Gates.ShutBehind(place, player))
        {
            Idle(run);
            run.Dirty = true;
            return;
        }

        // Where are they now?
        if (run.Target is null && !homeward && !(run.Errand && run.Villager is null) && tick - run.LookedAt >= LookEvery)
        {
            run.LookedAt = tick;
            Spot spot = Whereabouts.Locate(run.Villager, run.Player);
            if (spot.Problem.Length > 0 || spot.Place is null)
            {
                run.Tally.Why = spot.Problem.Length > 0 ? spot.Problem : "nobody knows where they are";
                Finish(run, $"Can't walk to {run.Name}: {run.Tally.Why}", reached: false, noWay: run.Errand);
                return;
            }
            if (!ReferenceEquals(spot.Place, run.Spot.Place))
            {
                Log?.Invoke($"{run.Name} is in {spot.Place.NameOrUniqueName} now");
                run.Going = null;
                run.Goal = null;
                run.Path.Clear();
            }
            run.Spot = spot;
        }

        // Read the place.
        Point at = player.TilePoint;
        if (run.Dirty || tick - run.LastScan >= ScanEvery)
        {
            if (!Learned(run, place, player))
            {
                Idle(run);
                return;
            }
            ReadGround(run, place, player, tick);
            run.Route.Build(run.Ground.Grid, at.X, at.Y);
            run.LastScan = tick;
            run.Dirty = false;
        }
        if (run.Phase == Phase.Walk && !run.Ground.Grid.Inside(at.X, at.Y))
        {
            // Some roads end a tile off the edge of the next map (the island's south-east one): first onto it.
            run.Input.MoveX = at.X < 0 ? 1 : at.X >= run.Ground.Grid.Width ? -1 : 0;
            run.Input.MoveY = at.Y < 0 ? 1 : at.Y >= run.Ground.Grid.Height ? -1 : 0;
            run.Dirty = true;
            return;
        }

        switch (run.Phase)
        {
            case Phase.Push:
                // Still walking into the way out: the place changes when it's taken.
                if (tick - run.PhaseSince > PushTicks || run.Going is not Way leaving)
                    GiveUp(run, "");
                else
                {
                    run.Input.MoveX = Math.Sign(leaving.X - at.X);
                    run.Input.MoveY = Math.Sign(leaving.Y - at.Y);
                }
                return;

            case Phase.Knock:
                // The door was pressed: the place changes if it opened, a message comes if it didn't.
                Idle(run);
                if (tick - run.PhaseSince > DoorWait)
                    GiveUp(run, "");
                return;

            case Phase.Inside:
                Idle(run);
                if (place.interiorDoors.TryGetValue(run.Door, out bool open) && open)
                {
                    // (It swings for a moment before it can be walked through.)
                    if (tick - run.PhaseSince < DoorSwing)
                        return;
                    run.Tally.InsideDoors++;
                    run.Phase = Phase.Walk;
                    Replan(run);
                }
                else if (tick - run.PhaseSince > DoorWait)
                    GiveUp(run, "");
                return;

            case Phase.Ride:
                // On the tile that asks. (The question is answered above, and the ride goes from there.)
                Idle(run);
                if (tick - run.PhaseSince > RideWait)
                    StepOffAndOn(run, at);
                return;

            case Phase.Bed:
                run.Input.MoveX = Math.Sign(run.Spot.Tile!.Value.X - at.X);
                run.Input.MoveY = Math.Sign(run.Spot.Tile!.Value.Y - at.Y);
                if (tick - run.PhaseSince > BedWait)
                {
                    Idle(run);
                    Finish(run, "Beside the bed", reached: true);
                }
                return;
        }

        // (A farmhand's game makes most places afresh as the farmer walks in: it's the same one all the same.)
        if (run.Spot.Place is { } ahead && !ReferenceEquals(ahead, place) && ahead.NameOrUniqueName == place.NameOrUniqueName)
            run.Spot = run.Spot with { Place = place };
        if (ReferenceEquals(run.Spot.Place, place))
            WalkUpTo(run, place, player, at, tick);
        else
            WalkOut(run, place, player, at, tick);
    }

    /// <summary>Hold no movement keys (the pilot stays in the game's input slot, to notice the player steering).</summary>
    private static void Idle(Run run)
    {
        run.Input.MoveX = 0;
        run.Input.MoveY = 0;
        run.StuckSince = 0;
    }

    /*********
    ** On the way home
    *********/
    /// <summary>Something is in the way for now: hold still until it's over.</summary>
    private static void Hold(Run run, int tick)
    {
        Idle(run);
        run.InterruptedAt = tick;
        run.LastScan = int.MinValue / 2;
    }

    /// <summary>Answer the question the walk brought up itself: the stop's name to a minecart, and on the way home "Yes" to the bus, the boat and the bed. Any other question is the player's.</summary>
    private static bool AnswerForRide(Run run, GameLocation place, DialogueBox box)
    {
        if (box.transitioning || box.responses is null)
            return false;
        string? answer = run.Phase == Phase.Bed ? "Yes"
            : run.Going is not Way way ? null
            : run.Phase == Phase.Ride ? "Yes"
            : run.Phase == Phase.Knock && way.Kind == WayKind.Cart ? PlaceMap.StopFor(place, way) : null;
        int index = answer is null ? -1 : Array.FindIndex(box.responses, response => response.responseKey == answer);
        if (index < 0)
            return false;
        run.PhaseSince = Game1.ticks;
        box.selectedResponse = index;
        box.receiveLeftClick(0, 0);
        return true;
    }

    /// <summary>Whether the walk has pressed a minecart, and what the game asks now is where to.</summary>
    private static bool Riding(Run run) => run.Active && run.Phase == Phase.Knock && run.Going is { Kind: WayKind.Cart };

    /// <summary>The same for this screen: the question on it is the walk's to answer, and not the player's.</summary>
    public static bool RidingHere => Instance is not null && Riding(Instance.runs.Value);

    /// <summary>The quickest way home from here, now that the ground can be seen: the walk to each way out, and how long it is from where that one lands.</summary>
    private bool PickWayHome(Run run, GameLocation place, Point at)
    {
        HomeField field = run.Field!;
        float best = float.PositiveInfinity;
        List<string>? options = Log is null ? null : new();
        foreach (Way way in run.Graph.From(place.NameOrUniqueName))
        {
            if (run.Shut.Contains(way) || !Reachable(run, way, out Point stand))
                continue;
            float total = run.Route.CostTo(stand.X, stand.Y) * field.TileTicks + field.After(way);
            options?.Add($"{way.To} by {way.X},{way.Y} {total:0}");
            if (total < best)
            {
                best = total;
                run.Going = way;
                run.Stand = stand;
            }
        }
        if (run.Going is not Way going)
        {
            Finish(run, "no way home from here", reached: false, noWay: true);
            return false;
        }
        // The way was planned with what this place looked like from afar. Now that it can be seen, does that still hold?
        float told = field.Ticks(place.NameOrUniqueName, at.X, at.Y);
        if (run.JustIn && best > told + Surprise)
        {
            Finish(run, $"{place.NameOrUniqueName} isn't as it looked from afar: {best:0} ticks from home, not {told:0}", reached: false, noWay: true);
            return false;
        }
        run.JustIn = false;
        run.Path.Clear();
        run.StuckCount = 0;
        if (PlaceMap.Circles(place).Count > 0)
            run.Dirty = true;
        Log?.Invoke($"t{Game1.ticks} home by {going.To}: the {going.Kind} at {going.X},{going.Y}, standing at {run.Stand}, {run.Route.CostTo(run.Stand.X, run.Stand.Y):0} tiles from {at}; {best:0} ticks from home (of {string.Join(", ", options!)})");
        return true;
    }

    /// <summary>The tile that asks about the ride only asks when it's stepped on: off it, and on again.</summary>
    private void StepOffAndOn(Run run, Point at)
    {
        run.PhaseSince = Game1.ticks;
        run.Phase = Phase.Walk;
        if (++run.Tries > 3 || !run.Route.BestSide(at.X, at.Y, straightOnly: false, out int x, out int y))
        {
            GiveUp(run, "");
            return;
        }
        run.StepOff = new Point(x, y);
        run.Path.Clear();
    }

    /// <summary>Work the way out again from where the farmer is.</summary>
    private static void Replan(Run run)
    {
        run.Going = null;
        run.Goal = null;
        run.Phase = Phase.Walk;
        run.Path.Clear();
        run.Dirty = true;
    }

    /// <summary>
    /// What was being tried didn't work: a way out that leads nowhere, a door that stayed shut. It isn't
    /// tried again on this walk, and the way is worked out afresh without it.
    /// </summary>
    /// <param name="said">What the game said about it, if it said anything.</param>
    private void GiveUp(Run run, string said)
    {
        if (run.Phase == Phase.Inside)
        {
            run.ShutInside.Add((run.Place!.NameOrUniqueName, run.Door));
            Log?.Invoke($"the door at {run.Door} stayed shut: {said}");
        }
        else if (run.Going is Way way)
        {
            run.Shut.Add(way);
            // What the game said goes for the rest of the same way: the other half of a door two tiles wide,
            // and every tile of a road the game has closed (the town on the morning of a festival).
            if (said.Length > 0)
            {
                foreach (Way other in run.Graph.From(way.From))
                {
                    if (other.Kind == way.Kind && other.To == way.To && (way.Kind == WayKind.Step || FieldPlan.Steps(other.X, other.Y, way.X, way.Y) <= 1))
                        run.Shut.Add(other);
                }
            }
            Log?.Invoke($"the way to {way.To} at {way.X},{way.Y} is shut: {said}");
        }
        if (said.Length > 0)
            run.Tally.Shut = said;
        // How long home is from everywhere was worked out with that way in it: it has to be done again.
        if (run.Field is not null)
        {
            Finish(run, "a way home is shut", reached: false, noWay: true);
            return;
        }
        run.Tally.Replans++;
        run.StuckCount = 0;
        Idle(run);
        Replan(run);
    }

    /// <summary>One line of the game's text: no line breaks, no runs of spaces.</summary>
    private static string Tidy(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "";
        var tidy = new System.Text.StringBuilder(text.Length);
        bool space = false;
        foreach (char c in text.Trim())
        {
            if (char.IsWhiteSpace(c) || c == '^')
            {
                space = true;
                continue;
            }
            if (space && tidy.Length > 0)
                tidy.Append(' ');
            space = false;
            tidy.Append(c);
        }
        return tidy.ToString();
    }

    /*********
    ** Reading the place
    *********/
    /// <summary>
    /// Ask the game about the tiles of a place before it's first read, a few rows a tick: a whole town in one go is a tick
    /// that's felt. False while there's more to ask.
    /// </summary>
    private static bool Learned(Run run, GameLocation place, Farmer player)
    {
        if (run.Ground.Knows(place))
            return true;
        // (Checking the route here has asked already, most likely.)
        if (run.Grounds.TryGetValue(place.NameOrUniqueName, out GroundScanner? seen))
            run.Ground.Learn(seen, place);
        if (run.Ground.Knows(place))
            return true;
        if (run.Asking is null)
        {
            run.Asking = new GroundScanner { OverTouchTiles = run.Ground.OverTouchTiles };
            // (Whoever sent the farmer may have asked about some of it, or all.)
            if (run.Pool?.TryGetValue(place.NameOrUniqueName, out seen) == true)
                run.Asking.Learn(seen, place);
        }
        if (!run.Asking.Prepare(place, player, GroundScanner.After(CheckBudget)))
            return false;
        run.Ground.Learn(run.Asking, place);
        run.Asking = null;
        return true;
    }

    private static void ReadGround(Run run, GameLocation place, Farmer player, int tick)
    {
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        run.Ground.Read(place, player);
        double took = (System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        if (took > 10.0)
            Log?.Invoke($"{place.NameOrUniqueName} read in {took:0.0} ms");
        MineGrid grid = run.Ground.Grid;

        // Doors inside the place. A shut one can be walked through once it's opened, at a cost; one that
        // was found locked is a wall. An open one is asked of the game afresh (what's remembered about its
        // tile is from when it was shut).
        string name = place.NameOrUniqueName;
        foreach (Point door in place.interiorDoors.Keys)
        {
            if (!grid.Inside(door.X, door.Y))
                continue;
            if (run.ShutInside.Contains((name, door)) || (run.Field is not null && !PlaceMap.Opens(place, door, Game1.player)))
                grid[door.X, door.Y] = MineGrid.Closed;
            else
                grid[door.X, door.Y] = place.interiorDoors[door] ? 0f : DoorWork;   // (an open door is a doorway)
        }
        if (run.Field is not null && run.Going is Way going)
        {
            // A magic circle is only stepped on to be taken.
            foreach ((Point circle, _) in PlaceMap.Circles(place))
            {
                if (going.Kind != WayKind.Ride || circle.X != going.X || circle.Y != going.Y)
                    grid[circle.X, circle.Y] = MineGrid.Closed;
            }
        }
        run.Ground.KeepOff(tick);
    }

    /*********
    ** To another place
    *********/
    private void WalkOut(Run run, GameLocation place, Farmer player, Point at, int tick)
    {
        if (run.Field is not null)
        {
            if (run.StepOff is Point off)
            {
                if (at == off)
                    run.StepOff = null;
                else
                    WalkTo(run, place, player, off.X, off.Y, tick, () => run.StepOff = null);
                return;
            }
            if (run.Going is null && !PickWayHome(run, place, at))
                return;
        }
        if (run.Going is null)
        {
            string here = place.NameOrUniqueName;
            GameLocation target = run.Spot.Place!;
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            List<Way>? route = CheckedRoute(run, here, at, target, player);
            double took = (System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            if (took > 2.0)
                Log?.Invoke($"route {(run.Unfinished ? "being " : "")}worked out in {took:0.0} ms");
            if (run.Unfinished)
            {
                Idle(run);
                return;
            }
            if (route is null || route.Count == 0)
            {
                if (Log is not null)
                {
                    foreach (KeyValuePair<string, GroundScanner> seen in run.Grounds)
                    {
                        int open = 0;
                        for (int y = 0; y < seen.Value.Grid.Height; y++)
                        {
                            for (int x = 0; x < seen.Value.Grid.Width; x++)
                                open += seen.Value.Grid.IsOpen(x, y) ? 1 : 0;
                        }
                        GameLocation? looked = Game1.getLocationFromName(seen.Key);
                        Log($"no way: {seen.Key} read as {seen.Value.Grid.Width} by {seen.Value.Grid.Height} with {open} open tiles, {looked?.objects.Count()} objects, "
                            + $"{looked?.terrainFeatures.Count()} terrain features, {looked?.buildings.Count} buildings, {looked?.farmers.Count} farmers; legs that can't be walked {run.Legs.Values.Count(float.IsInfinity)}");
                    }
                }
                // Why not: a door said so; or something stands in the way in a place on the route (a new farm's
                // rocks and trees can wall a cabin in); or there never was a way on foot (the desert, the island).
                string placeName = Whereabouts.PlaceName(target);
                run.Tally.Why = run.Tally.Shut.Length > 0 ? run.Tally.Shut
                    : run.BlockedIn is string wall ? $"the way is blocked in {InASentence(Whereabouts.PlaceName(wall))}" : "there's no way there on foot";
                Finish(run, run.Tally.Shut.Length > 0 ? $"Couldn't get to {run.Name}: {run.Tally.Shut}"
                    : run.BlockedIn is string blocked ? $"Can't walk to {run.Name}: the way is blocked in {Whereabouts.PlaceName(blocked)}"
                    : $"Can't walk to {run.Name}: there's no way on foot to {placeName} from here", reached: false, noWay: true);
                return;
            }

            // Of the ways beside that one that come to the same (an edge of a map is a row of them), the nearest.
            Way chosen = route[0];
            if (Log is not null)
                Log("route: " + string.Join(", ", Enumerable.Range(0, route.Count).Select(i => $"{(run.Legs.TryGetValue((i == 0 ? null : route[i - 1], route[i]), out float leg) ? leg.ToString("0.#") : "?")} to {route[i].To} at {route[i].X},{route[i].Y}")));
            string next = chosen.To;
            float best = float.PositiveInfinity;
            foreach (Way way in run.Graph.From(here))
            {
                if (run.Shut.Contains(way) || !Beside(way, chosen) || !Reachable(run, way, out Point stand))
                    continue;
                float cost = run.Route.CostTo(stand.X, stand.Y);
                if (cost < best)
                {
                    best = cost;
                    run.Going = way;
                    run.Stand = stand;
                }
            }
            if (run.Going is null)
            {
                // (It could be walked up to when the route was worked out. Something has come to stand in the way: once more, then.)
                run.Dirty = true;
                run.Tally.Replans++;
                Log?.Invoke($"no way to {next} can be reached from {at}");
                return;
            }
            run.Path.Clear();
            run.StuckCount = 0;
            Log?.Invoke($"to {next} by the {(run.Going.Value.Kind switch { WayKind.Door => "door", WayKind.Cart => "minecart", _ => "way out" })} at {run.Going.Value.X},{run.Going.Value.Y}, standing at {run.Stand} ({best:0} tiles)");
        }

        Way going = run.Going.Value;
        if (at != run.Stand)
        {
            WalkTo(run, place, player, run.Stand.X, run.Stand.Y, tick, () => GiveUp(run, ""));
            return;
        }

        if (going.Kind == WayKind.Ride)
        {
            Idle(run);
            run.Phase = Phase.Ride;
            run.PhaseSince = tick;
            return;
        }
        if (going.Kind is WayKind.Door or WayKind.Cart)
        {
            Idle(run);
            if (!MineActions.CanAct(player))
                return;
            run.Phase = Phase.Knock;
            run.PhaseSince = tick;
            if (going.Kind == WayKind.Door)
                run.Tally.Doors++;
            MineActions.Check(player, new Point(going.X, going.Y));
            return;
        }

        // A way out at the edge: walk into it.
        run.Phase = Phase.Push;
        run.PhaseSince = tick;
        run.Input.MoveX = Math.Sign(going.X - at.X);
        run.Input.MoveY = Math.Sign(going.Y - at.Y);
    }

    /// <summary>
    /// The shortest route to the place the person is in, as it really is on foot. The estimate that picks a route can't
    /// see cliffs and rivers, nor how winding a road is; so each leg of the route it picks is measured on the ground,
    /// and it's asked again with what's known now, until it gives one with every leg measured. (An estimate isn't longer
    /// than the walk: whatever it passes over is longer still.)
    /// It takes measuring whole places, so it's spread over as many ticks as that needs: until it's done,
    /// <see cref="Run.Unfinished"/> is set and what's returned means nothing.
    /// </summary>
    private List<Way>? CheckedRoute(Run run, string here, Point at, GameLocation target, Farmer player)
    {
        (string, string, Point?) question = (here, target.NameOrUniqueName, run.Spot.Tile);
        bool again = run.Unfinished && run.CheckedFor == question;
        if (!again)
        {
            run.CheckedFor = question;
            run.Shortest = null;
            run.RouteTry = 0;
            // (How far it is to the tile they're on, or from the one the farmer is on, was for another tile.)
            foreach ((Way? From, Way? To) leg in run.Legs.Keys.Where(leg => leg.From is null || leg.To is null).ToList())
                run.Legs.Remove(leg);
            MeasureFromHere(run, here, at, target);
        }
        run.Unfinished = false;
        run.CheckedAny = false;
        run.CheckBegan = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int first = run.RouteTry; run.RouteTry < RouteTries; run.RouteTry++)
        {
            if (run.RouteTry > first && CheckedEnough(run))
            {
                run.Unfinished = true;
                return null;
            }
            // (While what's known hasn't changed, neither has the route.)
            (Point, int, int) known = (at, run.Shut.Count, run.Legs.Count);
            if (!again || run.RouteKnown != known)
            {
                run.RouteFound = run.Graph.Route(here, at.X, at.Y, target.NameOrUniqueName, run.Shut.Contains, run.Spot.Tile?.X, run.Spot.Tile?.Y,
                    walked: (one, two) => run.Legs.TryGetValue((one, two), out float leg) ? leg : AtLeast(run, one, two));
                run.RouteKnown = known;
            }
            again = true;
            List<Way>? route = run.RouteFound;
            // (If they can't be got near from anywhere, it's as far as the first route goes: people move.)
            if (route is null || route.Count == 0)
                return route ?? run.Shortest;
            bool measured = true;
            for (int i = 0; i < route.Count; i++)
            {
                Way? next = i + 1 < route.Count ? route[i + 1] : null;
                if (run.Legs.ContainsKey((route[i], next)) || (next is null && run.Spot.Tile is null))
                    continue;
                float leg = MeasureLeg(run, route[i], next, player);
                if (run.Unfinished)
                    return null;
                measured = false;
                if (!float.IsInfinity(leg))
                    continue;
                if (next is null)
                    run.Shortest ??= route;
                else
                    Blocked(run, route[i].To, route.Count - i);
                Log?.Invoke($"in {route[i].To}, {(next is Way to ? to.To : $"{run.Spot.Tile}")} can't be walked to from where the way from {route[i].From} at {route[i].X},{route[i].Y} lands, at {route[i].ArriveX},{route[i].ArriveY}{Told(run, route[i])}");
                break;
            }
            if (measured)
                return route;
        }
        return run.RouteFound ?? run.Shortest;
    }

    /// <summary>The ways out of here, by the ground the farmer stands on. (That has been read already.)</summary>
    private static void MeasureFromHere(Run run, string here, Point at, GameLocation target)
    {
        foreach (Way way in run.Graph.From(here))
            run.Legs[(null, way)] = Reachable(run, way, out Point stand) ? run.Route.CostTo(stand.X, stand.Y) : float.PositiveInfinity;
        if (run.BlockedIn is null && run.Graph.Route(here, at.X, at.Y, target.NameOrUniqueName, run.Shut.Contains) is { Count: > 0 } straight && float.IsInfinity(run.Legs[(null, straight[0])]))
            Blocked(run, here, straight.Count + 1);
    }

    /// <summary>Note where the way is blocked, with so many ways to go. The nearest to the end is what's really in the way: the others are dead ends of a detour.</summary>
    private static void Blocked(Run run, string place, int left)
    {
        if (left >= run.BlockedLeft)
            return;
        run.BlockedIn = place;
        run.BlockedLeft = left;
    }

    /// <summary>
    /// How far a leg must be at the least, though it hasn't been measured. Where something else has been measured from in
    /// that place, and this way lands within reach of that, it can't be nearer than the difference; and what can't be
    /// walked to from there can't be from here either. (Or every door on the way would look like a short cut: in, and out again.)
    /// </summary>
    private static float? AtLeast(Run run, Way? from, Way? to)
    {
        if (from is not Way way || !run.Seen.TryGetValue(way.To, out List<(MineRoute From, Dictionary<Way, float> Out)>? seen))
            return null;
        float? least = to is Way next ? FieldPlan.Steps(way.ArriveX, way.ArriveY, next.X, next.Y)
            : run.Spot.Tile is Point end ? FieldPlan.Steps(way.ArriveX, way.ArriveY, end.X, end.Y) : null;
        foreach ((MineRoute landing, Dictionary<Way, float> ways) in seen)
        {
            float there = landing.CostTo(way.ArriveX, way.ArriveY);
            if (float.IsInfinity(there))
                continue;
            float on;
            if (to is Way out_)
            {
                if (!ways.TryGetValue(out_, out on))
                    ways[out_] = on = Side(landing, out_);
            }
            else if (run.Spot.Tile is Point tile)
                on = Near(landing, tile);
            else
                return least;
            if (float.IsInfinity(on))
                return on;
            least = Math.Max(least ?? 0f, on - there);
        }
        return least;
    }

    /// <summary>How far it is to beside a way out. Infinite if it can't be walked up to.</summary>
    private static float Side(MineRoute from, Way way) =>
        from.BestSide(way.X, way.Y, straightOnly: false, out int x, out int y) ? from.CostTo(x, y) : float.PositiveInfinity;

    /// <summary>
    /// How far it is from where one way lands to the next way, or to the tile to get to. The others that come to the same
    /// are noted with it: an edge of a map is a row of ways side by side, and each would look the shorter until it's measured.
    /// </summary>
    private static float MeasureLeg(Run run, Way way, Way? next, Farmer player)
    {
        float Length(MineRoute? landing, Way from, Way? to)
        {
            try
            {
                // (A place this game doesn't have, or can't read, is taken to be passable: the walk finds out when it gets there.)
                if (to is Way out_)
                    return landing is null ? FieldPlan.Steps(from.ArriveX, from.ArriveY, out_.X, out_.Y) : Side(landing, out_);
                return run.Spot.Tile is not Point end ? 0f : landing is null ? FieldPlan.Steps(from.ArriveX, from.ArriveY, end.X, end.Y) : Near(landing, end);
            }
            catch (Exception e)
            {
                Log?.Invoke($"leg in {from.To} not measured: {e}");
                return 0f;
            }
        }

        MineRoute? start = null;
        try
        {
            start = LandingOf(run, way, player);
        }
        catch (Exception e)
        {
            Log?.Invoke($"{way.To} not read: {e}");
            // (As above.)
        }
        if (run.Unfinished)
            return 0f;
        List<Way> beside = run.Graph.From(way.From).Where(other => Beside(other, way)).ToList();
        foreach (Way? to in next is Way one ? run.Graph.From(way.To).Where(other => other.To == one.To).Select(other => (Way?)other) : new Way?[] { null })
        {
            float leg = Length(start, way, to);
            foreach (Way other in beside)
            {
                int apart = FieldPlan.Steps(other.ArriveX, other.ArriveY, way.ArriveX, way.ArriveY);
                // (What can't be walked to from one tile may just be walked to from the next.)
                if (other == way)
                    run.Legs[(other, to)] = leg;
                else if (apart == 0 || !float.IsInfinity(leg))
                    run.Legs.TryAdd((other, to), leg + apart);
            }
        }
        return run.Legs[(way, next)];
    }

    /// <summary>Whether two ways are part of the same one: an edge, a wide door, the tiles of one minecart.</summary>
    private static bool Beside(Way one, Way other) =>
        one.From == other.From && one.To == other.To && one.Kind == other.Kind && FieldPlan.Steps(one.ArriveX, one.ArriveY, other.ArriveX, other.ArriveY) <= BesideReach
        && FieldPlan.Steps(one.X, one.Y, other.X, other.Y) <= BesideReach;

    /// <summary>For the trace: how much of a place can be got to from where a way lands.</summary>
    private static string Told(Run run, Way way)
    {
        if (Log is null || !run.Landings.TryGetValue((way.To, way.ArriveX, way.ArriveY), out MineRoute? landing) || !run.Grounds.TryGetValue(way.To, out GroundScanner? seen))
            return "";
        int open = 0, inReach = 0;
        for (int y = 0; y < seen.Grid.Height; y++)
        {
            for (int x = 0; x < seen.Grid.Width; x++)
            {
                if (!seen.Grid.IsOpen(x, y))
                    continue;
                open++;
                if (landing.CanReach(x, y))
                    inReach++;
            }
        }
        return $" (open there: {seen.Grid.IsOpen(way.ArriveX, way.ArriveY)}; {inReach} of the place's {open} open tiles in reach)";
    }

    /// <summary>Whether this tick has spent its time on checking a route.</summary>
    private static bool CheckedEnough(Run run) =>
        (System.Diagnostics.Stopwatch.GetTimestamp() - run.CheckBegan) * 1000.0 / System.Diagnostics.Stopwatch.Frequency >= CheckBudget;

    /// <summary>How far it is to somewhere near a tile. (Someone behind a counter is as good as reached from in front of it.) Infinite if nothing there can be walked to.</summary>
    private static float Near(MineRoute from, Point end)
    {
        float best = float.PositiveInfinity;
        for (int x = end.X - 2; x <= end.X + 2; x++)
        {
            for (int y = end.Y - 2; y <= end.Y + 2; y++)
                best = Math.Min(best, from.CostTo(x, y) + FieldPlan.Steps(x, y, end.X, end.Y));
        }
        return best;
    }

    /// <summary>
    /// What can be walked to from where a way lands. Null for a place this game doesn't have; and when there's no
    /// time left for it in this tick, which <see cref="Run.Unfinished"/> says. (Each tick gets something done.)
    /// </summary>
    private static MineRoute? LandingOf(Run run, Way way, Farmer player)
    {
        (string, int, int) landing = (way.To, way.ArriveX, way.ArriveY);
        if (run.Landings.TryGetValue(landing, out MineRoute? from))
            return from;
        if (run.Unfinished || (run.CheckedAny && CheckedEnough(run)))
        {
            run.Unfinished = true;
            return null;
        }
        if (Game1.getLocationFromName(way.To) is not { } place)
            return null;
        run.CheckedAny = true;
        if (!run.Grounds.TryGetValue(way.To, out GroundScanner? ground))
        {
            GroundScanner? shared = run.Pool?.GetValueOrDefault(way.To);
            if (!run.Reading.TryGetValue(way.To, out ground))
            {
                // (One of its own: whoever sent the farmer may be reading places too, meanwhile.)
                run.Reading[way.To] = ground = new GroundScanner();
                if (shared is not null)
                    ground.Learn(shared, place);
            }
            // (From here on, whatever finding the route has taken: or a slow one would leave nothing for this, tick after tick.)
            run.CheckBegan = System.Diagnostics.Stopwatch.GetTimestamp();
            if (!ground.Prepare(place, player, () => CheckedEnough(run)))
            {
                run.Unfinished = true;
                return null;
            }
            shared?.Learn(ground, place);
            run.Reading.Remove(way.To);
            run.Grounds[way.To] = ground;
            ground.Read(place, player);
            foreach (Point open in PlaceMap.Cleared(place))
                ground.Grid[open.X, open.Y] = 0f;
            // (Doors inside it are taken to open: that's found out at the door.)
            foreach (Point door in place.interiorDoors.Keys)
                ground.Grid[door.X, door.Y] = 0f;
            if (CheckedEnough(run))
            {
                run.Unfinished = true;
                return null;
            }
        }
        run.Landings[landing] = from = new MineRoute();
        from.Build(ground.Grid, way.ArriveX, way.ArriveY);
        if (!run.Seen.TryGetValue(way.To, out List<(MineRoute From, Dictionary<Way, float> Out)>? seen))
            run.Seen[way.To] = seen = new List<(MineRoute From, Dictionary<Way, float> Out)>();
        seen.Add((from, new Dictionary<Way, float>()));
        return from;
    }

    /// <summary>Whether a way out can be walked up to from where the farmer is, and where to stand for it.</summary>
    private static bool Reachable(Run run, Way way, out Point stand)
    {
        if (way.Kind == WayKind.Ride)
        {
            // Stood on.
            stand = new Point(way.X, way.Y);
            return run.Ground.Grid.IsOpen(way.X, way.Y) && run.Route.CanReach(way.X, way.Y);
        }
        // Beside it, straight on: a door is opened from in front, and a way out is walked into head on.
        if (run.Route.BestSide(way.X, way.Y, straightOnly: true, out int x, out int y) || run.Route.BestSide(way.X, way.Y, straightOnly: false, out x, out y))
        {
            stand = new Point(x, y);
            return run.Ground.Grid.IsOpen(x, y);
        }
        stand = default;
        return false;
    }

    /*********
    ** Up to the person
    *********/
    private void WalkUpTo(Run run, GameLocation place, Farmer player, Point at, int tick)
    {
        if (run.Spot.Tile is not Point them)
        {
            // In the place the schedule gave, and they're not to be seen.
            run.Tally.Why = "they weren't where their schedule has them";
            Finish(run, $"{run.Name} isn't here. Their place was a guess from their schedule", reached: false, noWay: run.Errand);
            return;
        }

        if (run.OnTile ? at == them : at != them && FieldPlan.Steps(at.X, at.Y, them.X, them.Y) <= 1 && (!run.Straight || at.X == them.X || at.Y == them.Y))
        {
            if (run.ToBed)
            {
                run.Phase = Phase.Bed;
                run.PhaseSince = tick;
                return;
            }
            Arrive(run, player);
            return;
        }
        if (run.Goal is Point reached && run.GoalIsNear && at == reached && run.GoalFor == them)
        {
            Arrive(run, player);
            return;
        }

        if (run.Goal is null || run.GoalFor != them)
        {
            run.GoalFor = them;
            run.GoalIsNear = false;
            // (Into a bed goes straight on: from its side.)
            if (run.OnTile && run.Ground.Grid.IsOpen(them.X, them.Y) && run.Route.CanReach(them.X, them.Y))
                run.Goal = them;
            else if (run.OnTile)
            {
                CantGetNear(run);
                return;
            }
            else if (((run.ToBed || run.Straight) && run.Route.BestSide(them.X, them.Y, straightOnly: true, out int x, out int y) && run.Ground.Grid.IsOpen(x, y))
                || (!run.Straight && run.Route.BestSide(them.X, them.Y, straightOnly: false, out x, out y) && run.Ground.Grid.IsOpen(x, y)))
                run.Goal = new Point(x, y);
            else if (AcrossACounter(run, place, them, out Point near))
            {
                run.Goal = near;
                run.GoalIsNear = true;
            }
            else
            {
                CantGetNear(run);
                return;
            }
            run.Path.Clear();
        }

        Point goal = run.Goal.Value;
        if (at == goal)
        {
            // Beside where they were a moment ago: look again.
            run.Goal = null;
            Idle(run);
            return;
        }
        WalkTo(run, place, player, goal.X, goal.Y, tick, () =>
        {
            CantGetNear(run);
        });
    }

    private void CantGetNear(Run run)
    {
        // At home, with the bed boxed in by furniture: home all the same.
        if (run.Field is not null)
            Finish(run, "In the house, but the bed can't be reached", reached: true);
        else
        {
            run.Tally.Why = run.Tally.Shut.Length > 0 ? run.Tally.Shut : "something is in the way";
            Finish(run, run.Tally.Shut.Length > 0 ? $"Couldn't get to {run.Name}: {run.Tally.Shut}" : $"Can't get to {run.Name} from here: something is in the way", reached: false, noWay: run.Errand);
        }
    }

    /// <summary>
    /// Someone who can't be stood beside, with one tile between that the game lets the player act on from
    /// the other side: a shopkeeper behind their counter. The tile on this side of it is as near as anyone gets.
    /// </summary>
    private static bool AcrossACounter(Run run, GameLocation place, Point them, out Point near)
    {
        near = default;
        float best = float.PositiveInfinity;
        (int X, int Y)[] sides = { (0, 1), (0, -1), (1, 0), (-1, 0) };
        foreach ((int dx, int dy) in sides)
        {
            int betweenX = them.X + dx, betweenY = them.Y + dy, x = them.X + dx * 2, y = them.Y + dy * 2;
            if (place.doesTileHaveProperty(betweenX, betweenY, "Action", "Buildings") is null)
                continue;
            if (!run.Ground.Grid.IsOpen(x, y) || !run.Route.CanReach(x, y))
                continue;
            float cost = run.Route.CostTo(x, y);
            if (cost < best)
            {
                best = cost;
                near = new Point(x, y);
            }
        }
        return float.IsFinite(best);
    }

    private void Arrive(Run run, Farmer player)
    {
        Idle(run);
        player.Halt();
        if (run.Spot.Who is Character who)
            player.faceGeneralDirection(who.getStandingPosition());
        else if (run is { Errand: true, OnTile: false, Spot.Tile: Point tile })
            player.faceGeneralDirection(new Vector2(tile.X * 64 + 32, tile.Y * 64 + 32));
        Finish(run, $"You've reached {run.Name}", reached: true);
    }

    /*********
    ** Walking
    *********/
    /// <summary>
    /// Walk toward a tile, opening doors inside the place that are in the way.
    /// <paramref name="cantGetThere"/> runs when there's no way, or the way keeps being blocked.
    /// </summary>
    private void WalkTo(Run run, GameLocation place, Farmer player, int x, int y, int tick, Action cantGetThere)
    {
        MineGrid grid = run.Ground.Grid;
        if (run.Path.Count == 0 || run.Path[^1] != (x, y))
        {
            run.PathIndex = 0;
            if (!grid.IsOpen(x, y) || !run.Route.PathTo(x, y, run.Path))
            {
                run.Path.Clear();
                Idle(run);
                cantGetThere();
                return;
            }
        }

        // A shut door on the way: walk up to it, and press the action button on it.
        int last = run.Path.Count - 1;
        for (int i = run.PathIndex; i < run.Path.Count; i++)
        {
            (int doorX, int doorY) = run.Path[i];
            float work = grid[doorX, doorY];
            if (work == 0f || float.IsPositiveInfinity(work))
                continue;
            Point at = player.TilePoint;
            if (FieldPlan.Steps(at.X, at.Y, doorX, doorY) <= 1)
            {
                Idle(run);
                if (!MineActions.CanAct(player))
                    return;
                if (run.Ground.Gates.Contains(new Point(doorX, doorY)))
                {
                    // (One that won't move is a fence like the rest of it.)
                    if (!run.Gates.Open(place, player, new Point(doorX, doorY)))
                    {
                        run.Ground.Avoid(new Point(doorX, doorY), int.MaxValue);
                        run.Path.Clear();
                    }
                    run.Dirty = true;
                    return;
                }
                run.Phase = Phase.Inside;
                run.PhaseSince = tick;
                run.Door = new Point(doorX, doorY);
                Log?.Invoke($"opening the door at {run.Door}");
                MineActions.Check(player, run.Door);
                return;
            }
            last = Math.Max(0, i - 1);
            break;
        }

        Box me = MonsterTracker.ToBox(player.GetBoundingBox());
        (int X, int Y) keys = Walk.Follow(me, run.Path, ref run.PathIndex, last, run.Solid, out bool offRoute);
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
        if (tick - run.StuckSince < (run.Field is not null && PushingPast(place, player) ? PushPastTicks : StuckTicks))
            return;

        // Walking into something the map didn't show (a villager, usually). Keep off the tile ahead for a while and go round.
        run.Tally.Stuck++;
        Point here = player.TilePoint;
        Log?.Invoke($"stuck at {here} holding {keys}");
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

    /// <summary>
    /// Whether it's a villager or a pet the farmer is up against. The game lets the farmer walk through one
    /// after a second and a half of pushing: the way home waits for that where any other walk goes round,
    /// since in a corridor there is no round.
    /// </summary>
    private static bool PushingPast(GameLocation place, Farmer player) =>
        place.isCollidingWithCharacter(player.nextPosition(player.FacingDirection)) is NPC npc && !npc.IsMonster;

    /*********
    ** Drawing
    *********/
    /// <summary>While a walk is on: a line at the top of the screen saying who to, where they are, and how to stop.</summary>
    public void DrawHud(SpriteBatch batch)
    {
        Run run = runs.Value;
        // (The way home has a line of its own, and so have an errand and a round of foraging.)
        if (!run.Active || run.Field is not null || run.Errand || ForagePilot.ActiveHere || QuestPilot.ActiveHere || !Context.IsWorldReady || Game1.activeClickableMenu is not null || Game1.eventUp)
            return;
        string where = run.Spot.Place is null ? "" : $"  ·  {Whereabouts.PlaceName(run.Spot.Place)}{(run.Spot.Guess ? " (by schedule)" : "")}";
        string text = run.Target is not null ? $"Farming  ·  on to {run.Name}  ·  Esc stops" : $"Walking to {run.Name}{where}  ·  Esc stops";
        TopBar.Draw(batch, text);
    }
}
