using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Junimotone.Combat;
using Junimotone.Core;
using Junimotone.Farming;
using Junimotone.Mining;
using Junimotone.People;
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

    /// <summary>How long one of the game's message boxes stays up before it's clicked away (ticks).</summary>
    private const int MessageWait = 90;

    /// <summary>What walking through a shut door inside a house costs, in tiles (it has to be opened first).</summary>
    private const float DoorWork = 3f;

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

        public readonly GateKeeper Gates = new();
        public GameLocation? Place;
        public PlaceGraph Graph = new();
        public readonly HashSet<Way> Shut = new();
        public readonly HashSet<(string Place, Point Door)> ShutInside = new();

        /// <summary>Pairs of ways that don't connect: where the first lands, the second can't be walked to.</summary>
        public readonly HashSet<(Way, Way)> Cut = new();

        /// <summary>The last place found where a way out couldn't be walked to (something there is in the way), or null.</summary>
        public string? BlockedIn;

        /// <summary>How far every tile of a place is from where a way lands there, worked out when a route through it is checked.</summary>
        public readonly Dictionary<Way, MineRoute> Landings = new();
        public readonly Dictionary<string, GroundScanner> Grounds = new();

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
    public bool StartFor(GameLocation target, PlaceGraph graph)
    {
        Run run = runs.Value;
        if (run.Active || !Context.IsWorldReady || Game1.currentLocation is not { } place || Game1.player.isRidingHorse() || !PilotInput.Available || run.Input.SlotTaken)
            return false;
        run.Villager = null;
        run.Player = 0;
        run.Target = target.NameOrUniqueName;
        SetOff(run, InASentence(Whereabouts.PlaceName(target)), new Spot(target, null, false, "", null), place, graph);
        return true;
    }

    /// <summary>A place's name for the middle of a sentence: "the greenhouse", not "The greenhouse".</summary>
    internal static string InASentence(string name) =>
        name.StartsWith("The ", StringComparison.Ordinal) || name.StartsWith("A ", StringComparison.Ordinal) ? char.ToLowerInvariant(name[0]) + name.Substring(1) : name;

    private static void SetOff(Run run, string name, Spot spot, GameLocation place, PlaceGraph graph)
    {
        run.Active = true;
        run.Name = name;
        run.Gates.Reset();
        run.Place = place;
        run.Graph = graph;
        run.Shut.Clear();
        run.ShutInside.Clear();
        run.Cut.Clear();
        run.BlockedIn = null;
        run.Landings.Clear();
        run.Grounds.Clear();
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
        run.Tally = new Tally();
        run.Tally.Places.Add(place.NameOrUniqueName);
        run.Input.PlayerSteering = false;
        run.Input.Install();
    }

    /// <summary>Stop this screen's walk, if one is on.</summary>
    public void Stop(string message = "Walking stopped", bool quiet = false)
    {
        if (runs.Value.Active)
            Finish(runs.Value, message, reached: false, quiet);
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

    private void Finish(Run run, string message, bool reached, bool quiet = false, bool noWay = false)
    {
        run.Active = false;
        run.Input.Remove();
        run.Tally.Reached = reached;
        run.Tally.NoWay = noWay;
        run.Tally.Gates = run.Gates.Opened;
        run.Tally.Ended = message;
        if (!quiet && run.Target is null)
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
        // Between two places (a farmhand's game waits for the host to send the one it's walking into): nothing to do yet.
        if (!Context.IsWorldReady || Game1.currentLocation is not { } place)
        {
            Idle(run);
            return;
        }

        // A cutscene: whatever started it wants the player's attention.
        if (Game1.eventUp)
        {
            Finish(run, "Walking stopped: something is happening here", reached: false);
            return;
        }

        // The game's own boxes. After a door was tried, a message is the door's answer: it's shut, and why.
        if (Game1.activeClickableMenu is DialogueBox box)
        {
            Idle(run);
            if (box.isQuestion)
            {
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
            Finish(run, "Walking stopped: a menu opened", reached: false);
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
            Finish(run, "Walking stopped", reached: false);
            return;
        }
        if (player.health < run.Health)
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
            run.Ground.Reset();
            run.StuckCount = 0;
            run.LookedAt = int.MinValue / 2;
            Replan(run);
            Log?.Invoke($"now in {place.NameOrUniqueName}");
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
        if (run.Phase == Phase.Walk && run.Gates.ShutBehind(place, player))
        {
            Idle(run);
            run.Dirty = true;
            return;
        }

        // Where are they now?
        if (run.Target is null && tick - run.LookedAt >= LookEvery)
        {
            run.LookedAt = tick;
            Spot spot = Whereabouts.Locate(run.Villager, run.Player);
            if (spot.Problem.Length > 0 || spot.Place is null)
            {
                Finish(run, $"Can't walk to {run.Name}: {(spot.Problem.Length > 0 ? spot.Problem : "nobody knows where they are")}", reached: false);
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
            ReadGround(run, place, player, tick);
            run.Route.Build(run.Ground.Grid, at.X, at.Y);
            run.LastScan = tick;
            run.Dirty = false;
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
        }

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
    private static void ReadGround(Run run, GameLocation place, Farmer player, int tick)
    {
        run.Ground.Read(place, player);
        MineGrid grid = run.Ground.Grid;

        // Doors inside the place. A shut one can be walked through once it's opened, at a cost; one that
        // was found locked is a wall. An open one is asked of the game afresh (what's remembered about its
        // tile is from when it was shut).
        string name = place.NameOrUniqueName;
        foreach (Point door in place.interiorDoors.Keys)
        {
            if (!grid.Inside(door.X, door.Y))
                continue;
            if (run.ShutInside.Contains((name, door)))
                grid[door.X, door.Y] = MineGrid.Closed;
            else
                grid[door.X, door.Y] = place.interiorDoors[door] ? 0f : DoorWork;   // (an open door is a doorway)
        }
        run.Ground.KeepOff(tick);
    }

    /*********
    ** To another place
    *********/
    private void WalkOut(Run run, GameLocation place, Farmer player, Point at, int tick)
    {
        if (run.Going is null)
        {
            string here = place.NameOrUniqueName;
            GameLocation target = run.Spot.Place!;
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            List<Way>? route = CheckedRoute(run, here, at, target, player);
            double took = (System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            if (took > 2.0)
                Log?.Invoke($"route worked out in {took:0.0} ms");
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
                            + $"{looked?.terrainFeatures.Count()} terrain features, {looked?.buildings.Count} buildings, {looked?.farmers.Count} farmers; cut pairs {run.Cut.Count}");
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

            // Of the ways from here to the next place, the one that's the shortest walk now that the ground can be seen.
            string next = route[0].To;
            float best = float.PositiveInfinity;
            foreach (Way way in run.Graph.From(here))
            {
                if (way.To != next || run.Shut.Contains(way))
                    continue;
                if (!Reachable(run, way, out Point stand))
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
                // None of them can be walked up to from here (a landslide, a broken bridge): not this way, then.
                foreach (Way way in run.Graph.From(here))
                {
                    if (way.To == next)
                        run.Shut.Add(way);
                }
                run.BlockedIn ??= here;
                run.Tally.Replans++;
                Log?.Invoke($"no way to {next} can be reached from {at}");
                return;
            }
            run.Path.Clear();
            run.StuckCount = 0;
            Log?.Invoke($"to {next} by the {(run.Going.Value.Kind == WayKind.Door ? "door" : "way out")} at {run.Going.Value.X},{run.Going.Value.Y}, standing at {run.Stand} ({best:0} tiles)");
        }

        Way going = run.Going.Value;
        if (at != run.Stand)
        {
            WalkTo(run, place, player, run.Stand.X, run.Stand.Y, tick, () => GiveUp(run, ""));
            return;
        }

        if (going.Kind == WayKind.Door)
        {
            Idle(run);
            if (!MineActions.CanAct(player))
                return;
            run.Phase = Phase.Knock;
            run.PhaseSince = tick;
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
    /// The shortest route to the place the person is in, with each step of it checked: inside every place
    /// on the way, the way out has to be reachable from where the way in lands. (The estimate that picks
    /// the route can't see cliffs and rivers; two ways into the same place can be on different sides of one.)
    /// Pairs that don't connect are remembered and the route worked out again without them.
    /// </summary>
    private List<Way>? CheckedRoute(Run run, string here, Point at, GameLocation target, Farmer player)
    {
        for (int attempt = 0; attempt < RouteTries; attempt++)
        {
            List<Way>? route = run.Graph.Route(here, at.X, at.Y, target.NameOrUniqueName, way => run.Shut.Contains(way), run.Spot.Tile?.X, run.Spot.Tile?.Y,
                (first, second) => run.Cut.Contains((first, second)));
            if (route is null)
                return null;
            bool sound = true;
            for (int i = 0; i + 1 < route.Count; i++)
            {
                if (Connects(run, route[i], route[i + 1], player))
                    continue;
                // Not that way out, then; and the others to the same place are asked about now, since an
                // edge of a map is a row of ways side by side that are nearly always all in reach or all out of it.
                run.BlockedIn ??= route[i].To;   // (the first is on the shortest way: the rest are detours)
                int cut = 0;
                foreach (Way other in run.Graph.From(route[i].To))
                {
                    if (other.To == route[i + 1].To && !Connects(run, route[i], other, player) && run.Cut.Add((route[i], other)))
                        cut++;
                }
                if (Log is not null && run.Landings.TryGetValue(route[i], out MineRoute? landing) && run.Grounds.TryGetValue(route[i].To, out GroundScanner? seen))
                {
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
                    Log($"in {route[i].To}, {route[i + 1].To} can't be walked to from where the way from {route[i].From} at {route[i].X},{route[i].Y} lands, at {route[i].ArriveX},{route[i].ArriveY} "
                        + $"(open there: {seen.Grid.IsOpen(route[i].ArriveX, route[i].ArriveY)}; {inReach} of the place's {open} open tiles in reach; {cut} ways out ruled out)");
                }
                sound = false;
                break;
            }
            if (sound)
                return route;
        }
        return null;
    }

    /// <summary>Whether, having come into a place by one way, the next way can be walked up to.</summary>
    private static bool Connects(Run run, Way first, Way second, Farmer player)
    {
        try
        {
            if (!run.Landings.TryGetValue(first, out MineRoute? from))
            {
                GameLocation? place = Game1.getLocationFromName(first.To);
                if (place is null)
                    return true;
                if (!run.Grounds.TryGetValue(first.To, out GroundScanner? ground))
                {
                    run.Grounds[first.To] = ground = new GroundScanner();
                    ground.Read(place, player);
                    // (Doors inside it are taken to open: that's found out at the door.)
                    foreach (Point door in place.interiorDoors.Keys)
                        ground.Grid[door.X, door.Y] = 0f;
                }
                run.Landings[first] = from = new MineRoute();
                from.Build(ground.Grid, first.ArriveX, first.ArriveY);
            }
            return from.BestSide(second.X, second.Y, straightOnly: false, out _, out _);
        }
        catch (Exception)
        {
            // A place that can't be read is taken to be passable: the walk finds out when it gets there.
            return true;
        }
    }

    /// <summary>Whether a way out can be walked up to from where the farmer is, and where to stand for it.</summary>
    private static bool Reachable(Run run, Way way, out Point stand)
    {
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
            Finish(run, $"{run.Name} isn't here. Their place was a guess from their schedule", reached: false);
            return;
        }

        if (at != them && FieldPlan.Steps(at.X, at.Y, them.X, them.Y) <= 1)
        {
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
            if (run.Route.BestSide(them.X, them.Y, straightOnly: false, out int x, out int y) && run.Ground.Grid.IsOpen(x, y))
                run.Goal = new Point(x, y);
            else if (AcrossACounter(run, place, them, out Point near))
            {
                run.Goal = near;
                run.GoalIsNear = true;
            }
            else
            {
                Finish(run, run.Tally.Shut.Length > 0 ? $"Couldn't get to {run.Name}: {run.Tally.Shut}" : $"Can't get to {run.Name} from here: something is in the way", reached: false);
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
            Finish(run, run.Tally.Shut.Length > 0 ? $"Couldn't get to {run.Name}: {run.Tally.Shut}" : $"Can't get to {run.Name} from here: something is in the way", reached: false);
        });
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
        if (tick - run.StuckSince < StuckTicks)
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

    /*********
    ** Drawing
    *********/
    /// <summary>While a walk is on: a line at the top of the screen saying who to, where they are, and how to stop.</summary>
    public void DrawHud(SpriteBatch batch)
    {
        Run run = runs.Value;
        if (!run.Active || !Context.IsWorldReady || Game1.activeClickableMenu is not null || Game1.eventUp)
            return;
        string where = run.Spot.Place is null ? "" : $"  ·  {Whereabouts.PlaceName(run.Spot.Place)}{(run.Spot.Guess ? " (by schedule)" : "")}";
        string text = run.Target is not null ? $"Farming  ·  on to {run.Name}  ·  Esc stops" : $"Walking to {run.Name}{where}  ·  Esc stops";
        SpriteFont font = Game1.smallFont;
        Vector2 size = font.MeasureString(text);
        const int edge = 24, clock = 316;
        int width = (int)size.X + edge * 2, height = (int)size.Y + edge * 2;
        int x = Math.Max(8, Math.Min((Game1.uiViewport.Width - width) / 2, Game1.uiViewport.Width - clock - width));
        IClickableMenu.drawTextureBox(batch, x, 12, width, height, Color.White);
        Utility.drawTextWithShadow(batch, text, font, new Vector2(x + edge, 12 + edge), Game1.textColor, 1f, 0.1f);
    }
}
