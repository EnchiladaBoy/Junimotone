using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Junimotone.Core;
using Junimotone.Farming;
using Junimotone.Fishing;
using Junimotone.Items;
using Junimotone.Mining;
using Junimotone.People;
using Junimotone.Walking;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Buffs;
using StardewValley.Locations;
using StardewValley.Menus;
using StardewValley.Objects;
using StardewValley.Tools;

namespace Junimotone.Homing;

/// <summary>
/// The way-home safeguard. Late in the day it knows, from second to second, how long the quickest way home
/// takes from where the farmer stands (<see cref="HomeField"/>), and when only that and the time the player
/// wants to spare are left before 2am (<see cref="HomeRules"/>), it says so and takes the farmer home.
/// <para>
/// It drives the pilots there are: the mine descent's way out of the mines, the walk between places. Its
/// own part is deciding when, picking the way, and not letting go: a cutscene, a menu, a monster or a
/// blocked road holds it up and it starts again. Only the player calls it off (Esc, or its key).
/// </para>
/// </summary>
internal sealed class HomePilot
{
    /*********
    ** Tuning
    *********/
    /// <summary>From when on the way home is kept track of. The longest there is takes a few hours.</summary>
    private const int WatchFrom = 1800;

    /// <summary>How often the time to go is looked at (ticks).</summary>
    private const int LookEvery = 30;

    /// <summary>How long the map of the way home is good for (ticks: half an hour on the clock).</summary>
    private const int MapAge = 3 * HomeRules.TenMinutes;

    /// <summary>How long one tick may be spent on that map, in milliseconds: with time to spare, and once it's needed.</summary>
    private const double Calm = 1.0, Hurry = 6.0;

    /// <summary>How long to wait before trying again when something got in the way (ticks).</summary>
    private const int TryAgain = 30;

    /// <summary>In co-op, where the clock runs on behind a menu: how long an open one is left alone (ticks).</summary>
    private const int MenuPatience = 600;

    /// <summary>What taking each kind of way lasts, in ticks: from standing at it to being able to walk on the other side.</summary>
    private const float StepTicks = 70f, DoorTicks = 75f, CartTicks = 130f, BusTicks = 900f, BoatTicks = 1000f, MagicTicks = 130f;

    /// <summary>Landing a fish that's on the hook, getting off a horse, and the two ways of being there at once (ticks).</summary>
    private const float FishTicks = 600f, HorseTicks = 60f, SceptreTicks = 160f, TotemTicks = 270f;

    /// <summary>How much quicker the Return Scepter has to be than walking to be taken out (ticks).</summary>
    private const float SceptreGain = 240f;

    /// <summary>Having found no way that many times in one place, it's taken to be so.</summary>
    private const int NoWayLimit = 5;

    /// <summary>How long a way that wouldn't let the farmer through is left out (ticks).</summary>
    private const int ShutFor = 1800;

    /// <summary>One floor of the volcano on the way down it, when there's nothing better to go by (ticks).</summary>
    private const float VolcanoFloor = 1500f;

    /// <summary>How near a monster has to be for the weapon to be taken out (pixels).</summary>
    private const float WeaponRange = 10 * 64f;

    public enum Stage
    {
        /// <summary>There's time.</summary>
        Watch,

        /// <summary>The player has been told, and has a moment to call it off.</summary>
        Notice,

        /// <summary>On the way.</summary>
        Going,

        /// <summary>Taken home.</summary>
        Home,

        /// <summary>Called off for tonight.</summary>
        Out,
    }

    private enum Errand { None, Walk, Mine, Warp }

    /// <summary>How the farmer gets home.</summary>
    public enum By { Foot, Sceptre, Totem, Nothing }

    /// <summary>One look at how long home is from here.</summary>
    /// <param name="Way">What it goes by.</param>
    /// <param name="Quickest">The shortest it can take, in ticks.</param>
    /// <param name="Allowed">What's reckoned with: that, and the allowance for what gets in the way.</param>
    /// <param name="OnFoot">The same for walking, whatever it goes by.</param>
    public readonly record struct Trip(By Way, float Quickest, float Allowed, float OnFoot);

    /// <summary>What happened, for the closing message and for testing.</summary>
    public sealed class Tally
    {
        public Trip Promised;
        public int SetOffTick, SetOffTime, HomeTick, HomeTime, MapsMade, Walks, NoWays, Errors, Circles;
        public float LeftAtStart, SlowestMs, MapMs;
        public int MapPlaces, MapTicks;
        public bool ByKey, Late;
        public string Ended = "";
        public readonly List<string> Said = new();
        public readonly List<string> Places = new();
    }

    /// <summary>The way home from everywhere, as it was when it was worked out.</summary>
    private sealed class Map
    {
        public PlaceGraph Ways = null!;
        public HomeField Field = null!;
        public GameLocation House = null!;
        public Point Bed;
        public int Tick;
        public double Ms;

        /// <summary>The places still to be read before the way through them is worked out.</summary>
        public readonly Queue<string> Unread = new();
    }

    private sealed class Run
    {
        public Stage Stage;
        public Errand Errand;
        public Map? Now, Next;
        public readonly Dictionary<string, GroundScanner> Grounds = new();

        /// <summary>The places this screen's farmer has been in today.</summary>
        public readonly HashSet<string> Seen = new();

        /// <summary>Ways found shut, and until when they're taken to be: someone standing in a doorway moves on.</summary>
        public readonly Dictionary<Way, int> Shut = new();
        public readonly HashSet<(string Place, Point Door)> ShutDoors = new();

        /// <summary>How often each place has been come into on this way home: twice is a detour, more is going round in circles.</summary>
        public readonly Dictionary<string, int> Visits = new();
        public Trip Trip;
        public bool Known;
        public int LookedAt = int.MinValue / 2, Noticed, NoticeLeft, NextTry, MenuSince, NoWaysHere;
        public int BusyAt = int.MinValue / 2;   // the last tick a menu or a cutscene had the game
        public bool BoatInstead;   // the house on the island is out of reach: home is the one on the farm
        public string NoWayIn = "", WarnedIn = "";
        public bool LastCall;

        /// <summary>Has been brought home once tonight. Someone who goes out again after that knows what time it is: only the least spare time is kept.</summary>
        public bool Been;

        /// <summary>The time on the clock, and how many ticks this screen has seen it stand there.</summary>
        public int ClockTime;
        public float ClockTicks;

        /// <summary>The mine floor's way up was last looked for then, and was that far.</summary>
        public int FloorLookedAt = int.MinValue / 2;
        public GameLocation? Floor;
        public float FloorTiles;
        /// <summary>How many rows the toolbar has been turned to get at a weapon or a meal.</summary>
        public int RowsTurned;
        public readonly List<Food> Foods = new();
        public GameLocation? WarpFrom;
        public int WarpUntil;
        public Tally Tally = new();

        public void Forget()
        {
            Stage = Stage.Watch;
            Errand = Errand.None;
            Now = Next = null;
            Grounds.Clear();
            Shut.Clear();
            ShutDoors.Clear();
            Visits.Clear();
            Known = false;
            LookedAt = FloorLookedAt = int.MinValue / 2;
            NoWaysHere = 0;
            NoWayIn = WarnedIn = "";
            LastCall = Been = false;
            Floor = WarpFrom = null;
            MenuSince = NextTry = 0;
            BoatInstead = false;
        }
    }

    private readonly Func<ModConfig> getConfig;
    private readonly IMonitor monitor;
    private readonly PerScreen<Run> runs = new(() => new Run());
    private bool loggedError;

    public HomePilot(Func<ModConfig> getConfig, IMonitor monitor)
    {
        this.getConfig = getConfig;
        this.monitor = monitor;
        Instance = this;
    }

    public static HomePilot? Instance { get; private set; }

    /// <summary>Set by test tools to hear what's decided, one line each. Unset in normal play.</summary>
    internal static Action<string>? Log { get; set; }

    /// <summary>Whether the farmer on this screen is being taken home.</summary>
    public static bool GoingHere => Instance is not null && Instance.runs.Value.Stage == Stage.Going;

    /// <summary>Where this screen's farmer stands with it.</summary>
    public Stage StageHere => runs.Value.Stage;

    /// <summary>How long home is from where this screen's farmer is, or null while that isn't known.</summary>
    public Trip? Estimate => runs.Value.Known ? runs.Value.Trip : null;

    /// <summary>What has happened on this screen's way home (the last one, if none is on).</summary>
    public Tally Report => runs.Value.Tally;

    private static HomeSettings Settings(ModConfig config) => config.Home;

    /*********
    ** What the player does
    *********/
    /// <summary>The key: go home now; or, when about to be taken home or on the way, stay out.</summary>
    public void Toggle()
    {
        Run run = runs.Value;
        if (run.Stage is Stage.Notice or Stage.Going)
            CallOff(run);
        else
            GoNow();
    }

    /// <summary>Go home now, whatever the time. False, with a message, if that can't be.</summary>
    public bool GoNow()
    {
        Run run = runs.Value;
        if (run.Stage == Stage.Going)
            return true;
        if (!Context.IsWorldReady || Game1.currentLocation is null)
            return false;
        if (Game1.eventUp || Game1.isFestival() || Game1.currentMinigame is not null)
            return Refuse("Not while something is going on");
        if (!PilotInput.Available)
            return Refuse("This version of the game doesn't let the mod walk for you");
        run.NoWaysHere = 0;
        run.Now = null;   // (as things are now, not as they were a while ago)
        Begin(run, byKey: true);
        Say(run, $"Going home. {Stopper()} stops it");
        return true;
    }

    /// <summary>Leave the farmer be for tonight.</summary>
    public void CallOff() => CallOff(runs.Value);

    private void CallOff(Run run)
    {
        if (run.Stage is not (Stage.Notice or Stage.Going))
            return;
        bool byKey = run.Tally.ByKey && run.Stage == Stage.Going;
        LetGo(run);
        // (Sent home early by the key and stopped again: the safeguard still has the evening to come.)
        run.Stage = byKey && !Due(run) ? Stage.Watch : Stage.Out;
        run.Tally.Ended = "called off";
        Say(run, run.Stage == Stage.Out ? "Staying out. You won't be taken home tonight" : "Stopped going home");
    }

    /// <summary>Stop whatever is walking the farmer for this.</summary>
    private static void LetGo(Run run)
    {
        if (run.Errand == Errand.Walk && WalkPilot.HomewardHere)
            WalkPilot.Instance!.Stop(quiet: true);
        else if (run.Errand == Errand.Mine && MinePilot.ActiveHere)
            MinePilot.Instance!.Stop("Mine descent stopped");
        run.Errand = Errand.None;
    }

    /// <summary>A new day, or back at the title screen: every screen starts afresh.</summary>
    public void Reset()
    {
        foreach (var pair in runs.GetActiveValues())
        {
            pair.Value.Forget();
            pair.Value.Seen.Clear();
        }
    }

    /// <summary>
    /// Begin a map once as the day begins, and forget it again: the first time takes a few hundredths of a
    /// second, which shows in the evening and doesn't in the morning's fade.
    /// </summary>
    public void Warm()
    {
        try
        {
            if (!Settings(getConfig()).Enabled || Game1.player is not { } player || Game1.currentLocation is null)
                return;
            Run run = runs.Value;
            Chart(run, player, Game1.ticks);
            run.Grounds.Clear();
            run.Tally = new Tally();
        }
        catch (Exception ex)
        {
            monitor.Log($"The ways home couldn't be listed ahead of time: {ex.Message}", LogLevel.Trace);
        }
    }

    private bool Refuse(string message)
    {
        Game1.addHUDMessage(new HUDMessage(message) { noIcon = true });
        return false;
    }

    private void Say(Run run, string message, string? sound = null)
    {
        Game1.addHUDMessage(new HUDMessage(message) { noIcon = true });
        monitor.Log(message, LogLevel.Info);
        run.Tally.Said.Add(message);
        if (sound is not null)
            Game1.playSound(sound);
    }

    private string Key() => getConfig().HomeKey.IsBound ? getConfig().HomeKey.ToString() : "";

    private string Stopper() => Key() is { Length: > 0 } key ? $"Esc or {key}" : "Esc";

    /*********
    ** Each tick
    *********/
    /// <summary>Once a tick, before the game reads its input and before the other pilots take their turn.</summary>
    public void Update()
    {
        Run run = runs.Value;
        if (!Context.IsWorldReady || Game1.player is not { } player || Game1.newDay || player.passedOut)
            return;
        try
        {
            KeepTime(run);
            if (Game1.currentLocation is { } here)
                run.Seen.Add(here.NameOrUniqueName);
            Step(run, player);
        }
        catch (Exception ex)
        {
            // Not letting go also means not giving up over a mistake of its own: start again from nothing.
            run.Tally.Errors++;
            LetGo(run);
            run.Now = run.Next = null;
            run.Grounds.Clear();
            run.NextTry = Game1.ticks + TryAgain * 2;
            if (!loggedError)
            {
                loggedError = true;
                monitor.Log($"The way home hit an error, and starts again. Please report this.\n{ex}", LogLevel.Error);
            }
        }
    }

    /// <summary>How far into the ten minutes on the clock it is. The host's game counts that itself; a farmhand's only hears of each ten minutes as they come.</summary>
    private static void KeepTime(Run run)
    {
        if (Game1.timeOfDay != run.ClockTime)
        {
            run.ClockTime = Game1.timeOfDay;
            run.ClockTicks = 0f;
        }
        else
            run.ClockTicks++;
        if (Game1.IsMasterGame)
            run.ClockTicks = Game1.gameTimeInterval / 16f;
    }

    private static float TicksLeft(Run run) => HomeRules.TicksLeft(Game1.timeOfDay, run.ClockTicks);

    private int Spare(Run run) => run.Been ? HomeSettings.LeastSpare : Settings(getConfig()).SpareMinutes;

    private bool Due(Run run) => run.Known && HomeRules.Judge(TicksLeft(run), run.Trip.Allowed, Spare(run)) != HomeCall.Wait;

    private void Step(Run run, Farmer player)
    {
        HomeSettings settings = Settings(getConfig());
        int tick = Game1.ticks;
        if (Game1.currentLocation is not { } place)
            return;
        switch (run.Stage)
        {
            case Stage.Watch:
                if (settings.Enabled && PilotInput.Available && !Paused)
                    Watch(run, player, place, tick);
                break;

            case Stage.Notice:
                if (!settings.Enabled || AtHome(player, place))
                {
                    run.Stage = Stage.Watch;   // got there without help
                    break;
                }
                if (!Free(place) || Paused)
                    break;
                // (Whatever the farmer is doing goes on meanwhile, and may lead further away: so it keeps looking.)
                Look(run, player, place, tick, Hurry);
                FishingLoop.NoNewCast();
                run.Noticed++;
                run.NoticeLeft = run.Known && run.Trip.Way != By.Nothing
                    ? HomeRules.NoticeLeft(run.Noticed, TicksLeft(run), run.Trip.Allowed, Spare(run))
                    : Math.Max(0, HomeRules.Notice - run.Noticed);
                if (run.NoticeLeft == 0)
                    Begin(run, byKey: false);
                break;

            case Stage.Going:
                Go(run, player, place, settings, tick);
                break;

            case Stage.Home:
                if (!AtHome(player, place) && Free(place))
                    run.Stage = Stage.Watch;
                break;

            case Stage.Out:
                // Called off. One more word when it's really now or never.
                if (!run.LastCall && settings.Enabled && Game1.timeOfDay >= WatchFrom && Free(place) && !AtHome(player, place))
                {
                    Look(run, player, place, tick, Calm);
                    if (run.Known && run.Trip.Way != By.Nothing && TicksLeft(run) <= run.Trip.Allowed + HomeRules.Notice)
                    {
                        run.LastCall = true;
                        Say(run, $"Last chance to be home by 2:00am: it takes about {Minutes(run.Trip.Allowed)}{(Key() is { Length: > 0 } key ? $". {key} takes you" : "")}", "newRecipe");
                    }
                }
                break;
        }
    }

    /// <summary>Whether a menu has the clock standing still (alone; with others it runs on, and it does behind the fishing bar).</summary>
    private static bool Paused => !Game1.IsMultiplayer && Game1.activeClickableMenu is not (null or BobberBar);

    /// <summary>Whether the game is being played, and not a cutscene, a festival or a minigame.</summary>
    private static bool Free(GameLocation place) => !Game1.eventUp && !Game1.isFestival() && Game1.currentMinigame is null && Game1.locationRequest is null && !Game1.fadeToBlack && !Game1.freezeControls && Game1.displayFarmer;

    /// <summary>Whether the farmer is going somewhere, by the player's keys or for one of the mod's other helpers.</summary>
    private static bool OnTheMove(Farmer player) =>
        player.isMoving() || WalkPilot.ActiveHere || FarmPilot.ActiveHere || ErrandPilot.ActiveHere || MinePilot.ActiveHere;

    /*********
    ** Before it's time
    *********/
    private void Watch(Run run, Farmer player, GameLocation place, int tick)
    {
        if (Game1.timeOfDay < WatchFrom || Game1.timeOfDay >= HomeRules.PassOut || !Free(place) || AtHome(player, place))
            return;
        if (!Look(run, player, place, tick, Calm))
            return;

        float left = TicksLeft(run);
        if (run.Trip.Way == By.Nothing)
        {
            // Nothing leads home from here. Say so once in each place, while there's time to do something about it.
            if (left <= HomeRules.Trip(0) + (Spare(run) + 120) * HomeRules.TenMinutes / 10f && run.WarnedIn != place.NameOrUniqueName)
            {
                run.WarnedIn = place.NameOrUniqueName;
                Say(run, $"It's {Clock(Game1.timeOfDay)}, and there's no way home from here that can be walked for you. Start back yourself", "newRecipe");
            }
            return;
        }
        switch (HomeRules.Judge(left, run.Trip.Allowed, Spare(run), OnTheMove(player)))
        {
            case HomeCall.Go:
                run.Stage = Stage.Notice;
                run.Noticed = 0;
                run.NoticeLeft = HomeRules.Notice;
                run.Tally = new Tally();
                Say(run, $"It's {Clock(Game1.timeOfDay)}, and home is about {Minutes(run.Trip.Allowed)} away. Time to go", "newRecipe");
                break;

            case HomeCall.GoNow:
                run.Tally = new Tally();
                Say(run, $"It's {Clock(Game1.timeOfDay)}, and home is about {Minutes(run.Trip.Allowed)} away. Going now. {Stopper()} stops it", "newRecipe");
                Begin(run, byKey: false, kept: true);
                break;
        }
    }

    /// <summary>Bring what's known about the trip up to date. False while it isn't known yet.</summary>
    private bool Look(Run run, Farmer player, GameLocation place, int tick, double budget)
    {
        Grow(run, player, tick, budget);
        if (run.Now is null)
            return false;
        if (tick - run.LookedAt >= LookEvery)
        {
            run.LookedAt = tick;
            run.Trip = Measure(run, run.Now, player, place, tick);
            run.Known = true;
        }
        return run.Known;
    }

    /*********
    ** How long it takes
    *********/
    private Trip Measure(Run run, Map map, Farmer player, GameLocation place, int tick)
    {
        float extra = player.isRidingHorse() ? HorseTicks : 0f;
        if (player.UsingTool && player.CurrentTool is FishingRod)
            extra += FishTicks;

        float walk;
        float? floor = null;
        if (place is MineShaft mine)
        {
            (string outside, Point at) = OutOf(mine);
            walk = map.Field.Ticks(outside, at.X, at.Y) + StepTicks;
            if (!ReferenceEquals(run.Floor, mine) || tick - run.FloorLookedAt > 120)
            {
                run.Floor = mine;
                run.FloorLookedAt = tick;
                run.FloorTiles = MinePilot.Instance?.TilesToLadderUp(mine, player) ?? float.PositiveInfinity;
            }
            floor = run.FloorTiles * map.Field.TileTicks;
        }
        else
        {
            Point at = player.TilePoint;
            walk = map.Field.Ticks(place.NameOrUniqueName, at.X, at.Y);
        }
        float quickest = walk + (floor is float up && float.IsFinite(up) ? up : 0f) + extra;
        float onFoot = HomeRules.Trip(walk, floor) + extra;
        var trip = new Trip(float.IsFinite(walk) ? By.Foot : By.Nothing, quickest, onFoot, onFoot);

        // The Return Scepter costs nothing to use: whenever it's quicker.
        if (Sceptre(player) is not null)
        {
            Point door = Utility.getHomeOfFarmer(player).getFrontDoorSpot();
            float sceptre = SceptreTicks + extra + map.Field.Ticks("Farm", door.X, door.Y);
            if (sceptre + SceptreGain < onFoot)
                return new Trip(By.Sceptre, sceptre, HomeRules.Trip(sceptre), onFoot);
        }
        // A warp totem is used up: only when there's no other way to be home in time.
        if (Settings(getConfig()).UseTotem && Totem(player) is not null && HomeRules.TooLateOnFoot(TicksLeft(run), onFoot))
        {
            Point lands = TotemLanding();
            float totem = TotemTicks + extra + map.Field.Ticks("Farm", lands.X, lands.Y);
            if (totem < onFoot)
                return new Trip(By.Totem, totem, HomeRules.Trip(totem), onFoot);
        }
        return trip;
    }

    /// <summary>Where the ladder up out of a mine floor comes out (the game's own answer to "Leave").</summary>
    private static (string Place, Point At) OutOf(MineShaft mine) =>
        mine.mineLevel == MineShaft.quarryMineShaft ? ("Mine", new Point(67, 10))
        : mine.mineLevel > MineShaft.bottomOfMineLevel ? ("SkullCave", new Point(3, 4)) : ("Mine", new Point(23, 8));

    private static float Hop(Way way) => way.Kind switch
    {
        WayKind.Door => DoorTicks,
        WayKind.Cart => CartTicks,
        WayKind.Ride => way.To switch { "BusStop" => BusTicks, "BoatTunnel" => BoatTicks, _ => MagicTicks },
        _ => StepTicks + PlaceMap.VolcanoFloors(way) * VolcanoFloor,
    };

    /// <summary>In a swimsuit nobody runs.</summary>
    private static float Pace(string place) => place.StartsWith("BathHouse", StringComparison.Ordinal) && place != "BathHouse_Entry" ? 2.5f : 1f;

    /// <summary>The farmer's speed without what wears off: the coffee may be gone before the walk is over.</summary>
    private static float Speed(Farmer player)
    {
        float speed = player.Stamina <= 0f ? 2f : 5f;
        speed += player.addedSpeed;
        foreach (Buff buff in player.buffs.AppliedBuffs.Values)
        {
            if (buff.millisecondsDuration != Buff.ENDLESS)
                speed -= buff.effects.Speed.Value;
        }
        return Math.Max(1f, speed);
    }

    /*********
    ** The map of the way home
    *********/
    /// <summary>Keep the map up to date, a little each tick: a new one is worked out behind the one in use.</summary>
    private void Grow(Run run, Farmer player, int tick, double budget)
    {
        if (run.Next is null)
        {
            bool good = run.Now is Map now && tick - now.Tick < MapAge && Math.Abs(now.Field.TileTicks - HomeRules.TileTicks(Speed(player))) < 0.3f && ReferenceEquals(now.House, HouseFor(run, player));
            if (good)
                return;
            run.Next = Chart(run, player, tick);
        }
        Map next = run.Next;
        long began = Stopwatch.GetTimestamp();
        double Spent() => (Stopwatch.GetTimestamp() - began) * 1000.0 / Stopwatch.Frequency;
        bool Over() => Spent() >= budget;
        string doing = "the way";
        while (!Over() && next.Unread.TryPeek(out string? unread))
        {
            doing = unread;
            if (Prepare(run, unread, player, Over))
                next.Unread.Dequeue();
        }
        bool done = next.Unread.Count == 0 && !Over() && next.Field.Grow(Over);
        double spent = Spent();
        next.Ms += spent;
        if (spent > run.Tally.SlowestMs)
        {
            run.Tally.SlowestMs = (float)spent;
            Log?.Invoke($"t{tick} the longest tick so far: {spent:0.0} ms, at {doing}");
        }
        if (!done)
            return;
        if (next.House is IslandFarmHouse && Game1.currentLocation is { } here && float.IsInfinity(next.Field.Ticks(here.NameOrUniqueName, player.TilePoint.X, player.TilePoint.Y)))
        {
            // The house on the island can't be got to from here. There's always the boat.
            run.BoatInstead = true;
            run.Next = null;
            return;
        }
        run.Now = next;
        run.Next = null;
        run.LookedAt = int.MinValue / 2;
        run.Tally.MapsMade++;
        run.Tally.MapMs = (float)next.Ms;
        run.Tally.MapPlaces = next.Field.Places;
        run.Tally.MapTicks = tick - next.Tick;
        Log?.Invoke($"t{tick} way home worked out through {next.Field.Places} places in {next.Ms:0.0} ms over {tick - next.Tick} ticks");
    }

    private Map Chart(Run run, Farmer player, int tick)
    {
        long began = Stopwatch.GetTimestamp();
        foreach (Way way in run.Shut.Where(pair => tick >= pair.Value).Select(pair => pair.Key).ToList())
            run.Shut.Remove(way);
        GameLocation house = HouseFor(run, player);
        PlaceGraph ways = PlaceMap.BuildHome(player, house);
        var field = new HomeField(ways, name => Ground(run, name, player), Hop, HomeRules.TileTicks(Speed(player)), run.Shut.ContainsKey, Pace);
        (Point bed, bool found) = BedIn(house, player);
        int seeds = 0;
        if (found && Ground(run, house.NameOrUniqueName, player) is { } rooms)
        {
            for (int i = 0; i < 9; i++)
            {
                if (i == 4 || !rooms.IsOpen(bed.X + i % 3 - 1, bed.Y + i / 3 - 1))
                    continue;
                field.Seed(house.NameOrUniqueName, bed.X + i % 3 - 1, bed.Y + i / 3 - 1);
                seeds++;
            }
        }
        if (seeds == 0)
        {
            // No bed to be found, or none that can be got to: inside the door, then.
            Point entry = Entry(house);
            bed = entry;
            for (int i = 0; i < 9; i++)
                field.Seed(house.NameOrUniqueName, entry.X + i % 3 - 1, entry.Y + i / 3 - 1);
        }
        var map = new Map { Ways = ways, Field = field, House = house, Bed = bed, Tick = tick };
        foreach (string name in ways.All.SelectMany(way => new[] { way.From, way.To }).Distinct())
            map.Unread.Enqueue(name);
        map.Ms = (Stopwatch.GetTimestamp() - began) * 1000.0 / Stopwatch.Frequency;
        if (map.Ms > run.Tally.SlowestMs)
        {
            run.Tally.SlowestMs = (float)map.Ms;
            Log?.Invoke($"t{tick} the longest tick so far: {map.Ms:0.0} ms, listing the ways");
        }
        return map;
    }

    private static GameLocation? Place(string name) => Game1.currentLocation?.NameOrUniqueName == name ? Game1.currentLocation : Game1.getLocationFromName(name);

    private static GroundScanner Scanner(Run run, string name)
    {
        if (!run.Grounds.TryGetValue(name, out GroundScanner? ground))
            run.Grounds[name] = ground = new GroundScanner { OverTouchTiles = true };
        // (A farmhand's game is only told about a place when they go there. Until then the mountain, for one, has the
        // landslide of the first days on its road, whatever the year.)
        ground.Hearsay = !Context.IsMainPlayer && !run.Seen.Contains(name);
        return ground;
    }

    /// <summary>Have a place's tiles looked at, some each tick, so that reading it later is quick. True once they all have been.</summary>
    private static bool Prepare(Run run, string name, Farmer player, Func<bool> pause) =>
        Place(name) is not { map: not null } place || Scanner(run, name).Prepare(place, player, pause);

    /// <summary>What can be walked on in a place, as it is now.</summary>
    private static MineGrid? Ground(Run run, string name, Farmer player)
    {
        GameLocation? place = Place(name);
        if (place?.map is null)
            return null;
        GroundScanner ground = Scanner(run, name);
        ground.Read(place, player);
        if (!ReferenceEquals(place, Game1.currentLocation))
        {
            foreach (Point open in PlaceMap.Cleared(place))
                ground.Grid[open.X, open.Y] = 0f;
        }
        foreach (Point door in PlaceMap.DoorsInside(place))
        {
            ground.Grid[door.X, door.Y] = place.interiorDoors.ContainsKey(door) && place.interiorDoors[door] ? 0f
                : run.ShutDoors.Contains((name, door)) || !PlaceMap.Opens(place, door, player) ? MineGrid.Closed : WalkPilot.DoorWork;
        }
        return ground.Grid;
    }

    /*********
    ** Home
    *********/
    /// <summary>The house to go to: the farmer's own; on the island, the one there once it has been mended.</summary>
    private static GameLocation HouseFor(Run run, Farmer player)
    {
        if (!run.BoatInstead && player.currentLocation?.InIslandContext() == true && Game1.getLocationFromName("IslandWest") is IslandWest { farmhouseRestored.Value: true }
            && Game1.getLocationFromName("IslandFarmHouse") is { } there && BedIn(there, player).Found)
            return there;
        return Utility.getHomeOfFarmer(player);
    }

    private static (Point At, bool Found) BedIn(GameLocation house, Farmer player)
    {
        BedFurniture? bed = house is FarmHouse own ? own.GetPlayerBed() : house.furniture.OfType<BedFurniture>().FirstOrDefault();
        // (The island's house gets its beds when someone first walks in. This is where the first one goes.)
        if (bed is null && house is IslandFarmHouse)
            return (new Point(23, 4), true);
        return bed is null ? (Point.Zero, false) : (bed.GetBedSpot(), true);
    }

    private static Point Entry(GameLocation house) =>
        house is FarmHouse own ? own.getEntryLocation() : house.warps.Count > 0 ? new Point(house.warps[0].X, house.warps[0].Y - 1) : new Point(1, 1);

    /// <summary>Whether the farmer is somewhere that 2am does no harm: their own house and its cellar, or the one on the island.</summary>
    internal static bool AtHome(Farmer player, GameLocation place)
    {
        if (place is IslandFarmHouse || place.HasMapPropertyWithValue("PassOutSafe"))
            return true;
        FarmHouse house = Utility.getHomeOfFarmer(player);
        return ReferenceEquals(place, house) || (place is Cellar && place.NameOrUniqueName == house.GetCellarName());
    }

    /*********
    ** Going
    *********/
    private void Begin(Run run, bool byKey, bool kept = false)
    {
        int tick = Game1.ticks;
        if (!kept && (byKey || run.Tally.Said.Count == 0))
            run.Tally = new Tally();
        run.Stage = Stage.Going;
        run.Errand = Errand.None;
        run.NextTry = 0;
        run.MenuSince = 0;
        run.Visits.Clear();
        run.Tally.ByKey = byKey;
        run.Tally.SetOffTick = tick;
        run.Tally.SetOffTime = Game1.timeOfDay;
        run.Tally.LeftAtStart = TicksLeft(run);
        run.Tally.Promised = run.Known ? run.Trip : default;
        ErrandPilot.Instance?.Stop("Errand stopped: it's time to go home");
        FarmPilot.Instance?.Stop("Farming stopped: it's time to go home");
        if (WalkPilot.ActiveHere && !WalkPilot.HomewardHere)
            WalkPilot.Instance!.Stop(quiet: true);
    }

    private void Go(Run run, Farmer player, GameLocation place, HomeSettings settings, int tick)
    {
        if (run.Tally.Places.Count == 0 || run.Tally.Places[^1] != place.NameOrUniqueName)
        {
            run.Tally.Places.Add(place.NameOrUniqueName);
            Circles(run, place, tick);
        }

        // What was started: still at it, or over, and how?
        switch (run.Errand)
        {
            case Errand.Walk:
                if (WalkPilot.HomewardHere)
                {
                    CloseMenu(run, tick);
                    LookAfter(run, player, place);
                    return;
                }
                run.Errand = Errand.None;
                switch (WalkPilot.Instance!.Report.How)
                {
                    case WalkPilot.WalkEnd.Reached:
                        Arrive(run, tick);
                        return;
                    case WalkPilot.WalkEnd.ByPlayer:
                        CallOff(run);
                        return;
                    case WalkPilot.WalkEnd.NoWay:
                        // A way that was on the map isn't there: work it out again without what was found shut.
                        run.Tally.NoWays++;
                        run.NoWaysHere = run.NoWayIn == place.NameOrUniqueName ? run.NoWaysHere + 1 : 1;
                        run.NoWayIn = place.NameOrUniqueName;
                        foreach (Way shut in WalkPilot.Instance.ShutWays)
                            run.Shut.TryAdd(shut, tick + ShutFor);
                        run.ShutDoors.UnionWith(WalkPilot.Instance.ShutDoors);
                        run.Now = run.Next = null;
                        run.Grounds.Clear();
                        break;
                    default:
                        run.NextTry = tick + TryAgain;
                        break;
                }
                break;

            case Errand.Mine:
                if (MinePilot.ActiveHere)
                {
                    CloseMenu(run, tick);
                    return;
                }
                run.Errand = Errand.None;
                if (place is MineShaft && MinePilot.Instance!.EndedByPlayer)
                {
                    CallOff(run);
                    return;
                }
                run.NextTry = tick + TryAgain;
                break;

            case Errand.Warp:
                if (ReferenceEquals(place, run.WarpFrom) && tick < run.WarpUntil)
                    return;
                run.Errand = Errand.None;
                break;
        }

        // Is the farmer free to go?
        if (!Free(place) || Game1.activeClickableMenu is not null || Game1.dialogueUp)
            run.BusyAt = tick;
        if (tick < run.NextTry || !Free(place) || Game1.globalFade)
            return;
        if (FishingLoop.WindUp() || Game1.activeClickableMenu is BobberBar)
            return;
        if (Game1.activeClickableMenu is not null || Game1.dialogueUp)
        {
            CloseMenu(run, tick);
            return;
        }
        run.MenuSince = 0;
        if (player.IsSitting())
        {
            // (Getting up takes a moment, and asking again starts it over.)
            if (player.freezePause <= 0)
                player.StopSitting();
            return;
        }
        if (!player.CanMove || player.UsingTool || player.isEating || player.freezePause > 0 || player.isAnimatingMount)
            return;
        if (player.isRidingHorse())
        {
            // What the action button does in the saddle.
            player.mount.checkAction(player, place);
            return;
        }

        // The way, as things are now.
        Point at = player.TilePoint;
        if (run.Now is null || !ReferenceEquals(run.Now.House, HouseFor(run, player)) || tick - run.Now.Tick > MapAge
            || (place is not MineShaft && float.IsInfinity(run.Now.Field.Ticks(place.NameOrUniqueName, at.X, at.Y)) && tick - run.Now.Tick > TryAgain * 4))
        {
            Grow(run, player, tick, Hurry);
            if (run.Now is null || run.Next is not null)
                return;
        }
        run.Trip = Measure(run, run.Now, player, place, tick);
        run.Known = true;
        if (run.Tally.Promised == default)
            run.Tally.Promised = run.Trip;
        if (!run.Tally.Late && HomeRules.TooLateOnFoot(TicksLeft(run), run.Trip.Quickest) && Game1.timeOfDay >= WatchFrom && run.Trip.Way != By.Nothing)
        {
            run.Tally.Late = true;
            Say(run, "This will be too late for 2:00am. Going as fast as there is");
        }

        By way = run.Trip.Way;
        if (way == By.Nothing && run.Shut.Count + run.ShutDoors.Count > 0 && ++run.NoWaysHere < NoWayLimit)
        {
            // Every way has been found shut: whoever stood in one of them may have gone. Try them all again.
            run.Shut.Clear();
            run.ShutDoors.Clear();
            run.Now = run.Next = null;
            run.NextTry = tick + TryAgain * 4;
            return;
        }
        if (way == By.Foot && run.NoWaysHere >= NoWayLimit)
            way = Sceptre(player) is not null ? By.Sceptre : settings.UseTotem && Totem(player) is not null ? By.Totem : By.Nothing;
        switch (way)
        {
            case By.Sceptre:
            case By.Totem:
                if (Warp(run, player, place, way, tick))
                    return;
                break;

            case By.Nothing:
                run.Stage = Stage.Watch;
                run.WarnedIn = place.NameOrUniqueName;
                run.NoWaysHere = 0;
                run.Tally.Ended = "no way home";
                Say(run, $"There's no way home from {WalkPilot.InASentence(Whereabouts.PlaceName(place))} that can be walked for you. Start back yourself", "newRecipe");
                return;
        }

        if (place is MineShaft)
        {
            if (MinePilot.Instance?.Leave() == true)
                run.Errand = Errand.Mine;
            else
                run.NextTry = tick + TryAgain;
            return;
        }
        MinePilot.Instance?.Stop("Mine descent stopped");
        if (WalkPilot.ActiveHere)
            WalkPilot.Instance!.Stop(quiet: true);
        if (WalkPilot.Instance?.StartHome(run.Now.House, run.Now.Bed, settings.GoToBed, run.Now.Ways, run.Now.Field, run.Shut.Keys, run.ShutDoors, run.BusyAt) == true)
        {
            run.Errand = Errand.Walk;
            run.Tally.Walks++;
            Log?.Invoke($"t{tick} setting off from {place.NameOrUniqueName} {at}: {run.Trip.Quickest:0} ticks at the quickest, {run.Trip.Allowed:0} allowed, {TicksLeft(run):0} left");
        }
        else
            run.NextTry = tick + TryAgain;
    }

    /// <summary>
    /// Back in a place it had left behind: once is a way that turned out to be shut. After that the map must
    /// be wrong about something, so it's made again, without the way that led back here.
    /// </summary>
    private static void Circles(Run run, GameLocation place, int tick)
    {
        string name = place.NameOrUniqueName;
        int visits = run.Visits[name] = run.Visits.GetValueOrDefault(name) + 1;
        if (visits < 3 || run.Errand != Errand.Walk || !WalkPilot.HomewardHere)
            return;
        Way? back = WalkPilot.Instance!.LastWay;
        WalkPilot.Instance.Stop(quiet: true);
        run.Errand = Errand.None;
        if (back is Way way)
            run.Shut.TryAdd(way, tick + ShutFor);
        run.Tally.Circles++;
        run.Now = run.Next = null;
        run.Grounds.Clear();
        Log?.Invoke($"t{tick} in {name} for the {visits}rd time: going round in circles, by {back}");
    }

    /// <summary>
    /// On the walk: with a monster about, the weapon in hand (the combat help does the rest, as on a
    /// descent), and a meal when health is low. The volcano has both to deal with, and so has a farm in the wilderness.
    /// </summary>
    private void LookAfter(Run run, Farmer player, GameLocation place)
    {
        MiningSettings settings = getConfig().Mining;
        if (Game1.eventUp || Game1.activeClickableMenu is not null || !player.CanMove || player.UsingTool || player.isEating)
            return;
        if (settings.EatFood && player.health * 100 < settings.EatHealthPercent * player.maxHealth && MineActions.MayEat(player, place))
        {
            MineActions.ListFood(player, run.Foods);
            int pick = DescentRules.PickFood(run.Foods, forHealth: true, forEnergy: false, settings.FoodPriceCap);
            if (pick >= 0 && player.Items[run.Foods[pick].Slot] is { } food)
            {
                if (MineActions.Hold(player, food, ref run.RowsTurned) && MineActions.CanAct(player) && MineActions.EatHeld(player))
                    Log?.Invoke($"t{Game1.ticks} ate {food.Name} at health {player.health}");
                return;
            }
        }
        if (player.CurrentTool is MeleeWeapon)
            return;
        foreach (NPC npc in place.characters)
        {
            if (npc is StardewValley.Monsters.Monster { Health: > 0 } monster && Vector2.DistanceSquared(monster.Position, player.Position) < WeaponRange * WeaponRange)
            {
                int slot = MineActions.FindWeapon(player);
                if (slot >= 0)
                    MineActions.Hold(player, player.Items[slot], ref run.RowsTurned);
                return;
            }
        }
    }

    private void Arrive(Run run, int tick)
    {
        while (run.RowsTurned != 0 && MineActions.RestoreRows(Game1.player, ref run.RowsTurned))
        {
        }
        run.Stage = Stage.Home;
        run.Been |= !run.Tally.ByKey || Due(run);
        run.Tally.HomeTick = tick;
        run.Tally.HomeTime = Game1.timeOfDay;
        run.Tally.Ended = "home";
        run.Now = run.Next = null;
        run.Grounds.Clear();
        Say(run, Game1.timeOfDay >= WatchFrom ? $"You're home, and it's {Clock(Game1.timeOfDay)}. Good night" : "You're home");
    }

    /// <summary>
    /// A menu in the way. Alone, the clock stands still behind it, so it can stay as long as the player
    /// likes. With others the clock goes on: one that has been left open is closed, as Esc would.
    /// </summary>
    private static void CloseMenu(Run run, int tick)
    {
        IClickableMenu? menu = Game1.activeClickableMenu;
        if (menu is null || menu is BobberBar or ReadyCheckDialog || !Game1.IsMultiplayer)
        {
            run.MenuSince = 0;
            return;
        }
        if (run.MenuSince == 0)
            run.MenuSince = tick;
        if (tick - run.MenuSince < MenuPatience || Game1.eventUp)
            return;
        run.MenuSince = tick - MenuPatience + 60;
        if (menu is DialogueBox { isQuestion: false } box)
            box.receiveLeftClick(0, 0);
        else if (menu is DialogueBox || !menu.readyToClose())
            menu.receiveKeyPress(Game1.options.menuButton[0].key);
        else
            menu.exitThisMenu();
    }

    /*********
    ** The Return Scepter and the warp totem
    *********/
    private static Item? Sceptre(Farmer player) => player.Items.FirstOrDefault(item => item is Wand);

    private static Item? Totem(Farmer player) => player.Items.FirstOrDefault(item => item?.QualifiedItemId == "(O)688");

    /// <summary>Where the farm's warp totem lands (the game's own rule).</summary>
    private static Point TotemLanding() =>
        Game1.getFarm().TryGetMapPropertyAs("WarpTotemEntry", out Point at) ? at : Game1.whichFarm switch { 6 => new Point(82, 29), 5 => new Point(48, 39), _ => new Point(48, 7) };

    /// <summary>Take it in hand and use it. False if the game won't have it here.</summary>
    private bool Warp(Run run, Farmer player, GameLocation place, By way, int tick)
    {
        Item? item = way == By.Sceptre ? Sceptre(player) : Totem(player);
        if (item is null || player.bathingClothes.Value || player.swimming.Value || player.onBridge.Value)
            return false;
        if (!ReferenceEquals(player.CurrentItem, item))
        {
            int turned = 0;
            MineActions.Hold(player, item, ref turned);
            return true;   // (used on a later tick, once it's in hand)
        }
        if (item is Wand)
            player.BeginUsingTool();
        else if (item is StardewValley.Object totem && totem.performUseAction(place))
            player.reduceActiveItemByOne();
        else
            return false;
        run.Errand = Errand.Warp;
        run.WarpFrom = place;
        run.WarpUntil = tick + 400;
        run.Tally.Walks++;
        Log?.Invoke($"t{tick} used the {item.Name} in {place.NameOrUniqueName}");
        return true;
    }

    /*********
    ** Words
    *********/
    private static string Clock(int time) => Game1.getTimeOfDayString(time);

    private static string Minutes(float ticks)
    {
        int minutes = (HomeRules.ToMinutes(ticks) + 4) / 5 * 5;
        return minutes < 60 ? $"{minutes} minutes" : minutes % 60 == 0 ? (minutes == 60 ? "an hour" : $"{minutes / 60} hours") : $"{minutes / 60} h {minutes % 60} min";
    }

    /// <summary>For the menu: how long home is from here, and when the safeguard would set off. Empty when it isn't known.</summary>
    public string Outlook()
    {
        Run run = runs.Value;
        if (!Context.IsWorldReady || Game1.currentLocation is not { } place)
            return "";
        if (AtHome(Game1.player, place))
            return "You're home.";
        if (run.Stage == Stage.Out)
            return "You've called it off for tonight.";
        if (!run.Known)
            return Game1.timeOfDay < WatchFrom ? "It starts keeping track at 6:00pm." : "";
        if (run.Trip.Way == By.Nothing)
            return "There's no way home from here that can be walked for you.";
        int leave = HomeRules.Minutes(HomeRules.PassOut) - HomeRules.ToMinutes(run.Trip.Allowed + HomeRules.Notice) - Spare(run);
        return $"Home is about {Minutes(run.Trip.Allowed)} from here. It sets off at {Clock(leave / 60 * 100 + leave % 60 / 10 * 10)}.";
    }

    /// <summary>The line at the top of the screen: the notice with its countdown, and how the way home is going.</summary>
    public void DrawHud(SpriteBatch batch)
    {
        Run run = runs.Value;
        if (!Context.IsWorldReady || Game1.eventUp || Game1.activeClickableMenu is not (null or BobberBar))
            return;
        string text;
        if (run.Stage == Stage.Notice)
        {
            int seconds = Math.Max(1, (run.NoticeLeft + 59) / 60);
            text = $"Time to go home  ·  setting off in {seconds}{(Key() is { Length: > 0 } key ? $"  ·  {key} stays out" : "")}";
        }
        else if (run.Stage == Stage.Going)
        {
            int left = Math.Max(0, HomeRules.Minutes(HomeRules.PassOut) - HomeRules.Minutes(Game1.timeOfDay));
            string late = Game1.timeOfDay >= WatchFrom ? $"  ·  {left / 60}:{left % 60:00} until 2:00am" : "";
            text = $"Going home{late}  ·  {Stopper()} stops";
        }
        else
            return;
        SpriteFont font = Game1.smallFont;
        Vector2 size = font.MeasureString(text);
        const int edge = 24, clock = 316;
        int width = (int)size.X + edge * 2, height = (int)size.Y + edge * 2;
        int x = Math.Max(8, Math.Min((Game1.uiViewport.Width - width) / 2, Game1.uiViewport.Width - clock - width));
        IClickableMenu.drawTextureBox(batch, x, 12, width, height, Color.White);
        Utility.drawTextWithShadow(batch, text, font, new Vector2(x + edge, 12 + edge), Game1.textColor, 1f, 0.1f);
    }
}
