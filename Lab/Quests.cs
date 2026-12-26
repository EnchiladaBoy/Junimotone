using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Newtonsoft.Json;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Characters;
using StardewValley.Locations;
using StardewValley.Menus;
using StardewValley.Monsters;
using StardewValley.Objects;
using StardewValley.Quests;
using StardewValley.SpecialOrders;

namespace JunimotoneLab;

/// <summary>
/// Quest scenarios (<c>"Kind": "quest"</c>): put quests and special orders in the journal and what they ask for
/// somewhere in the world, have the mod do them, and write down what came of it. That's read from the game and
/// not from the mod: which quests the journal still has, what was paid, how far the orders are, what's in the
/// backpack, the chests and the shipping bin, and whether anyone was given a present by mistake.
/// <para>What's set up is as in the item scenarios, with the lines in <see cref="SetUpQuest"/> besides.</para>
/// </summary>
internal sealed partial class LabEntry
{
    private bool IsQuest => scenario.Kind.Equals("quest", StringComparison.OrdinalIgnoreCase);

    private static Type QuestType => AccessTools.TypeByName("Junimotone.Quests.QuestPilot") ?? throw new InvalidOperationException("Junimotone does no quests");
    private static object QuestNow => AccessTools.Property(QuestType, "Instance")!.GetValue(null) ?? throw new InvalidOperationException("The quests aren't running");
    private static bool QuestActive => (bool)AccessTools.Property(QuestType, "ActiveHere")!.GetValue(null)!;

    private readonly Dictionary<string, int> questMoments = new();
    private readonly List<string> questSaid = new(), questLines = new(), questPlaces = new(), questOrder = new();
    private readonly HashSet<string> questOpen = new();
    private readonly List<SpecialOrder> questOrders = new();
    private int questStep, questNext;
    private bool questStarted;

    /*********
    ** Setting up
    *********/
    /// <summary>"title=Knee_Therapy days=2 pay=300", at the end of any line that makes a quest.</summary>
    private static void Dress(Quest quest, IEnumerable<string> words)
    {
        foreach (string word in words)
        {
            string[] parts = word.Split('=', 2);
            if (parts.Length < 2)
                continue;
            string value = parts[1].Replace('_', ' ');
            switch (parts[0])
            {
                case "title":
                    // (The game names most kinds itself the first time it's asked, unless it thinks it has already.)
                    quest.questTitle = quest._questTitle = value;
                    AccessTools.Field(typeof(Quest), "_loadedTitle").SetValue(quest, true);
                    break;
                case "days":
                    quest.dailyQuest.Value = true;
                    quest.dayQuestAccepted.Value = Game1.Date.TotalDays;
                    quest.daysLeft.Value = int.Parse(value);
                    break;
                case "pay":
                    quest.moneyReward.Value = int.Parse(value);
                    // (Some kinds work their reward out for themselves, from this.)
                    (quest switch { SlayMonsterQuest slay => slay.reward, ResourceCollectionQuest collect => collect.reward, FishingQuest fish => fish.reward, _ => new Netcode.NetInt() }).Value = int.Parse(value);
                    break;
                case "next":
                    quest.nextQuests.Add(value);
                    break;
            }
        }
    }

    /// <summary>One line of <c>Set</c> that the item scenarios don't know. False if this doesn't either.</summary>
    private bool SetUpQuest(string[] words)
    {
        Farmer player = Game1.player;
        switch (words[0])
        {
            // slay Green_Slime*3 Gil
            case "slay":
            {
                (string monster, int count, _) = Stack(words[1].Replace('_', ' '));
                AddQuest(new SlayMonsterQuest
                {
                    questTitle = "Lab hunt", _questTitle = "Lab hunt", monsterName = { Value = monster }, numberToKill = { Value = count },
                    target = { Value = words[2] }, targetMessage = "Well done.", monster = { Value = new Monster(monster, Vector2.Zero) }, ignoreFarmMonsters = { Value = true },
                });
                return true;
            }

            // greet Robin Pierre ...
            case "greet":
            {
                var quest = new SocializeQuest();
                Dress(quest, new[] { "title=Introductions" });
                foreach (string name in words.Skip(1).Where(word => !word.Contains('=')))
                {
                    quest.whoToGreet.Add(name);
                    player.friendshipData.Remove(name);
                }
                quest.total.Value = quest.whoToGreet.Count;
                AddQuest(quest);
                return true;
            }

            // go Beach
            case "go":
                AddQuest(new GoSomewhereQuest(words[1]) { questTitle = "Lab outing", _questTitle = "Lab outing" });
                return true;

            // A quest nothing here can do: it's only a sentence.
            case "riddle":
                AddQuest(new Quest { questTitle = "Lab riddle", _questTitle = "Lab riddle", currentObjective = "Do something clever.", _currentObjective = "Do something clever." });
                return true;

            // finished 300      (done, and the money still to be collected)
            case "finished":
            {
                var quest = new ItemDeliveryQuest { target = { Value = "Jodi" }, ItemId = { Value = "(O)24" } };
                AddQuest(quest);
                if (!words.Any(word => word.StartsWith("title=")))
                    Dress(quest, new[] { "title=Lab finished" });
                quest.completed.Value = true;
                quest.moneyReward.Value = int.Parse(words[1]);
                return true;
            }

            // unseen 739330         (that cutscene hasn't been)
            case "unseen":
                foreach (string id in words.Skip(1))
                    player.eventsSeen.Remove(id);
                return true;

            // friends 750 Robin
            case "friends":
                foreach (string name in words.Skip(2))
                {
                    if (!player.friendshipData.TryGetValue(name, out Friendship? friendship))
                        player.friendshipData.Add(name, friendship = new Friendship());
                    friendship.Points = int.Parse(words[1]);
                }
                return true;

            case "health":
                player.health = int.Parse(words[1]);
                return true;

            // sleep Jodi
            case "sleep":
            {
                NPC npc = Game1.getCharacterFromName(words[1]);
                npc.isSleeping.Value = true;
                itemUndo.Add(() => npc.isSleeping.Value = false);
                return true;
            }

            // walk Jodi Town<Beach      (sets off for there, on their own feet)
            case "walk":
            {
                NPC npc = Game1.getCharacterFromName(words[1]);
                (GameLocation place, Point tile) = At(words[2]);
                npc.controller = new StardewValley.Pathfinding.PathFindController(npc, place, tile, 2);
                return true;
            }

            default:
                return false;
        }
    }

    /*********
    ** Running
    *********/
    private void BeginQuest()
    {
        questOrders.Clear();
        PrepareItem();
        Farmer player = Game1.player;
        foreach (Friendship friendship in player.friendshipData.Values)
        {
            friendship.GiftsToday = 0;
            friendship.GiftsThisWeek = 0;
            friendship.TalkedToToday = false;
        }
        Game1.getFarm().getShippingBin(player).Clear();
        questOrders.AddRange(player.team.specialOrders);
        questMoments.Clear();
        questSaid.Clear();
        questLines.Clear();
        questPlaces.Clear();
        questOrder.Clear();
        questOpen.Clear();
        foreach (Quest quest in player.questLog.Where(quest => !quest.completed.Value))
            questOpen.Add(quest.questTitle);
        questStarted = false;
        questStep = 0;
        itemClickStep = 0;
        itemAnswerAt = 0;
        AccessTools.Property(QuestType, "Log")!.SetValue(null, scenario.Verbose ? new Action<string>(line => itemLog.Add($"t{Game1.ticks - scenarioStart} QUEST {line}")) : null);
        AccessTools.Method(HomePilotType, "Reset")!.Invoke(HomePilotNow, null);
        Game1.hudMessages.Clear();
        Cost.Report();
        Cost.SlowOnes();
        scenarioStart = Game1.ticks;
        phase = Phase.Running;
        if (scenario.Pick.Length > 0)
        {
            questStep = 1;
            questNext = Game1.ticks + 20;
        }
        else
            StartQuest();
    }

    private void StartQuest()
    {
        questStarted = true;
        string? only = null;
        if (scenario.Want is not ("quest" or ""))
        {
            // (One of them, by a bit of its name.)
            Type book = AccessTools.TypeByName("Junimotone.Quests.QuestBook");
            foreach (object job in (IEnumerable)AccessTools.Method(book, "Read")!.Invoke(null, new object[] { Game1.player })!)
            {
                if (((string)AccessTools.Field(job.GetType(), "Title")!.GetValue(job)!).Contains(scenario.Want, StringComparison.OrdinalIgnoreCase))
                    only = (string)AccessTools.Field(job.GetType(), "Quest")!.GetValue(job)!;
            }
            if (only is null)
                throw new InvalidOperationException($"No quest called '{scenario.Want}'");
        }
        if (!(bool)AccessTools.Method(QuestType, "Start")!.Invoke(QuestNow, new object?[] { only })!)
        {
            itemNote = "didn't start";
            itemStopTick = 0;
            itemSettleUntil = Game1.ticks + 20;
        }
    }

    private void RunQuest()
    {
        Farmer player = Game1.player;
        foreach (HUDMessage message in Game1.hudMessages)
        {
            if (message.message is { Length: > 0 } text && !questSaid.Contains(text))
                questSaid.Add(text);
        }
        // In which order they were finished, going by the journal.
        foreach (string title in questOpen.Where(title => !player.questLog.Any(quest => quest.questTitle == title && !quest.completed.Value)).ToList())
        {
            questOpen.Remove(title);
            questOrder.Add(title);
        }
        foreach (Quest quest in player.questLog)
        {
            if (!quest.completed.Value && !questOrder.Contains(quest.questTitle))
                questOpen.Add(quest.questTitle);
        }
        if (itemSettleUntil != 0)
        {
            if (Game1.ticks >= itemSettleUntil && ((!player.UsingTool && !player.isEating) || Game1.ticks >= itemSettleUntil + 1800))
                FinishQuest(null);
            return;
        }
        if (!scenario.Clock)
        {
            Game1.gameTimeInterval = 0;
            Game1.timeOfDay = scenario.StartTime;
        }
        if (ReferenceEquals(Game1.currentLocation, itemLastPlace))
            itemWalked += Vector2.Distance(player.Position, itemLast) / 64f;
        itemLast = player.Position;
        itemLastPlace = Game1.currentLocation;
        if (Game1.currentLocation is { } here && (questPlaces.Count == 0 || questPlaces[^1] != here.NameOrUniqueName))
            questPlaces.Add(here.NameOrUniqueName);
        string menuName = Game1.activeClickableMenu?.GetType().Name ?? "";
        if (menuName.Length > 0 && (itemMenus.Count == 0 || itemMenus[^1] != menuName))
            itemMenus.Add(menuName);
        else if (menuName.Length == 0 && itemMenus.Count > 0 && itemMenus[^1] != "-")
            itemMenus.Add("-");
        if (questStarted && QuestActive)
        {
            object run = RunOf(QuestType, QuestNow);
            var line = (string)AccessTools.Method(QuestType, "Doing")!.Invoke(null, new[] { run })!;
            if (questLines.Count == 0 || questLines[^1] != line)
                questLines.Add(line);
        }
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
        if (questStep != 0)
        {
            ClickQuest();
            return;
        }
        AnswerQuest();
        ActQuest(Game1.ticks - scenarioStart);

        if (QuestActive)
            itemEverActive = true;
        else if (questStarted)
        {
            itemStopTick = Game1.ticks - scenarioStart;
            itemSettleUntil = Game1.ticks + 30;
            return;
        }
        if (Game1.ticks - scenarioStart >= scenario.Ticks)
        {
            itemNote = "time limit";
            itemStopTick = Game1.ticks - scenarioStart;
            AccessTools.Method(QuestType, "Stop")!.Invoke(QuestNow, new object[] { "Quests stopped: lab", false });
            itemSettleUntil = Game1.ticks + 30;
        }
    }

    /// <summary>
    /// The question about the player's own things, clicked the way a player would: "yes", "no", "esc", "enter" (the key),
    /// or "untick:Text" (the lines with that in them get a click first). With a "|" between, one answer for each time it asks.
    /// </summary>
    private void AnswerQuest()
    {
        if (Game1.activeClickableMenu is not { } ask || ask.GetType().Name != "QuestAskMenu")
        {
            itemAnswerAt = 0;
            return;
        }
        if (itemAnswerAt == 0)
        {
            itemAnswerAt = Game1.ticks + (scenario.Shot.Length > 0 ? 60 : 30);
            var lines = ((IEnumerable)AccessTools.Property(ask.GetType(), "Lines")!.GetValue(ask)!).Cast<object>()
                .Select(line => $"{AccessTools.Field(line.GetType(), "Name")!.GetValue(line)}, {AccessTools.Field(line.GetType(), "Where")!.GetValue(line)} = {AccessTools.Property(line.GetType(), "Total")!.GetValue(line)}g");
            itemNotes.Add($"question {itemNotes.Count(note => note.StartsWith("question")) + 1}: {string.Join("; ", lines)}; to pay {AccessTools.Property(ask.GetType(), "ToPay")!.GetValue(ask)}");
            if (scenario.Shot.Length > 0)
            {
                // (At this speed most ticks aren't drawn.)
                walkShotDraw = drawEvery;
                drawEvery = 1;
                walkShotName = scenario.Shot;
                walkShotAt = Game1.ticks + 30;
            }
            return;
        }
        if (Game1.ticks != itemAnswerAt)
            return;
        string[] answers = scenario.Buy.Split('|');
        string answer = answers[Math.Min(answers.Length - 1, itemNotes.Count(note => note.StartsWith("question")) - 1)];
        void Click(Rectangle at) => ask.receiveLeftClick(at.Center.X, at.Center.Y);
        ClickableComponent Button(string name) => (ClickableComponent)AccessTools.Field(ask.GetType(), name)!.GetValue(ask)!;
        if (answer.StartsWith("untick:"))
        {
            var slots = (List<ClickableComponent>)AccessTools.Field(ask.GetType(), "slots")!.GetValue(ask)!;
            int at = 0;
            foreach (object line in (IEnumerable)AccessTools.Property(ask.GetType(), "Lines")!.GetValue(ask)!)
            {
                string text = $"{AccessTools.Field(line.GetType(), "Name")!.GetValue(line)} {AccessTools.Field(line.GetType(), "Where")!.GetValue(line)} {AccessTools.Field(line.GetType(), "For")!.GetValue(line)}";
                if (text.Contains(answer.Substring(7), StringComparison.OrdinalIgnoreCase))
                    Click(slots[at].bounds);
                at++;
            }
            answer = "yes";
        }
        switch (answer)
        {
            case "yes":
                Click(Button("takeButton").bounds);
                break;
            case "enter":
                ask.receiveKeyPress(Keys.Enter);
                break;
            case "no":
                Click(Button("withoutButton").bounds);
                break;
            case "esc":
                ask.receiveKeyPress(Keys.Escape);
                break;
            case "wait":
                break;
            default:
                throw new InvalidOperationException($"The lab doesn't know how to answer '{answer}'");
        }
    }

    /// <summary>
    /// What happens on the way (<c>Act</c>): "what@when:argument" with semicolons between. When is a tick, a place ("Town"), or
    /// a moment: "chest", "shop", "box", "bin", "journal", "ask" (that menu is up), "mine", "fishing", "eating", "event",
    /// "done" (a first quest has been finished), "beside:Name".
    /// </summary>
    private void ActQuest(int tick)
    {
        Farmer player = Game1.player;
        foreach (string act in scenario.Act.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] parts = act.Split('@', 2), when = parts[1].Split(':', 2);
            string arg = when.Length > 1 ? when[1] : "";
            int length = parts[0] == "steer" && arg.Length > 0 ? int.Parse(arg) : 1;
            if (!int.TryParse(when[0], out int at))
            {
                if (!questMoments.TryGetValue(act, out at))
                {
                    bool now = when[0] switch
                    {
                        "chest" => Game1.activeClickableMenu is ItemGrabMenu { shippingBin: false },
                        "bin" => Game1.activeClickableMenu is ItemGrabMenu { shippingBin: true },
                        "shop" => Game1.activeClickableMenu is ShopMenu,
                        "box" => Game1.activeClickableMenu is QuestContainerMenu,
                        "journal" => Game1.activeClickableMenu is QuestLog,
                        "ask" => Game1.activeClickableMenu?.GetType().Name == "QuestAskMenu",
                        "talking" => Game1.activeClickableMenu is DialogueBox,
                        "mine" => Game1.currentLocation is MineShaft,
                        "fishing" => player.CurrentTool is StardewValley.Tools.FishingRod { isFishing: true },
                        "eating" => player.isEating,
                        "event" => Game1.CurrentEvent is not null,
                        "done" => questOrder.Count > 0,
                        "errand" => ErrandActive,
                        "walk" => WalkActive && !ErrandActive,
                        _ => Game1.currentLocation?.NameOrUniqueName == when[0] && !Game1.globalFade,
                    };
                    if (!now)
                        continue;
                    questMoments[act] = at = tick + (when[0] is "event" ? 60 : 8);
                }
            }
            if (tick < at || tick >= at + length)
                continue;
            switch (parts[0])
            {
                case "steer":
                    foreach (object run in new[] { RunOf(QuestType, QuestNow), ErrandRun, RunOf(WalkPilotType, WalkPilotNow) })
                    {
                        object input = AccessTools.Field(run.GetType(), "Input")!.GetValue(run)!;
                        AccessTools.Field(input.GetType(), "PlayerSteering")!.SetValue(input, true);
                    }
                    break;
                case "menu":
                    Game1.activeClickableMenu = new GameMenu();
                    break;
                case "close":
                    Game1.exitActiveMenu();
                    break;
                case "hurt":
                    player.health -= 5;
                    break;
                case "esc":
                    typeof(Game1).GetField("inputSimulator", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(null, null);
                    break;
                case "skip":
                    itemNotes.Add($"cutscene {Game1.CurrentEvent?.id}");
                    Game1.CurrentEvent?.skipEvent();
                    break;
                case "take":
                    // Somebody else empties every chest.
                    foreach (Chest chest in itemChests.Values)
                        chest.GetItemsForPlayer().Clear();
                    break;
                case "drop":
                    // It's gone from the backpack.
                    for (int i = 0; i < player.Items.Count; i++)
                    {
                        if (player.Items[i]?.QualifiedItemId == arg)
                            player.Items[i] = null;
                    }
                    break;
                case "set":
                    SetUp(arg);
                    break;
                case "clean":
                    CleanWorld();
                    break;
                case "money":
                    player.Money = int.Parse(arg);
                    break;
                case "time":
                    scenario.StartTime = int.Parse(arg);
                    break;
                case "shot":
                    walkShotDraw = drawEvery;
                    drawEvery = 1;
                    walkShotName = arg;
                    walkShotAt = Game1.ticks + 6;
                    break;
                case "go":
                    // (Another of the mod's helpers, asked for on the way.)
                    AccessTools.Method(ForageType, "Start")!.Invoke(ForageNow, null);
                    break;
                case "key":
                    FocusWindow();
                    Tool($"keyup {arg}");
                    Tool($"keydown {arg}");
                    walkKey = arg;
                    walkKeyUp = Game1.ticks + 6 * Math.Max(1, speed);
                    break;
                default:
                    throw new InvalidOperationException($"The lab doesn't know how to '{parts[0]}'");
            }
        }
    }

    /// <summary>
    /// The start by hand: the real key (<c>Pick</c> "key"), or the real pointer on the Overview's Start button ("overview"), on the
    /// Quests page's ("page"), or on the Do it button of the quest called <c>Type</c> ("row"). And then the real pointer on the question's button.
    /// </summary>
    private void ClickQuest()
    {
        if (Game1.ticks < questNext)
            return;
        questNext = Game1.ticks + 12;
        Type menuType = AccessTools.TypeByName("Junimotone.Menu.AssistMenu");
        object? menu = AccessTools.Property(menuType, "Current")!.GetValue(null);
        string key = scenario.Pick == "key" ? "F1" : "F7";
        void Lost(string why)
        {
            TakePicture("quest-lost");
            itemNote = why;
            itemSettleUntil = Game1.ticks + 1;
            questStep = 0;
            speed = savedSpeedForGo;
            drawEvery = savedDrawForGo;
        }
        switch (questStep++)
        {
            case 1:
                savedSpeedForGo = speed;
                savedDrawForGo = drawEvery;
                speed = 1;
                drawEvery = 1;
                FocusWindow();
                questNext = Game1.ticks + 40;
                break;
            case 2:
                Tool($"keydown {key}");
                break;
            case 3:
                Tool($"keyup {key}");
                questNext = Game1.ticks + 40;
                if (scenario.Pick == "key")
                    questStep = 8;
                break;
            case 4:
                if (menu is null)
                {
                    Lost("the key didn't open the menu");
                    return;
                }
                if (scenario.Pick == "overview")
                    (menu as IClickableMenu)?.receiveScrollWheelAction(-1);
                else
                    AccessTools.Method(menuType, "ShowTab")!.Invoke(menu, new object[] { "quests" });
                questNext = Game1.ticks + 60;
                break;
            case 5:
                Point? button = menu is null ? null : scenario.Pick switch
                {
                    "overview" => RowSpot(menuType, menu, "HelperRow", "EndBounds", "Quests"),
                    "page" => ButtonSpot(menuType, menu, "Do my quests"),
                    _ => RowSpot(menuType, menu, "QuestRow", "DoBounds", scenario.Type),
                };
                if (button is not Point spot)
                {
                    Lost("there's no button for it on screen");
                    return;
                }
                MoveToUi(spot.X, spot.Y);
                break;
            case 6:
                TakePicture($"quest-{scenario.Pick}");
                Tool("mousedown 1");
                questNext = Game1.ticks + 6;
                break;
            case 7:
                Tool("mouseup 1");
                break;
            case 8:
                questNext = Game1.ticks + 30;
                break;
            case 9:
                questStarted = true;
                if (Game1.activeClickableMenu is not { } ask || ask.GetType().Name != "QuestAskMenu")
                {
                    questStep = 12;
                    return;
                }
                Point yes = ((ClickableComponent)AccessTools.Field(ask.GetType(), "takeButton")!.GetValue(ask)!).bounds.Center;
                itemNotes.Add("question 1: by hand");
                MoveToUi(yes.X, yes.Y);
                break;
            case 10:
                TakePicture("quest-question");
                Tool("mousedown 1");
                questNext = Game1.ticks + 6;
                break;
            case 11:
                Tool("mouseup 1");
                break;
            default:
                questStep = 0;
                questStarted = true;
                speed = savedSpeedForGo;
                drawEvery = savedDrawForGo;
                scenarioStart = Game1.ticks;
                break;
        }
    }

    private void FinishQuest(string? note)
    {
        Farmer player = Game1.player;
        itemSettleUntil = 0;
        questStep = 0;
        note ??= itemNote;
        if (walkKeyUp != 0)
        {
            Tool($"keyup {walkKey}");
            walkKeyUp = 0;
        }
        foreach (Type type in new[] { QuestType, ForageType, WalkPilotType, ErrandType, MinePilotType })
            AccessTools.Property(type, "Log")!.SetValue(null, null);
        object tally = AccessTools.Property(QuestType, "Report")!.GetValue(QuestNow)!;
        object? Said(string name) => AccessTools.Field(tally.GetType(), name)!.GetValue(tally);
        var left = new Dictionary<string, string>();
        foreach (object pair in (IEnumerable)Said("Left")!)
        {
            var (title, why) = ((string, string))pair;
            left[title] = left.TryGetValue(title, out string? had) ? $"{had} / {why}" : why;
        }
        var pack = new Dictionary<string, int>();
        foreach (Item? item in player.Items)
        {
            if (item is not null and not StardewValley.Tool and not Furniture)
                pack[item.QualifiedItemId] = pack.GetValueOrDefault(item.QualifiedItemId) + item.Stack;
        }
        Point at = player.TilePoint;
        var result = new Dictionary<string, object?>
        {
            ["name"] = scenario.Name,
            ["kind"] = "quest",
            ["ticks"] = itemStopTick,
            ["note"] = note,
            // What the mod says about it.
            ["how"] = Said("How")!.ToString(),
            ["ended"] = Said("Ended"),
            ["done"] = Said("Done"),
            ["left"] = left,
            ["steps"] = Said("Steps"),
            ["asked"] = Said("Asked"),
            ["questions"] = Said("Questions"),
            ["collected"] = Said("Collected"),
            ["given"] = Said("Given"),
            ["greeted"] = Said("Greeted"),
            ["slowest"] = Math.Round((double)Said("SlowestMs")!, 1),
            ["slowestAt"] = Said("SlowestAt"),
            ["slow"] = Cost.SlowOnes(),
            // And what the game does.
            ["finished"] = questOrder.ToList(),
            ["open"] = player.questLog.Where(quest => !quest.completed.Value).Select(quest => quest.questTitle).ToList(),
            ["uncollected"] = player.questLog.Where(quest => quest.completed.Value && quest.HasReward()).Select(quest => quest.questTitle).Concat(player.team.specialOrders.Where(order => order.HasMoneyReward()).Select(order => order.questKey.Value)).ToList(),
            ["orders"] = questOrders.ToDictionary(order => order.questKey.Value, order => order.questState.Value.ToString()),
            ["parts"] = questOrders.ToDictionary(order => order.questKey.Value, order => order.objectives.Select(part => $"{part.GetCount()}/{part.GetMaxCount()}").ToList()),
            ["earned"] = player.Money - itemMoneyBefore,
            ["presents"] = player.friendshipData.Pairs.Where(pair => pair.Value.GiftsToday > 0).Select(pair => pair.Key).ToList(),
            ["met"] = player.friendshipData.Keys.ToList(),
            ["bin"] = Game1.getFarm().getShippingBin(player).Where(item => item is not null).GroupBy(item => item.QualifiedItemId).ToDictionary(group => group.Key, group => group.Sum(item => item.Stack)),
            ["pack"] = pack,
            ["chests"] = itemChests.ToDictionary(pair => pair.Key, pair => pair.Value.GetItemsForPlayer().Where(item => item is not null).GroupBy(item => item.QualifiedItemId).ToDictionary(group => group.Key, group => group.Sum(item => item.Stack))),
            ["slot"] = player.CurrentToolIndex,
            ["firstTool"] = player.Items.Count > 0 ? player.Items[0]?.QualifiedItemId ?? "" : "",
            ["from"] = $"{walkFromPlace?.NameOrUniqueName}:{walkFromTile.X},{walkFromTile.Y}",
            ["end"] = $"{Game1.currentLocation?.NameOrUniqueName}:{at.X},{at.Y}",
            ["endPlace"] = Game1.currentLocation?.NameOrUniqueName ?? "",
            ["places"] = questPlaces.ToList(),
            ["menus"] = itemMenus.ToList(),
            ["menuOpen"] = Game1.activeClickableMenu?.GetType().Name ?? "",
            ["said"] = questSaid.ToList(),
            ["lines"] = questLines.ToList(),
            ["walked"] = Math.Round(itemWalked, 1),
            ["health"] = player.health,
            ["energy"] = player.Stamina,
            ["time"] = Game1.timeOfDay,
            ["deepest"] = MineShaft.lowestLevelReached,
            ["notes"] = itemNotes.ToList(),
            ["bars"] = Bars.Report(),
            ["farmhand"] = !Game1.IsMasterGame,
            ["busy"] = new[] { ("mining", (bool)AccessTools.Property(MinePilotType, "ActiveHere")!.GetValue(null)!), ("farming", FarmActive), ("walking", WalkActive), ("an errand", ErrandActive), ("foraging", ForageActive), ("quests", QuestActive) }.Where(pair => pair.Item2).Select(pair => pair.Item1).ToList(),
            ["canMove"] = player.CanMove || HomeStage == "Going",
            ["home"] = HomeStage,
        };
        if (plan.Out.Length > 0)
            File.AppendAllText(plan.Out, JsonConvert.SerializeObject(result) + "\n");
        if (plan.Trace.Length > 0 && itemLog.Count > 0)
            File.AppendAllText(plan.Trace, $"===== {scenario.Name} =====\n" + string.Join("\n", itemLog) + "\n");
        itemLog.Clear();
        Monitor.Log($"Lab [{scenarioIndex + 1}/{plan.Scenarios.Count}] {scenario.Name}: {result["how"]}: {result["ended"]} ({itemStopTick} ticks, {result["end"]}).", LogLevel.Info);

        foreach (Type type in new[] { ForageType, ErrandType, WalkPilotType, MinePilotType })
        {
            if (AccessTools.Method(type, "Reset") is { } reset && AccessTools.Property(type, "Instance")!.GetValue(null) is { } pilot && reset.GetParameters().Length == 0)
                reset.Invoke(pilot, null);
        }
        AccessTools.Method(HomePilotType, "Reset")!.Invoke(HomePilotNow, null);
        if (Game1.CurrentEvent is { } scene)
            scene.skipEvent();
        if (Game1.activeClickableMenu is not null)
            Game1.exitActiveMenu();
        Game1.eventUp = false;
        foreach (Action undo in Enumerable.Reverse(itemUndo))
            undo();
        itemUndo.Clear();
        player.questLog.Clear();
        player.team.specialOrders.Clear();
        Game1.hudMessages.Clear();
        player.health = player.maxHealth;
        phase = Phase.Between;
        waitUntil = Game1.ticks + 30;
    }
}
