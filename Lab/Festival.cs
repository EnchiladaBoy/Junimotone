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

namespace JunimotoneLab;

/// <summary>
/// Festival scenarios (<c>"Kind": "festival"</c>): hold one of the game's festivals on demand, the way the
/// game itself starts one (the right day, the right hour, and the farmer walking into the place), start
/// its contest the way saying yes to the host does, and write down how the contest went: the score the
/// game kept, what's in the backpack, where the farmer ended up. With <c>Dump</c> it only writes down
/// what the festival is made of.
/// </summary>
internal sealed partial class LabEntry
{
    private bool IsFestival => scenario.Kind.Equals("festival", StringComparison.OrdinalIgnoreCase);

    private string festPlace = "";
    private int festStartTime;
    private readonly List<string> festLog = new();
    private readonly List<string> festNotes = new();
    private bool festMainAsked, festMainOn, festContestOver, festEverActive, festGameOpen, festWalkedIn;
    private int festMainTick, festEndTick, festOverTick, festSettleUntil, festScoreAtEnd, festGamesLeft, festGamesWon, festScoreBeforeGame, festNextGame;
    private int festShotAt, festShotDraw, festKeyUp, festMenuUntil, festMouseUp;
    private string festShotName = "", festKey = "";
    private float festSteerMoved, festWalked;
    private Vector2 festSteerFrom, festLast, festRival;
    private Point festStartTile;
    private int festSavedSpeed = 8, festSavedDraw = 30, festGameSince, festSavedFishing = 10, festStolen, festOthersAtEnd, festEggsLeft = -1;
    private Dictionary<string, object?> festTally = new();
    private readonly Dictionary<string, object?> festBooth = new();
    private readonly List<string> festDialogue = new();
    private object? festReportBefore;
    private Item? festPrizeTried;
    private List<Item?> festItemsBefore = new();
    private string? festNote;
    private Dictionary<string, int> festPackBefore = new();
    private string festSequenceAtStart = "";

    private static Event? Fest => Game1.CurrentEvent is { isFestival: true } ev ? ev : null;

    /// <summary>Who runs the festival (the one to say yes to).</summary>
    private static NPC? FestHost(Event fest) => AccessTools.Field(typeof(Event), "festivalHost")?.GetValue(fest) as NPC;

    /// <summary>The festival's own data: its scripts and what people say.</summary>
    private static Dictionary<string, string> FestData(Event fest) =>
        AccessTools.Field(typeof(Event), "festivalData")?.GetValue(fest) as Dictionary<string, string> ?? new Dictionary<string, string>();

    /*********
    ** Getting there
    *********/
    private void TravelToFestival()
    {
        string id = scenario.Festival;
        festWalkedIn = false;
        if (Joined)
        {
            // The host owns the calendar and the clock: wait for its opening hour (see WatchFestivalArrive), then walk in.
            if (!Event.tryToLoadFestivalData(id, out _, out _, out string where, out int opens, out _))
                throw new InvalidOperationException($"The game has no festival '{id}'");
            festPlace = where;
            festStartTime = opens;
            string go = Path.ChangeExtension(plan.Out, ".go");
            if (File.Exists(go))
                File.Delete(go);
            return;
        }
        int split = id.TakeWhile(char.IsLetter).Count();
        Game1.season = Enum.Parse<Season>(id.Substring(0, split), ignoreCase: true);
        Game1.dayOfMonth = int.Parse(id.Substring(split));
        Game1.year = Math.Max(1, scenario.Year);
        if (!Event.tryToLoadFestivalData(id, out _, out _, out string place, out int start, out int end))
            throw new InvalidOperationException($"The game has no festival '{id}'");
        festPlace = place;
        festStartTime = start + 10 < end ? start + 10 : start;
        Game1.timeOfDay = festStartTime;
        Game1.gameTimeInterval = 0;
        Game1.weatherIcon = 1;
        Game1.whereIsTodaysFest = place;
        Game1.isRaining = false;
        Game1.isSnowing = false;
        // Walking in is what starts it: from somewhere else, to anywhere there (the festival puts the farmer where it wants them).
        if (Game1.currentLocation?.Name == place)
            throw new InvalidOperationException("The lab is already where the festival is held");
        Game1.warpFarmer(place, 20, 20, 2);
    }

    // (The game holds a festival in a copy of the place's map, called "Temp".)
    private bool FestivalInPlace() => Fest is { playerControlSequence: true } fest && fest.id == "festival_" + scenario.Festival;

    /// <summary>While the lab waits for a festival to begin: say what state the game is in, now and then.</summary>
    private void WatchFestivalArrive()
    {
        if (Joined && !festWalkedIn && Game1.timeOfDay >= festStartTime && Context.IsPlayerFree && !Game1.fadeToBlack && Game1.activeClickableMenu is null && Fest is null)
        {
            festWalkedIn = true;
            Game1.weatherIcon = 1;
            Game1.whereIsTodaysFest = festPlace;
            Monitor.Log($"Lab: walking into the festival in {festPlace} at {Game1.timeOfDay}.", LogLevel.Info);
            Game1.warpFarmer(festPlace, 20, 20, 2);
        }
        if (Game1.ticks % 300 != 0)
            return;
        Event? ev = Game1.CurrentEvent;
        Monitor.Log($"Lab: waiting for {scenario.Festival}: in {Game1.currentLocation?.NameOrUniqueName}, {Game1.currentSeason} {Game1.dayOfMonth} at {Game1.timeOfDay}, event {(ev is null ? "none" : ev.id)} "
            + $"(festival {ev?.isFestival}, free to walk {ev?.playerControlSequence}, command {ev?.CurrentCommand} of {ev?.eventCommands?.Length}: {(ev is not null && ev.CurrentCommand < ev.eventCommands?.Length ? ev.eventCommands[ev.CurrentCommand] : "")}), "
            + $"menu {Game1.activeClickableMenu?.GetType().Name}, fade {Game1.fadeToBlack}/{Game1.globalFade}, can move {Game1.player.CanMove}, request {Game1.locationRequest?.Name}", LogLevel.Info);
    }

    /*********
    ** Setting up
    *********/
    private static Type FestPilotType => AccessTools.TypeByName("Junimotone.Festivals.FestivalPilot") ?? throw new InvalidOperationException("Junimotone has no festival helper");
    private static object FestPilotNow => AccessTools.Property(FestPilotType, "Instance")!.GetValue(null) ?? throw new InvalidOperationException("The festival helper isn't running");
    private static bool FestActive => (bool)AccessTools.Property(FestPilotType, "ActiveHere")!.GetValue(null)!;

    private void BeginFestival()
    {
        Farmer player = Game1.player;
        Event fest = Fest!;
        // Every scenario starts from the mod's own default festival settings.
        object config = Config;
        PropertyInfo festivals = AccessTools.Property(config.GetType(), "Festivals")!;
        festivals.SetValue(config, Activator.CreateInstance(festivals.PropertyType));
        SetConfig("AutoFishing", "true");
        SetConfig("FishingMode", "Auto");
        var settings = new Dictionary<string, string>(plan.Config);
        foreach (var pair in scenario.Config)
            settings[pair.Key] = pair.Value;
        settings["Test.StockMeadow"] = "false";
        if (!Joined)
            settings["Test.FastBites"] = scenario.FastBites ? "true" : "false";
        foreach (var pair in settings)
            SetConfig(pair.Key, pair.Value);

        festLog.Clear();
        festNotes.Clear();
        festMainAsked = false;
        festMainOn = false;
        festContestOver = false;
        festEverActive = false;
        festMainTick = 0;
        festEndTick = 0;
        festOverTick = 0;
        festSettleUntil = 0;
        festScoreAtEnd = -1;
        festNote = null;
        festGamesLeft = 0;
        festGamesWon = 0;
        festGameOpen = false;
        festBooth.Clear();
        festDialogue.Clear();
        festSteerMoved = 0f;
        festWalked = 0f;
        festLast = player.Position;
        festShotAt = 0;
        festKeyUp = 0;
        festTally = new Dictionary<string, object?>();
        player.Money = Math.Max(player.Money, 5000);
        festSavedFishing = player.fishingLevel.Value;
        if (scenario.FishingLevel >= 0)
            player.fishingLevel.Value = scenario.FishingLevel;
        festStolen = 0;
        player.health = player.maxHealth;
        player.Stamina = player.MaxStamina;
        if (scenario.StandAt.Length > 0)
        {
            // That tile, or the nearest one to it that can be stood on.
            int[] at = scenario.StandAt.Split(',').Select(int.Parse).ToArray();
            GameLocation place = Game1.currentLocation;
            Point best = new(at[0], at[1]);
            bool found = false;
            for (int reach = 0; reach < 12 && !found; reach++)
            {
                for (int dy = -reach; dy <= reach && !found; dy++)
                {
                    for (int dx = -reach; dx <= reach && !found; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != reach)
                            continue;
                        var box = new Rectangle((at[0] + dx) * 64 + 8, (at[1] + dy) * 64 + 8, 48, 48);
                        if (place.isCollidingPosition(box, Game1.viewport, isFarmer: true, 0, glider: false, player))
                            continue;
                        best = new Point(at[0] + dx, at[1] + dy);
                        found = true;
                    }
                }
            }
            player.Position = new Vector2(best.X * 64f, best.Y * 64f);
            festNotes.Add($"stood at {best.X},{best.Y}");
        }
        if (scenario.Game.StartsWith("strength"))
            festGamesLeft = scenario.Game.Contains(':') ? int.Parse(scenario.Game.Split(':')[1]) : 1;
        festSavedSpeed = speed;
        festSavedDraw = drawEvery;
        if (scenario.RealTime)
        {
            speed = 1;
            drawEvery = 1;
        }
        festPackBefore = PackCounts(player);
        festItemsBefore = player.Items.ToList();
        festPrizeTried = null;
        festReportBefore = AccessTools.Property(FestPilotType, "Report")!.GetValue(FestPilotNow);
        festLast = player.Position;
        festSequenceAtStart = fest.playerControlSequenceID ?? "";
        festStartTile = player.TilePoint;
        AccessTools.Property(FestPilotType, "Log")?.SetValue(null, scenario.Verbose ? new Action<string>(line => festLog.Add($"t{Game1.ticks - scenarioStart} {line}")) : null);
        scenarioStart = Game1.ticks;
        phase = Phase.Running;
        if (Joined)
        {
            // The host starts the contest, once this says the farmhand is in place.
            festMainAsked = scenario.Main;
            File.WriteAllText(Path.ChangeExtension(plan.Out, ".go"), "in place");
        }

        if (scenario.Dump)
            DumpFestival(fest, "free to walk about");
    }

    /// <summary>Write down what the festival is made of.</summary>
    private void DumpFestival(Event fest, string when)
    {
        GameLocation place = Game1.currentLocation;
        var back = place.map.GetLayer("Back");
        var info = new Dictionary<string, object?>
        {
            ["name"] = scenario.Name,
            ["kind"] = "festival-dump",
            ["when"] = when,
            ["festival"] = fest.id,
            ["place"] = place.NameOrUniqueName,
            ["map"] = $"{back.LayerWidth} by {back.LayerHeight}",
            ["sequence"] = fest.playerControlSequenceID,
            ["timer"] = fest.festivalTimer,
            ["farmer"] = $"{Game1.player.TilePoint.X},{Game1.player.TilePoint.Y}",
            ["canMove"] = Game1.player.CanMove,
            ["host"] = FestHost(fest) is { } host ? $"{host.Name}@{host.TilePoint.X},{host.TilePoint.Y}" : null,
            ["actors"] = fest.actors.Select(a => $"{a.Name}@{a.TilePoint.X},{a.TilePoint.Y}").ToList(),
            ["props"] = PropTiles(fest),
            ["objects"] = place.objects.Pairs.Select(p => $"{p.Value.Name}@{p.Key.X},{p.Key.Y}").ToList(),
            ["keys"] = FestData(fest).Keys.ToList(),
            ["mainEvent"] = FestData(fest).GetValueOrDefault("mainEvent"),
            ["setUp"] = FestData(fest).GetValueOrDefault("set-up"),
        };
        if (plan.Out.Length > 0)
            File.AppendAllText(plan.Out, JsonConvert.SerializeObject(info) + "\n");
    }

    /// <summary>The tiles the festival's props stand on (the eggs of an egg hunt).</summary>
    private static List<string> PropTiles(Event fest)
    {
        FieldInfo bounds = AccessTools.Field(typeof(Prop), "boundingRect");
        return fest.festivalProps.Select(prop =>
        {
            var box = (Rectangle)bounds.GetValue(prop)!;
            return $"{box.X / 64},{box.Y / 64}";
        }).ToList();
    }

    /*********
    ** Running
    *********/
    private void RunFestival()
    {
        Farmer player = Game1.player;
        Event? fest = Fest;
        int tick = Game1.ticks - scenarioStart;
        if (festSettleUntil != 0)
        {
            if (Game1.ticks >= festSettleUntil)
                FinishFestival();
            return;
        }
        if (fest is null && Game1.currentMinigame is null)
        {
            // The festival is over (it ran its course).
            festNote ??= scenario.After ? null : "the festival ended";
            festEndTick = tick;
            festSettleUntil = Game1.ticks + 10;
            return;
        }
        // The day's clock stands still: the contest's own timer is what's being tested.
        Game1.gameTimeInterval = 0;
        if (Game1.currentMinigame is null)
            festWalked += Vector2.Distance(player.Position, festLast) / 64f;
        festLast = player.Position;
        if (FestActive)
        {
            festEverActive = true;
            KeepTally();
        }
        if (festShotAt != 0 && Game1.ticks >= festShotAt)
        {
            TakePicture(festShotName);
            drawEvery = festShotDraw;
            festShotAt = 0;
        }
        if (festKeyUp != 0 && Game1.ticks >= festKeyUp)
        {
            Tool($"keyup {festKey}");
            festKeyUp = 0;
        }
        if (festMouseUp != 0 && Game1.ticks >= festMouseUp)
        {
            Tool("mouseup 1");
            festMouseUp = 0;
        }
        // After the contest the prize comes in a menu of its own: note what's in it and take it, as a player would.
        if (festContestOver && Game1.activeClickableMenu is ItemGrabMenu prize && Game1.ticks % 30 == 0)
        {
            // One item a time, by clicking it, and then the OK button: the festival carries on when the menu is shut that way.
            IList<Item>? items = prize.ItemsToGrabMenu?.actualInventory;
            int next = -1;
            for (int i = 0; items is not null && i < items.Count && next < 0; i++)
            {
                if (items[i] is not null)
                    next = i;
            }
            if (next >= 0 && !ReferenceEquals(items![next], festPrizeTried))
            {
                // (Clicked once: if it's still there afterwards the backpack has no room, and the rest is left.)
                festPrizeTried = items[next];
                festNotes.Add($"prize: {items[next].QualifiedItemId}");
                ClickableComponent? slot = prize.ItemsToGrabMenu!.inventory?.Find(c => c.name == next.ToString());
                if (slot is not null)
                    prize.receiveLeftClick(slot.bounds.Center.X, slot.bounds.Center.Y);
            }
            else if (prize.okButton is not null && prize.readyToClose())
                prize.receiveLeftClick(prize.okButton.bounds.Center.X, prize.okButton.bounds.Center.Y);
            else
                prize.exitThisMenu(playSound: false);
        }
        if (scenario.Dump)
        {
            RunFestivalDump(fest!, tick);
            return;
        }

        // Start the contest, as saying yes to the host does. (In co-op only the farm's host can, and its lab does.)
        if (scenario.Main && !festMainAsked && tick >= 30)
        {
            festMainAsked = true;
            fest!.answerDialogueQuestion(FestHost(fest), "yes");
        }
        if (festMainAsked && !festMainOn && fest is { playerControlSequence: true } && fest.playerControlSequenceID != festSequenceAtStart && fest.festivalTimer > 0)
        {
            festMainOn = true;
            festMainTick = tick;
            festStartTile = player.TilePoint;
            festWalked = 0f;
        }
        // (The festival's own talk is clicked through, as a player would. What's said after the contest is kept: it names the winner.)
        if (festMainAsked && (!festMainOn || festContestOver) && Game1.activeClickableMenu is DialogueBox box && Game1.ticks % 20 == 0 && !box.transitioning)
        {
            if (festContestOver && festDialogue.Count < 12)
            {
                string said = box.getCurrentString() ?? "";
                if (said.Length > 0 && (festDialogue.Count == 0 || festDialogue[^1] != said))
                    festDialogue.Add(said);
            }
            box.receiveLeftClick(0, 0);
        }

        // What happens on the way, counted from the contest's start (or the scenario's, where there's no contest to start).
        bool started = !scenario.Main || festMainOn;
        int since = scenario.Main ? tick - festMainTick : tick;
        if (started && !festContestOver)
            FestivalActs(player, since);

        // The fair's games.
        if (scenario.Game == "fishing")
            RunBooth(fest, tick);
        else if (festGamesLeft > 0 || festGameOpen)
            RunHammer(fest!, tick);

        // The contest's end.
        if (festMainOn && !festContestOver && (fest is null || fest.festivalTimer <= 0 || !fest.playerControlSequence))
        {
            festContestOver = true;
            festOverTick = tick;
            festScoreAtEnd = player.festivalScore;
            festOthersAtEnd = Game1.getOnlineFarmers().Where(f => !f.IsLocalPlayer).Select(f => f.festivalScore).DefaultIfEmpty(0).Max();
            festEggsLeft = fest?.festivalProps.Count ?? -1;
            if (!scenario.After)
            {
                festEndTick = tick;
                festSettleUntil = Game1.ticks + 30;
                return;
            }
        }
        // The maze: over when the helper has been and gone (and the chest has had time to hand its prize over).
        if (!scenario.Main && scenario.Game.Length == 0 && festEverActive && !FestActive && festOverTick == 0 && tick > LastAct() + 30)
        {
            festOverTick = tick;
            festEndTick = tick;
            festSettleUntil = Game1.ticks + 240;
            return;
        }
        if (tick >= scenario.Ticks)
        {
            festNote = "time limit";
            festEndTick = tick;
            festSettleUntil = Game1.ticks + 10;
        }
    }

    /// <summary>The tick of the last thing a scenario has happen on the way.</summary>
    private int LastAct()
    {
        int last = 0;
        foreach (string act in scenario.Act.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] when = act.Split('@', 2)[1].Split(':', 2);
            last = Math.Max(last, int.Parse(when[0]) + (act.StartsWith("steer") && when.Length > 1 ? int.Parse(when[1]) : 0));
        }
        return last;
    }

    private void RunFestivalDump(Event fest, int tick)
    {
        if (scenario.Main && !festMainAsked && tick >= 30)
        {
            festMainAsked = true;
            fest.answerDialogueQuestion(FestHost(fest), "yes");
        }
        if (festMainAsked && !festMainOn && fest.playerControlSequence && fest.playerControlSequenceID != festSequenceAtStart && fest.festivalTimer > 0)
        {
            festMainOn = true;
            festMainTick = tick;
            DumpFestival(fest, "the contest has begun");
        }
        if (festMainAsked && !festMainOn && Game1.activeClickableMenu is DialogueBox box && tick % 20 == 0 && !box.transitioning)
            box.receiveLeftClick(0, 0);
        if ((!scenario.Main && tick >= 20) || (festMainOn && tick >= festMainTick + 20) || tick >= scenario.Ticks)
        {
            festEndTick = tick;
            festSettleUntil = Game1.ticks + 10;
        }
    }

    /// <summary>Things that happen during the contest, as "what@tick" separated by commas (see <c>Lab/Walking.cs</c> for most of them).</summary>
    private void FestivalActs(Farmer player, int tick)
    {
        foreach (string act in scenario.Act.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] parts = act.Split('@', 2);
            string[] when = parts[1].Split(':', 2);
            string arg = when.Length > 1 ? when[1] : "";
            int at = int.Parse(when[0]), length = parts[0] == "steer" && arg.Length > 0 ? int.Parse(arg) : 1;
            if (parts[0] == "steal")
            {
                // Somebody else in the hunt, unseen: starting where the farmer starts, every so often they take the
                // egg nearest to where they are and are then standing there, as a player collecting eggs one after
                // another is. An egg they take goes the way any picked-up egg goes.
                int every = arg.Length > 0 ? int.Parse(arg) : 240;
                if (tick < at)
                    festRival = player.getStandingPosition();
                if (tick >= at && (tick - at) % every == 0 && Fest is { } hunt && hunt.festivalProps.Count > 0)
                {
                    FieldInfo bounds = AccessTools.Field(typeof(Prop), "boundingRect");
                    Rectangle nearest = hunt.festivalProps.Select(p => (Rectangle)bounds.GetValue(p)!)
                        .OrderBy(box => Vector2.Distance(box.Center.ToVector2(), festRival)).First();
                    hunt.removeFestivalProps(nearest);
                    festRival = nearest.Center.ToVector2();
                    festStolen++;
                }
                continue;
            }
            if (tick < at || tick >= at + length)
                continue;
            switch (parts[0])
            {
                case "start":
                    // The bar's button, or the Festivals tab's.
                    bool began = (bool)AccessTools.Method(FestPilotType, "Start")!.Invoke(FestPilotNow, null)!;
                    festNotes.Add(began ? "started by the button" : "the button started nothing");
                    break;
                case "click":
                    // The bar's button, clicked with the real pointer.
                    var button = (Rectangle?)AccessTools.Property(FestPilotType, "Button")!.GetValue(FestPilotNow);
                    if (button is not Rectangle where)
                    {
                        festNotes.Add("there's no button on screen");
                        break;
                    }
                    // (Held for six drawn frames: the game looks at the mouse once a frame.)
                    FocusWindow();
                    MoveToUi(where.Center.X, where.Center.Y);
                    Tool("mousedown 1");
                    festMouseUp = Game1.ticks + 6 * Math.Max(1, speed);
                    festNotes.Add($"clicked the button at {where.Center.X},{where.Center.Y}");
                    break;
                case "steer":
                    if (tick == at)
                        festSteerFrom = player.Position;
                    SetFestSteering();
                    if (tick == at + length - 1)
                        festSteerMoved = Vector2.Distance(player.Position, festSteerFrom);
                    break;
                case "stop":
                    AccessTools.Method(FestPilotType, "Stop")!.Invoke(FestPilotNow, null);
                    break;
                case "menu":
                    Game1.activeClickableMenu = new GameMenu();
                    festMenuUntil = Game1.ticks + 40;
                    break;
                case "esc":
                    typeof(Game1).GetField("inputSimulator", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(null, null);
                    break;
                case "key":
                    FocusWindow();
                    Tool($"keyup {arg}");
                    Tool($"keydown {arg}");
                    festKey = arg;
                    festKeyUp = Game1.ticks + 6 * Math.Max(1, speed);
                    break;
                case "shot":
                    festShotDraw = drawEvery;
                    drawEvery = 1;
                    festShotName = arg;
                    festShotAt = Game1.ticks + 6;
                    break;
                default:
                    throw new InvalidOperationException($"The lab doesn't know how to '{parts[0]}' at a festival");
            }
        }
        // (A menu the lab opened is shut again a moment later, as a player would shut it.)
        if (festMenuUntil != 0 && Game1.ticks >= festMenuUntil)
        {
            festMenuUntil = 0;
            if (Game1.activeClickableMenu is GameMenu)
                Game1.exitActiveMenu();
        }
    }

    private static void SetFestSteering()
    {
        object pilot = FestPilotNow;
        object runs = AccessTools.Field(FestPilotType, "runs")!.GetValue(pilot)!;
        object run = AccessTools.Property(runs.GetType(), "Value")!.GetValue(runs)!;
        object input = AccessTools.Field(run.GetType(), "Input")!.GetValue(run)!;
        AccessTools.Field(input.GetType(), "PlayerSteering")!.SetValue(input, true);
    }

    /// <summary>Keep what the helper says about its run (it's gone once another begins).</summary>
    private void KeepTally()
    {
        object tally = AccessTools.Property(FestPilotType, "Report")!.GetValue(FestPilotNow)!;
        foreach (FieldInfo field in tally.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
            festTally[field.Name] = field.GetValue(tally);
    }

    /// <summary>The fair's fishing booth: pay and play, as saying "Play" at the booth does, and write down how the game went.</summary>
    private void RunBooth(Event? fest, int tick)
    {
        if (!festGameOpen && Game1.currentMinigame is null && tick >= 30 && festBooth.Count == 0 && fest is not null)
        {
            festGameOpen = true;
            festBooth["moneyBefore"] = Game1.player.Money;
            festBooth["tokensBefore"] = Game1.player.festivalScore;
            fest.answerDialogue("fishingGame", 0);
            return;
        }
        if (Game1.currentMinigame is StardewValley.Minigames.FishingGame booth)
        {
            festBooth["seen"] = true;
            festBooth["score"] = booth.score;
            festBooth["fish"] = booth.fishCaught;
            festBooth["perfect"] = booth.perfections;
            festBooth["tokensWon"] = booth.starTokensWon;
            return;
        }
        if (festGameOpen && festBooth.ContainsKey("seen") && Game1.currentMinigame is null && festOverTick == 0)
        {
            // Back at the fair.
            festBooth["moneySpent"] = (int)festBooth["moneyBefore"]! - Game1.player.Money;
            festBooth["tokensGained"] = Game1.player.festivalScore - (int)festBooth["tokensBefore"]!;
            festOverTick = tick;
            festEndTick = tick;
            festSettleUntil = Game1.ticks + 60;
        }
    }

    /// <summary>The fair's strength test, over and over: opened the way its booth opens it.</summary>
    private void RunHammer(Event fest, int tick)
    {
        Farmer player = Game1.player;
        if (!festGameOpen)
        {
            if (Game1.activeClickableMenu is not null || tick < 30 || Game1.ticks < festNextGame)
                return;
            festGameOpen = true;
            festScoreBeforeGame = player.festivalScore;
            festGamesLeft--;
            festGameSince = Game1.ticks;
            Game1.activeClickableMenu = new StrengthGame();
            return;
        }
        // The result is a message: click it away, as a player would, and see whether a token came of it.
        if (Game1.activeClickableMenu is StrengthGame hammer)
        {
            // Nobody has swung after ten seconds (the helper is switched off): walk away from it.
            bool swung = (bool)AccessTools.Field(typeof(StrengthGame), "clicked")!.GetValue(hammer)!;
            if (!swung && Game1.ticks - festGameSince > 600)
            {
                festNotes.Add("nobody swung");
                Game1.exitActiveMenu();
                festGameOpen = false;
                festNextGame = Game1.ticks + 20;
                if (festGamesLeft <= 0)
                {
                    festOverTick = tick;
                    festEndTick = tick;
                    festSettleUntil = Game1.ticks + 20;
                }
            }
            return;
        }
        if (Game1.activeClickableMenu is DialogueBox box)
        {
            if (Game1.ticks % 10 == 0 && !box.transitioning)
                box.receiveLeftClick(0, 0);
            return;
        }
        if (Game1.activeClickableMenu is null)
        {
            festGameOpen = false;
            festNextGame = Game1.ticks + 20 + Game1.random.Next(40);
            object tally = AccessTools.Property(FestPilotType, "Report")!.GetValue(FestPilotNow)!;
            int at = (int)AccessTools.Field(tally.GetType(), "HammerAt")!.GetValue(tally)!;
            bool won = player.festivalScore > festScoreBeforeGame;
            if (won)
                festGamesWon++;
            festNotes.Add($"{(won ? "won" : "LOST")}, swung at {at}");
            if (festGamesLeft <= 0)
            {
                festOverTick = tick;
                festEndTick = tick;
                festSettleUntil = Game1.ticks + 20;
            }
        }
    }

    private void FinishFestival()
    {
        Farmer player = Game1.player;
        festSettleUntil = 0;
        Event? fest = Fest;
        AccessTools.Property(FestPilotType, "Log")?.SetValue(null, null);
        if (festKeyUp != 0)
        {
            Tool($"keyup {festKey}");
            festKeyUp = 0;
        }
        if (festMouseUp != 0)
        {
            Tool("mouseup 1");
            festMouseUp = 0;
        }
        if (!scenario.Dump)
        {
            // (The helper's account of its last run, why it ended included: a run can be over in the tick it began.)
            if (!ReferenceEquals(AccessTools.Property(FestPilotType, "Report")!.GetValue(FestPilotNow), festReportBefore))
                KeepTally();
            object config0 = Config;
            Dictionary<string, int> pack = PackCounts(player);
            var gained = new Dictionary<string, int>();
            foreach (string id in pack.Keys.Union(festPackBefore.Keys))
            {
                int change = pack.GetValueOrDefault(id) - festPackBefore.GetValueOrDefault(id);
                if (change != 0)
                    gained[id] = change;
            }
            var result = new Dictionary<string, object?>
            {
                ["name"] = scenario.Name,
                ["kind"] = "festival",
                ["festival"] = scenario.Festival,
                ["year"] = Game1.year,
                ["ticks"] = festEndTick,
                ["note"] = festNote,
                // The game's own count: eggs, fish, or star tokens.
                ["score"] = festScoreAtEnd >= 0 ? festScoreAtEnd : player.festivalScore,
                ["contestTicks"] = festMainOn ? festOverTick - festMainTick : festOverTick,
                ["pack"] = gained,
                ["hat"] = player.hat.Value?.QualifiedItemId,
                ["from"] = $"{festStartTile.X},{festStartTile.Y}",
                ["end"] = $"{player.TilePoint.X},{player.TilePoint.Y}",
                ["walked"] = Math.Round(festWalked, 1),
                ["everActive"] = festEverActive,
                ["stillActive"] = FestActive,
                ["tally"] = festTally,
                ["steerMoved"] = Math.Round(festSteerMoved, 1),
                ["gamesWon"] = festGamesWon,
                ["booth"] = festBooth,
                ["festivalOver"] = fest is null,
                ["mail"] = player.mailReceived.Where(m => m.Contains("Festival") || m.Contains("Egg") || m.Contains("Ice")).ToList(),
                ["money"] = player.Money,
                // Whether the fishing help is still being forced on, and what the player's own switch says.
                ["forced"] = (bool)AccessTools.Property(config0.GetType(), "ContestFishing")!.GetValue(null)!,
                ["autoFishing"] = (bool)AccessTools.Property(config0.GetType(), "AutoFishing")!.GetValue(config0)!,
                ["offerAfter"] = AccessTools.Property(FestPilotType, "OnOffer")!.GetValue(FestPilotNow)!.ToString(),
                ["stolen"] = festStolen,
                ["fastBites"] = scenario.FastBites,
                ["zoom"] = Game1.options.zoomLevel,
                ["uiScale"] = Game1.options.uiScale,
                ["command"] = fest is not null && fest.CurrentCommand < fest.eventCommands.Length ? $"{fest.CurrentCommand}/{fest.eventCommands.Length}: {fest.eventCommands[fest.CurrentCommand]}" : null,
                ["menu"] = Game1.activeClickableMenu?.GetType().Name,
                ["farmhand"] = Joined,
                // The other players' scores, as this game has been told them.
                ["others"] = Game1.getOnlineFarmers().Where(f => !f.IsLocalPlayer).Select(f => f.festivalScore).ToList(),
                ["othersAtEnd"] = festOthersAtEnd,
                ["eggsLeft"] = festEggsLeft,
                ["fishingLevel"] = player.fishingLevel.Value,
                ["dialogue"] = festDialogue.ToList(),
                ["notes"] = festNotes.ToList(),
            };
            if (plan.Out.Length > 0)
                File.AppendAllText(plan.Out, JsonConvert.SerializeObject(result) + "\n");
        }
        if (plan.Trace.Length > 0 && festLog.Count > 0)
            File.AppendAllText(plan.Trace, $"===== {scenario.Name} =====\n" + string.Join("\n", festLog) + "\n");
        festLog.Clear();
        Monitor.Log($"Lab [{scenarioIndex + 1}/{plan.Scenarios.Count}] {scenario.Name}: score {(festScoreAtEnd >= 0 ? festScoreAtEnd : player.festivalScore)} ({festEndTick} ticks, {festNote}).", LogLevel.Info);

        if (Joined)
        {
            // A farmhand's festival is the host's to pack up, and there's only the one in a day.
            AccessTools.Method(FestPilotType, "Reset")!.Invoke(FestPilotNow, null);
            phase = Phase.Between;
            waitUntil = Game1.ticks + 60;
            return;
        }
        // Pack the festival up: out of the event, and back to the test area, so the next one can be walked into.
        speed = festSavedSpeed;
        drawEvery = festSavedDraw;
        SetConfig("Test.FastBites", "true");
        player.fishingLevel.Value = festSavedFishing;
        AccessTools.Method(FestPilotType, "Reset")!.Invoke(FestPilotNow, null);
        if (Game1.currentMinigame is not null)
        {
            Game1.currentMinigame.unload();
            Game1.currentMinigame = null;
        }
        if (Game1.activeClickableMenu is not null)
            Game1.exitActiveMenu();
        fest = Fest;
        if (fest is not null)
        {
            Game1.eventUp = false;
            Game1.currentLocation.currentEvent = null;
            fest.cleanup();
        }
        if (player.UsingTool)
            player.completelyStopAnimatingOrDoingAction();
        player.CanMove = true;
        player.TemporaryItem = null;
        player.festivalScore = 0;
        // (What a festival hands out is taken back, so every scenario starts with the same backpack and bare head.)
        for (int i = 0; i < player.Items.Count; i++)
            player.Items[i] = i < festItemsBefore.Count ? festItemsBefore[i] : null;
        player.hat.Value = null;
        player.mailReceived.Remove("Egg Festival");
        player.mailReceived.Remove("Ice Festival");
        Game1.dialogueUp = false;
        Game1.globalFade = false;
        Game1.fadeToBlack = false;
        Game1.weatherIcon = 0;
        Game1.whereIsTodaysFest = null;
        Game1.timeOfDay = 600;
        object range = Range;
        var centre = (Point)AccessTools.Property(range.GetType(), "ArenaCenter")!.GetValue(range)!;
        Game1.warpFarmer("Junimotone_TestRange", centre.X, centre.Y, 2);
        phase = Phase.Between;
        waitUntil = Game1.ticks + 120;
    }
}
