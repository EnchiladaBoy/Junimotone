using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Newtonsoft.Json;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Pathfinding;

namespace JunimotoneLab;

/// <summary>
/// Walk scenarios (<c>"Kind": "walk"</c>): put the farmer somewhere and a villager somewhere else, set the
/// clock, and have the mod walk the farmer to them, started the way the Go button on the People list
/// starts it (or, with <c>ClickGo</c>, by really pressing the People key and clicking that button). The
/// lab then writes down where the farmer ended up, how far from the villager, which places were walked
/// through and what was said. Places are named by where a way lands ("Town&lt;BusStop") or by what the game
/// knows of the villager ("home", "sched"), so no scenario depends on a tile number picked by hand.
/// <para>What can happen on the way (<c>Act</c>, as "what@tick" separated by commas):</para>
/// <list type="bullet">
/// <item><c>move@200:Town&lt;Beach</c> the villager is somewhere else all at once; <c>walkto@1:Town&lt;Beach</c> they walk there;</item>
/// <item><c>steer@120:90</c> the player holds a movement key for 90 ticks; <c>esc@120</c>, <c>menu@120</c>, <c>hurt@120</c>, <c>event@120</c>, <c>stop@120</c>;</item>
/// <item><c>key@120:F10</c> a real key is pressed (and <c>tap@120:F10</c> pressed too briefly to be seen); <c>shot@120:name</c> a picture of the screen is taken.</item>
/// </list>
/// </summary>
internal sealed partial class LabEntry
{
    private bool IsWalk => scenario.Kind.Equals("walk", StringComparison.OrdinalIgnoreCase);

    private static Type WalkPilotType => AccessTools.TypeByName("Junimotone.Walking.WalkPilot") ?? throw new InvalidOperationException("Junimotone has no walk pilot");
    private static object WalkPilotNow => AccessTools.Property(WalkPilotType, "Instance")!.GetValue(null) ?? throw new InvalidOperationException("The walk pilot isn't running");
    private static bool WalkActive => (bool)AccessTools.Property(WalkPilotType, "ActiveHere")!.GetValue(null)!;

    private GameLocation? walkFromPlace;
    private Point walkFromTile;
    private NPC? walkNpc;
    private readonly List<string> walkLog = new();
    private readonly List<string> walkNotes = new();
    private bool walkStarted, walkEverActive;
    private int walkStopTick, walkSettleUntil, walkGoStep, walkGoNext, walkKeyUp;
    private string walkKey = "", walkBox = "", walkEndPlace = "";
    private string? walkNote;
    private float walkWalked;
    private Vector2 walkLast;
    private GameLocation? walkLastPlace;
    private Point walkEndTile;
    private int walkSteerUses;
    private float walkSteerMoved;
    private Vector2 walkSteerFrom;

    /*********
    ** Places
    *********/
    /// <summary>Every way between places, as the mod reads them from the game.</summary>
    private static IEnumerable<(string From, string To, string Kind, Point At, Point Lands)> Ways(string from)
    {
        object graph = AccessTools.Method(AccessTools.TypeByName("Junimotone.Walking.PlaceMap"), "Build")!.Invoke(null, new object[] { Game1.player })!;
        foreach (object way in (IEnumerable)AccessTools.Method(graph.GetType(), "From")!.Invoke(graph, new object[] { from })!)
        {
            T Get<T>(string name) => (T)AccessTools.Property(way.GetType(), name)!.GetValue(way)!;
            yield return (Get<string>("From"), Get<string>("To"), AccessTools.Property(way.GetType(), "Kind")!.GetValue(way)!.ToString()!,
                new Point(Get<int>("X"), Get<int>("Y")), new Point(Get<int>("ArriveX"), Get<int>("ArriveY")));
        }
    }

    /// <summary>A place and a tile from a scenario's words for them.</summary>
    private (GameLocation Place, Point Tile) Where(string spec, NPC? npc)
    {
        if (spec == "here")
            return (Game1.currentLocation, Game1.player.TilePoint);
        if (spec == "Farm")
        {
            Point door = Game1.getFarm().GetMainFarmHouseEntry();
            return (Game1.getFarm(), new Point(door.X, door.Y + 1));
        }
        if (spec == "FarmHouse")
        {
            var home = Utility.getHomeOfFarmer(Game1.player);
            return (home, home.getEntryLocation());
        }
        if (spec == "home" && npc is not null)
            return (Game1.RequireLocation(npc.DefaultMap), new Point((int)(npc.DefaultPosition.X / 64f), (int)(npc.DefaultPosition.Y / 64f)));
        if (spec == "sched" && npc is not null)
        {
            if (npc.Schedule is null)
                npc.TryLoadSchedule();
            SchedulePathDescription? leg = null;
            int latest = -1;
            foreach (KeyValuePair<int, SchedulePathDescription> entry in npc.Schedule ?? new Dictionary<int, SchedulePathDescription>())
            {
                if (entry.Key <= scenario.StartTime && entry.Key > latest)
                {
                    latest = entry.Key;
                    leg = entry.Value;
                }
            }
            if (leg is null)
                throw new InvalidOperationException($"{npc.Name}'s schedule has nothing by {scenario.StartTime}");
            return (Game1.RequireLocation(leg.targetLocationName), leg.targetTile);
        }
        int from = spec.IndexOf('<');
        if (from > 0)
        {
            string place = spec.Substring(0, from), other = spec.Substring(from + 1);
            foreach (var way in Ways(other))
            {
                if (way.To == place)
                    return (Game1.RequireLocation(place), way.Lands);
            }
            throw new InvalidOperationException($"There's no way from {other} to {place}");
        }
        int colon = spec.IndexOf(':');
        if (colon > 0)
        {
            int[] n = spec.Substring(colon + 1).Split(',').Select(int.Parse).ToArray();
            return (Game1.RequireLocation(spec.Substring(0, colon)), new Point(n[0], n[1]));
        }
        throw new InvalidOperationException($"The lab doesn't know where '{spec}' is");
    }

    private void TravelToWalk()
    {
        walkNpc = scenario.Target == "host" ? null : Game1.getCharacterFromName(scenario.Target, mustBeVillager: false);
        SkipEveryEvent();
        if (scenario.Date.Length > 0 && !Joined)
            SetItemDate(scenario.Date.Split(' ')[0], int.Parse(scenario.Date.Split(' ')[1]), 1);
        (walkFromPlace, walkFromTile) = At(scenario.From);
        Game1.timeOfDay = scenario.StartTime;
        foreach (string mail in new[] { "ccBoilerRoom", "ccCraftsRoom", "landslideDone" })
        {
            if (scenario.Rails)
                Game1.player.mailReceived.Add(mail);
            else if (mail != "landslideDone")
                Game1.player.mailReceived.Remove(mail);
        }
        if (!ReferenceEquals(Game1.currentLocation, walkFromPlace))
            Game1.warpFarmer(walkFromPlace.NameOrUniqueName, walkFromTile.X, walkFromTile.Y, 2);
        else
            Game1.player.Position = new Vector2(walkFromTile.X * 64f, walkFromTile.Y * 64f);
    }

    private bool WalkInPlace() => ReferenceEquals(Game1.currentLocation, walkFromPlace);

    /*********
    ** Setting up
    *********/
    private void BeginWalk()
    {
        Farmer player = Game1.player;
        var settings = new Dictionary<string, string>(plan.Config);
        foreach (var pair in scenario.Config)
            settings[pair.Key] = pair.Value;
        settings["Test.StockMeadow"] = "false";
        foreach (var pair in settings)
            SetConfig(pair.Key, pair.Value);

        walkNotes.Clear();
        walkLog.Clear();
        if (player.UsingTool)
            player.completelyStopAnimatingOrDoingAction();
        if (Game1.activeClickableMenu is not null)
            Game1.exitActiveMenu();
        player.CanMove = true;
        player.health = player.maxHealth;
        player.Stamina = player.MaxStamina;
        player.Position = new Vector2(walkFromTile.X * 64f, walkFromTile.Y * 64f);
        player.faceDirection(2);
        Game1.timeOfDay = scenario.StartTime;
        Game1.gameTimeInterval = 0;

        // The villager: where the case says, standing still, with the friendship it says and every door of theirs shut again.
        if (walkNpc is NPC npc)
        {
            if (!player.friendshipData.ContainsKey(npc.Name))
                player.friendshipData.Add(npc.Name, new Friendship());
            player.friendshipData[npc.Name].Points = scenario.Hearts * 250;
            player.mailReceived.Remove("doorUnlock" + npc.Name);
            if (scenario.Unlocked)
                player.mailReceived.Add("doorUnlock" + npc.Name);
            if (scenario.Put.Length > 0)
                Put(npc, scenario.Put);
            FenceIn(npc);
            // (Only the game that runs the world shuts doors: a farmhand's is told about them.)
            if (Game1.IsMasterGame && npc.currentLocation is GameLocation theirs)
            {
                foreach (Point door in theirs.interiorDoors.Keys.ToList())
                    theirs.interiorDoors[door] = false;
            }
        }

        walkStarted = false;
        walkEverActive = false;
        walkSettleUntil = 0;
        walkStopTick = 0;
        walkNote = null;
        walkWalked = 0f;
        walkLast = player.Position;
        walkLastPlace = Game1.currentLocation;
        walkBox = "";
        walkKey = "";
        walkKeyUp = 0;
        walkGoStep = scenario.ClickGo ? 1 : 0;
        walkGoNext = Game1.ticks + 20;
        walkSteerUses = 0;
        walkSteerMoved = 0f;

        walkCarts = walkCartAsked = 0;
        Cost.Report();
        Cost.SlowOnes();
        AccessTools.Property(WalkPilotType, "Log")?.SetValue(null, new Action<string>(line =>
        {
            if (line.Contains(" by the minecart at "))
                walkCarts++;
            if (scenario.Verbose)
                walkLog.Add($"t{Game1.ticks - scenarioStart} {line}");
        }));
        scenarioStart = Game1.ticks;
        phase = Phase.Running;
        if (!scenario.ClickGo)
            StartWalk();
    }

    private void Put(NPC npc, string spec)
    {
        (GameLocation place, Point tile) = spec.Contains('@') ? At(spec) : Where(spec, npc);
        Game1.warpCharacter(npc, place, new Vector2(tile.X, tile.Y));
        npc.controller = null;
        npc.temporaryController = null;
        npc.Halt();
        npc.ignoreScheduleToday = true;
        npc.followSchedule = false;
        npc.IsInvisible = false;
    }

    /// <summary>The fence round the villager, and the gate in it.</summary>
    private readonly List<Vector2> walkPen = new();
    private Vector2? walkGate;

    private void FenceIn(NPC npc)
    {
        walkPen.Clear();
        walkGate = null;
        if (scenario.Pen.Length == 0)
            return;
        string[] how = scenario.Pen.Split(' ');
        int off = int.Parse(how[0]);
        GameLocation place = npc.currentLocation;
        Point middle = npc.TilePoint;
        ClearGround(place, middle.X - off - 1, middle.Y - off - 1, off * 2 + 3, off * 2 + 3);
        for (int x = middle.X - off; x <= middle.X + off; x++)
        {
            for (int y = middle.Y - off; y <= middle.Y + off; y++)
            {
                if (Math.Max(Math.Abs(x - middle.X), Math.Abs(y - middle.Y)) != off || !place.isTileOnMap(x, y))
                    continue;
                bool gate = x == middle.X - off && y == middle.Y && !how.Contains("none");
                var tile = new Vector2(x, y);
                Build(place, !gate ? 'f' : how.Contains("open") ? '/' : '|', tile);
                walkPen.Add(tile);
                if (gate)
                    walkGate = tile;
            }
        }
    }

    /// <summary>What the Go button does.</summary>
    private void StartWalk()
    {
        walkStarted = true;
        string shown = walkNpc?.displayName ?? scenario.Target;
        bool started = scenario.Target == "host"
            // Another player: the one hosting the farm.
            ? (bool)AccessTools.Method(WalkPilotType, "Start", new[] { typeof(string), typeof(long), typeof(string) })!
                .Invoke(WalkPilotNow, new object?[] { null, Game1.MasterPlayer.UniqueMultiplayerID, Game1.MasterPlayer.Name })!
            : (bool)AccessTools.Method(WalkPilotType, "Start", new[] { typeof(string), typeof(long), typeof(string) })!
                .Invoke(WalkPilotNow, new object?[] { walkNpc?.Name ?? scenario.Target, 0L, shown })!;
        walkEverActive = started;
        if (!started)
            FinishWalk("didn't start");
    }

    /*********
    ** Running
    *********/
    private void RunWalk()
    {
        Farmer player = Game1.player;
        if (walkSettleUntil != 0)
        {
            if (Game1.ticks >= walkSettleUntil)
                FinishWalk(null);
            return;
        }
        // The clock stands still: opening hours are part of what's being tested.
        Game1.gameTimeInterval = 0;
        Game1.timeOfDay = scenario.StartTime;

        if (ReferenceEquals(Game1.currentLocation, walkLastPlace))
            walkWalked += Vector2.Distance(player.Position, walkLast) / 64f;
        walkLast = player.Position;
        walkLastPlace = Game1.currentLocation;
        if (Game1.activeClickableMenu is DialogueBox box && walkBox.Length == 0)
            walkBox = box.getCurrentString() ?? "";

        if (walkShotAt != 0 && Game1.ticks >= walkShotAt)
        {
            TakePicture(walkShotName);
            drawEvery = walkShotDraw;
            walkShotAt = 0;
        }
        if (walkKeyUp != 0 && Game1.ticks >= walkKeyUp)
        {
            Tool($"keyup {walkKey}");
            walkKeyUp = 0;
        }
        if (walkGoStep != 0)
        {
            ClickGo();
            return;
        }

        int tick = Game1.ticks - scenarioStart;
        foreach (string act in scenario.Act.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] parts = act.Split('@', 2);
            string[] when = parts[1].Split(':', 2);
            string arg = when.Length > 1 ? when[1] : "";
            // "esc@cart": the moment a minecart has asked where to.
            if (when[0] == "cart" && walkCartAsked == 0 && Game1.activeClickableMenu is DialogueBox { isQuestion: true })
                walkCartAsked = tick;
            int at = when[0] == "cart" ? walkCartAsked == 0 ? int.MaxValue / 2 : walkCartAsked : int.Parse(when[0]), length = parts[0] == "steer" && arg.Length > 0 ? int.Parse(arg) : 1;
            if (tick < at || tick >= at + length)
                continue;
            switch (parts[0])
            {
                case "steer":
                    if (tick == at)
                        walkSteerFrom = player.Position;
                    SetWalkSteering();
                    if (tick == at + length - 1)
                        walkSteerMoved = Vector2.Distance(player.Position, walkSteerFrom);
                    break;
                case "menu":
                    Game1.activeClickableMenu = new GameMenu();
                    break;
                case "stop":
                    AccessTools.Method(WalkPilotType, "Stop")!.Invoke(WalkPilotNow, new object[] { "Walking stopped" });
                    break;
                case "hurt":
                    player.health -= 5;
                    break;
                case "esc":
                    typeof(Game1).GetField("inputSimulator", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(null, null);
                    break;
                case "event":
                    // A cutscene starting, as far as anything that asks the game can tell.
                    Game1.eventUp = true;
                    walkNotes.Add("event flag set");
                    break;
                case "move":
                    if (walkNpc is not null)
                        Put(walkNpc, arg);
                    break;
                case "walkto":
                    if (walkNpc is not null)
                    {
                        (GameLocation place, Point tile) = Where(arg, walkNpc);
                        walkNpc.controller = new PathFindController(walkNpc, place, tile, 2);
                    }
                    break;
                case "shot":
                    // A picture of the screen, a few drawn frames from now.
                    walkShotDraw = drawEvery;
                    drawEvery = 1;
                    walkShotName = arg;
                    walkShotAt = Game1.ticks + 6;
                    break;
                case "key":
                case "tap":
                    // A real key, held for six drawn frames: the game looks at the keyboard once a frame, and at
                    // the lab's speed a frame is several ticks, so a key held for a few ticks can go down and up
                    // between two looks and never be seen. ("tap" does exactly that, to show that it's so.)
                    FocusWindow();
                    // (Up first: a key left down by a run that was cut short would make this press no press at all.)
                    Tool($"keyup {arg}");
                    Tool($"keydown {arg}");
                    walkKey = arg;
                    walkKeyUp = Game1.ticks + (parts[0] == "tap" ? 2 : 6 * Math.Max(1, speed));
                    break;
                default:
                    throw new InvalidOperationException($"The lab doesn't know how to '{parts[0]}'");
            }
        }
        // (The made-up cutscene is over the moment the mod has had a tick to see it.)
        if (Game1.eventUp && Game1.CurrentEvent is null && !scenario.Act.Split(',').Any(a => a.StartsWith("event@") && int.Parse(a.Substring(6)) == tick))
            Game1.eventUp = false;

        if (WalkActive)
            walkEverActive = true;
        else if (walkStarted)
        {
            // Over. Give what it left a moment to land (a message box the game put up, the last step).
            walkStopTick = tick;
            walkSettleUntil = Game1.ticks + 20;
            return;
        }
        if (tick >= scenario.Ticks)
        {
            walkNote = "time limit";
            walkStopTick = tick;
            if (WalkActive)
                AccessTools.Method(WalkPilotType, "Stop")!.Invoke(WalkPilotNow, new object[] { "Walking stopped: lab" });
            walkSettleUntil = Game1.ticks + 20;
        }
    }

    /// <summary>Open the People list with its key and click the villager's Go button, with the real keyboard and pointer.</summary>
    private void ClickGo()
    {
        if (Game1.ticks < walkGoNext)
            return;
        walkGoNext = Game1.ticks + 12;
        switch (walkGoStep++)
        {
            case 1:
                savedSpeedForGo = speed;
                savedDrawForGo = drawEvery;
                speed = 1;
                drawEvery = 1;
                FocusWindow();
                walkGoNext = Game1.ticks + 40;
                break;
            case 2:
                Tool("keydown F6");
                break;
            case 3:
                Tool("keyup F6");
                walkGoNext = Game1.ticks + 40;
                break;
            case 4:
                Type menuType = AccessTools.TypeByName("Junimotone.Menu.AssistMenu");
                object? menu = AccessTools.Property(menuType, "Current")!.GetValue(null);
                if (menu is null)
                {
                    walkNotes.Add("the People key didn't open the list");
                    EndClickGo();
                    FinishWalk("didn't start");
                    return;
                }
                string shown = walkNpc?.displayName ?? scenario.Target;
                foreach (object row in (IEnumerable)AccessTools.Property(menuType, "Rows")!.GetValue(menu)!)
                {
                    if (row.GetType().Name != "PeopleRow" || (string)AccessTools.Property(row.GetType(), "PersonName")!.GetValue(row)! != shown)
                        continue;
                    var slot = (Rectangle?)AccessTools.Method(menuType, "SlotOf")!.Invoke(menu, new[] { row });
                    var button = (Rectangle)AccessTools.Property(row.GetType(), "GoBounds")!.GetValue(row)!;
                    if (slot is not Rectangle where)
                    {
                        walkNotes.Add($"{shown}'s line isn't on screen");
                        break;
                    }
                    walkNotes.Add($"Go button for {shown} at {where.X + button.Center.X},{where.Y + button.Center.Y}");
                    MoveToUi(where.X + button.Center.X, where.Y + button.Center.Y);
                    return;
                }
                walkNotes.Add($"no line for {shown}");
                EndClickGo();
                FinishWalk("didn't start");
                return;
            case 5:
                if (scenario.Verbose)
                    TakePicture("walk-go-button");
                Tool("mousedown 1");
                break;
            case 6:
                Tool("mouseup 1");
                walkGoNext = Game1.ticks + 30;
                break;
            default:
                EndClickGo();
                walkStarted = true;
                walkEverActive = WalkActive;
                scenarioStart = Game1.ticks;
                if (!WalkActive)
                {
                    walkNotes.Add("the click didn't start a walk");
                    FinishWalk("didn't start");
                }
                break;
        }
    }

    private int savedSpeedForGo, savedDrawForGo, walkShotAt, walkShotDraw;
    private string walkShotName = "";

    private void EndClickGo()
    {
        walkGoStep = 0;
        speed = savedSpeedForGo;
        drawEvery = savedDrawForGo;
    }

    private static void SetWalkSteering()
    {
        object pilot = WalkPilotNow;
        object runs = AccessTools.Field(WalkPilotType, "runs")!.GetValue(pilot)!;
        object run = AccessTools.Property(runs.GetType(), "Value")!.GetValue(runs)!;
        object input = AccessTools.Field(run.GetType(), "Input")!.GetValue(run)!;
        AccessTools.Field(input.GetType(), "PlayerSteering")!.SetValue(input, true);
    }

    /// <summary>How often the walk made for a minecart.</summary>
    private int walkCarts, walkCartAsked;

    private void FinishWalk(string? note)
    {
        Farmer player = Game1.player;
        walkSettleUntil = 0;
        note ??= walkNote;
        // A key that's still held is let go before anything else is run.
        if (walkKeyUp != 0)
        {
            Tool($"keyup {walkKey}");
            walkKeyUp = 0;
        }
        AccessTools.Property(WalkPilotType, "Log")?.SetValue(null, null);
        if (Game1.activeClickableMenu is DialogueBox box && walkBox.Length == 0)
            walkBox = box.getCurrentString() ?? "";
        if (Game1.activeClickableMenu is not null)
            Game1.exitActiveMenu();
        Game1.eventUp = false;

        object tally = AccessTools.Property(WalkPilotType, "Report")!.GetValue(WalkPilotNow)!;
        var said = new Dictionary<string, object?>();
        foreach (FieldInfo field in tally.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
            said[field.Name] = walkEverActive ? field.GetValue(tally) : null;

        walkEndPlace = Game1.currentLocation?.NameOrUniqueName ?? "";
        walkEndTile = player.TilePoint;
        // (On a farmhand's game the villager it asked for by name may be a copy left at home: the one in this place is the real one.)
        Character? npc = scenario.Target == "host" ? Game1.MasterPlayer
            : (Character?)Game1.currentLocation?.characters.FirstOrDefault(c => c.Name == scenario.Target) ?? walkNpc;
        bool together = npc?.currentLocation is not null && ReferenceEquals(npc.currentLocation, Game1.currentLocation);
        int distance = together ? Math.Max(Math.Abs(npc!.TilePoint.X - walkEndTile.X), Math.Abs(npc.TilePoint.Y - walkEndTile.Y)) : -1;
        // Which way the farmer would face to be looking at them.
        var toward = new List<int>();
        if (together)
        {
            int dx = npc!.TilePoint.X - walkEndTile.X, dy = npc.TilePoint.Y - walkEndTile.Y;
            if (dx != 0 && Math.Abs(dx) >= Math.Abs(dy))
                toward.Add(dx > 0 ? 1 : 3);
            if (dy != 0 && Math.Abs(dy) >= Math.Abs(dx))
                toward.Add(dy > 0 ? 2 : 0);
        }

        var result = new Dictionary<string, object?>
        {
            ["name"] = scenario.Name,
            ["kind"] = "walk",
            ["ticks"] = walkStopTick,
            ["note"] = note,
            ["ended"] = said.GetValueOrDefault("Ended") ?? "",
            ["reached"] = said.GetValueOrDefault("Reached") ?? false,
            ["carts"] = walkCarts,
            ["cost"] = Cost.Report(),
            ["slow"] = Cost.SlowOnes(),
            ["places"] = said.GetValueOrDefault("Places") ?? new List<string>(),
            ["shut"] = said.GetValueOrDefault("Shut") ?? "",
            ["doors"] = said.GetValueOrDefault("Doors") ?? 0,
            ["insideDoors"] = said.GetValueOrDefault("InsideDoors") ?? 0,
            ["stuck"] = said.GetValueOrDefault("Stuck") ?? 0,
            ["replans"] = said.GetValueOrDefault("Replans") ?? 0,
            // What the lab sees.
            ["from"] = $"{walkFromPlace?.NameOrUniqueName}:{walkFromTile.X},{walkFromTile.Y}",
            ["end"] = $"{walkEndPlace}:{walkEndTile.X},{walkEndTile.Y}",
            ["endPlace"] = walkEndPlace,
            ["them"] = npc?.currentLocation is null ? "" : $"{npc.currentLocation.NameOrUniqueName}:{npc.TilePoint.X},{npc.TilePoint.Y}",
            ["theirPlace"] = npc?.currentLocation?.NameOrUniqueName ?? "",
            ["distance"] = distance,
            ["facing"] = player.FacingDirection,
            ["toward"] = toward,
            ["walked"] = Math.Round(walkWalked, 1),
            ["box"] = walkBox,
            ["gate"] = walkGate is not Vector2 gateTile ? "" : walkNpc!.currentLocation.objects.TryGetValue(gateTile, out StardewValley.Object? gate) && !gate.isPassable() ? "shut" : "open",
            ["gates"] = said.GetValueOrDefault("Gates") ?? 0,
            ["hud"] = Game1.hudMessages.Count > 0 ? Game1.hudMessages[^1].message : "",
            ["health"] = player.health,
            ["steerMoved"] = Math.Round(walkSteerMoved, 1),
            ["notes"] = walkNotes.ToList(),
            ["bars"] = Bars.Report(),
            ["farmhand"] = !Game1.IsMasterGame,
            ["mining"] = (bool)AccessTools.Property(AccessTools.TypeByName("Junimotone.Mining.MinePilot"), "ActiveHere")!.GetValue(null)!,
            ["farming"] = FarmActive,
        };
        if (plan.Out.Length > 0)
            File.AppendAllText(plan.Out, JsonConvert.SerializeObject(result) + "\n");
        if (plan.Trace.Length > 0 && walkLog.Count > 0)
            File.AppendAllText(plan.Trace, $"===== {scenario.Name} =====\n" + string.Join("\n", walkLog) + "\n");
        walkLog.Clear();
        foreach (Vector2 tile in walkPen)
            walkNpc!.currentLocation.objects.Remove(tile);
        walkPen.Clear();
        Monitor.Log($"Lab [{scenarioIndex + 1}/{plan.Scenarios.Count}] {scenario.Name}: {result["ended"]} ({walkStopTick} ticks, {result["end"]}, them {result["them"]}).", LogLevel.Info);

        Game1.hudMessages.Clear();
        player.health = player.maxHealth;
        phase = Phase.Between;
        waitUntil = Game1.ticks + 30;
    }
}
