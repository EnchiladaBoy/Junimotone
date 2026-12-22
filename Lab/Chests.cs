using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Network;
using StardewValley.Objects;

namespace JunimotoneLab;

/// <summary>
/// Farming scenarios with chests that have things in them: the lab stocks the chests, answers the mod's
/// question by clicking in it, and afterwards writes down what the question said, how often it came up,
/// how often a chest was opened, and what's left in each.
/// </summary>
internal sealed partial class LabEntry
{
    private readonly Dictionary<string, Chest> stockedChests = new();
    private readonly List<object> chestQuestions = new();
    private readonly Queue<string> answerSteps = new();
    private object? askSeen;
    private int chestOpenedAt, answerAt, chestsAsked, chestsOpened, runsMade, farmDayBefore;
    private bool chestWasOpen, troubleMade;

    private static bool IsAsk(IClickableMenu? menu) => menu?.GetType().FullName == "Junimotone.Menu.FetchMenu";

    /// <summary>Whether the lab is playing someone who has the chest open: asking for its lock then comes to nothing.</summary>
    private static bool chestsLocked;
    private static bool lockHooked;

    private static bool BeforeRequestLock() => !chestsLocked;

    private void StockChests(GameLocation place)
    {
        stockedChests.Clear();
        chestQuestions.Clear();
        answerSteps.Clear();
        foreach (string step in scenario.Answer)
            answerSteps.Enqueue(step);
        askSeen = null;
        chestsOpened = chestsAsked = 0;
        runsMade = 1;
        chestWasOpen = troubleMade = false;
        chestsLocked = scenario.ChestTrouble == "lock";
        if (chestsLocked && !lockHooked)
        {
            new Harmony("JunimotoneLab.Chests").Patch(AccessTools.Method(typeof(NetMutex), nameof(NetMutex.RequestLock)), prefix: new HarmonyMethod(typeof(LabEntry), nameof(BeforeRequestLock)));
            lockHooked = true;
        }
        farmDayBefore = Game1.dayOfMonth;
        bool pad = scenario.Pad || scenario.Answer.Any(step => step.StartsWith("pad:"));
        Game1.options.snappyMenus = Game1.options.gamepadControls = pad;
        if (scenario.FarmDay > 0)
            Game1.dayOfMonth = scenario.FarmDay;

        // What was said no to in the last scenario was said no to today, as far as the mod knows: start afresh.
        AccessTools.Method(FarmPilotType, "Reset")!.Invoke(FarmPilotNow, null);
        Game1.player.team.GetOrCreateGlobalInventory("JunimoChests").Clear();

        PutChests(place, scenario.Chests);
    }

    /// <summary>Put chests with things in them down on the plot.</summary>
    private void PutChests(GameLocation place, IReadOnlyList<string> chests, string prefix = "")
    {
        foreach (string entry in chests)
        {
            string[] parts = entry.Split(':', 2);
            string[] at = parts[0].Split(',');
            var tile = new Vector2(farmOrigin.X + int.Parse(at[0]), farmOrigin.Y + int.Parse(at[1]));
            string id = at.Length > 2 ? at[2] switch { "big" => "BigChest", "junimo" => "256", _ => throw new InvalidOperationException($"No kind of chest called '{at[2]}'") } : "130";
            place.objects.Remove(tile);
            place.terrainFeatures.Remove(tile);
            var chest = new Chest(playerChest: true, tile, id);
            place.objects.Add(tile, chest);
            foreach (string stack in parts[1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string[] what = stack.Split('*');
                chest.GetItemsForPlayer().Add(ItemRegistry.Create(what[0], what.Length > 1 ? int.Parse(what[1]) : 1));
            }
            stockedChests[$"{prefix}{at[0]},{at[1]}"] = chest;
        }
    }

    /// <summary>Once a tick while a farming scenario runs: answer the question, and count the chests being opened.</summary>
    private void WatchChests()
    {
        IClickableMenu? menu = Game1.activeClickableMenu;
        bool open = menu is ItemGrabMenu;
        bool openBefore = chestWasOpen;
        if (open && !openBefore)
            chestsOpened++;
        chestWasOpen = open;
        if (open && !openBefore)
            chestOpenedAt = Game1.ticks;
        if (open && scenario.ChestTrouble == "shut" && !troubleMade && Game1.ticks > chestOpenedAt + 17)
        {
            troubleMade = true;
            menu!.exitThisMenu();
            return;
        }

        if (!IsAsk(menu))
        {
            if (askSeen is not null && scenario.ChestTrouble == "empty" && !troubleMade)
            {
                troubleMade = true;
                foreach (Chest chest in stockedChests.Values)
                    chest.GetItemsForPlayer().Clear();
            }
            return;
        }
        if (!ReferenceEquals(menu, askSeen))
        {
            askSeen = menu;
            answerAt = Game1.ticks + 10;
            chestsAsked++;
            chestQuestions.Add(ReadAsk(menu!));
            return;
        }
        if (Game1.ticks < answerAt || answerSteps.Count == 0)
            return;
        answerAt = Game1.ticks + 5;
        string[] step = answerSteps.Dequeue().Split(':', 2);
        switch (step[0])
        {
            case "tick":
            case "untick":
                Point? line = AskPoint(menu!, step[1]);
                if (line is Point at)
                    menu!.receiveLeftClick(at.X, at.Y);
                chestQuestions.Add(ReadAsk(menu!));
                break;
            case "take":
            case "without":
                Point button = AskPoint(menu!, step[0] == "take" ? "Fetch and start" : "Start without")!.Value;
                menu!.receiveLeftClick(button.X, button.Y);
                break;
            case "pad":
                // A controller, the way the game passes it on: the stick moves the pointer from line to line, A clicks where it is.
                int way = Array.IndexOf(new[] { "up", "right", "down", "left" }, step[1]);
                if (way >= 0)
                    menu!.applyMovementKey(way);
                else if (step[1] == "end")
                {
                    // Down through the whole list, to the button under it, and back up one: the last line of all.
                    for (int i = 0; i < 40 && menu!.currentlySnappedComponent?.name != "Fetch and start"; i++)
                        menu.applyMovementKey(2);
                    menu!.applyMovementKey(0);
                }
                else if (menu!.currentlySnappedComponent is { } on)
                    menu.receiveLeftClick(on.bounds.Center.X, on.bounds.Center.Y);
                chestQuestions.Add(ReadAsk(menu!));
                break;
            case "enter":
                menu!.receiveKeyPress(Keys.Enter);
                break;
            case "esc":
                menu!.receiveKeyPress(Keys.Escape);
                break;
            default:
                throw new InvalidOperationException($"The lab doesn't know how to answer '{step[0]}'");
        }
    }

    private static List<object> AskRows(IClickableMenu ask)
    {
        object list = AccessTools.Property(ask.GetType(), "List")!.GetValue(ask)!;
        return ((System.Collections.IEnumerable)AccessTools.Field(list.GetType(), "Rows")!.GetValue(list)!).Cast<object>().ToList();
    }

    private static T Of<T>(object row, string field) => (T)AccessTools.Field(row.GetType(), field)!.GetValue(row)!;

    private static object ReadAsk(IClickableMenu ask) => AskRows(ask).ToDictionary(row => Of<string>(row, "Id"), row => new
    {
        ticked = Of<bool>(row, "Ticked"), take = Of<int>(row, "Take"), available = Of<int>(row, "Available"), late = Of<bool>(row, "Late"), noSlot = Of<bool>(row, "NoSlot"),
    });

    /// <summary>The middle of a line (by the item's name) or a button on the question, scrolling to it if it has to.</summary>
    private static Point? AskPoint(IClickableMenu ask, string name)
    {
        foreach (string button in new[] { "takeButton", "withoutButton" })
        {
            var component = (ClickableComponent)AccessTools.Field(ask.GetType(), button)!.GetValue(ask)!;
            if (component.name == name)
                return component.bounds.Center;
        }
        int index = AskRows(ask).FindIndex(row => Of<string>(row, "Name") == name);
        if (index < 0)
            return null;
        var slots = (List<ClickableComponent>)AccessTools.Field(ask.GetType(), "slots")!.GetValue(ask)!;
        int First() => (int)AccessTools.Field(ask.GetType(), "first")!.GetValue(ask)!;
        for (int i = 0; i < 50 && index < First(); i++)
            ask.receiveScrollWheelAction(1);
        for (int i = 0; i < 50 && index >= First() + slots.Count; i++)
            ask.receiveScrollWheelAction(-1);
        return slots[index - First()].bounds.Center;
    }

    /// <summary>The chores are over: whether to press the key a second time.</summary>
    private bool StartAgain()
    {
        if (!scenario.Again || runsMade > 1)
            return false;
        runsMade++;
        answerSteps.Clear();
        foreach (string step in scenario.AnswerAgain)
            answerSteps.Enqueue(step);
        AccessTools.Method(FarmPilotType, "Toggle")!.Invoke(FarmPilotNow, null);
        return FarmActive;
    }

    private Dictionary<string, Dictionary<string, int>> ChestsAfter()
    {
        chestsLocked = false;
        Game1.options.snappyMenus = Game1.options.gamepadControls = false;
        if (scenario.FarmDay > 0)
            Game1.dayOfMonth = farmDayBefore;
        return stockedChests.ToDictionary(pair => pair.Key, pair =>
        {
            var left = new Dictionary<string, int>();
            foreach (Item? item in pair.Value.GetItemsForPlayer())
            {
                if (item is not null)
                    left[item.QualifiedItemId] = left.GetValueOrDefault(item.QualifiedItemId) + item.Stack;
            }
            return left;
        });
    }
}
