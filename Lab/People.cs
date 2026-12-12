using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Newtonsoft.Json;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;

namespace StardewAssistLab;

/// <summary>
/// Two more kinds of scenario.
/// "people": play a day and, at set times, compare where the mod's schedule guess puts every villager
/// (what a co-op farmhand is shown) with where they really are (which this single-player game knows).
/// "shot": open one of the mod's menu tabs and hold it on screen so a picture can be taken.
/// </summary>
internal sealed partial class LabEntry
{
    private bool IsPeople => scenario.Kind.Equals("people", StringComparison.OrdinalIgnoreCase);
    private bool IsShot => scenario.Kind.Equals("shot", StringComparison.OrdinalIgnoreCase);

    private static Type WhereType => AccessTools.TypeByName("StardewAssist.People.Whereabouts");

    private int nextTime;
    private readonly List<Dictionary<string, object?>> checks = new();
    private double firstGuessMs;

    private static List<(string Key, string Name, string Place, string Detail, bool Estimated)> FindPeople(bool asFarmhand)
    {
        AccessTools.Property(WhereType, "EstimateEverything")!.SetValue(null, asFarmhand);
        Type order = AccessTools.TypeByName("StardewAssist.PeopleOrder");
        var list = (IEnumerable)AccessTools.Method(WhereType, "Find")!.Invoke(null, new[] { Enum.Parse(order, "Name") })!;
        AccessTools.Property(WhereType, "EstimateEverything")!.SetValue(null, false);
        var result = new List<(string, string, string, string, bool)>();
        foreach (object person in list)
        {
            Type t = person.GetType();
            var npc = (NPC?)AccessTools.Field(t, "Npc")!.GetValue(person);
            if (npc is null)
                continue;
            result.Add((npc.Name, (string)AccessTools.Field(t, "Name")!.GetValue(person)!, (string)AccessTools.Field(t, "Place")!.GetValue(person)!,
                (string)AccessTools.Field(t, "Detail")!.GetValue(person)!, (bool)AccessTools.Field(t, "Estimated")!.GetValue(person)!));
        }
        return result;
    }

    private void BeginPeople()
    {
        // A fresh morning on the day asked for: everyone back home with that day's schedule.
        Game1.season = Enum.Parse<Season>(scenario.Season, ignoreCase: true);
        Game1.dayOfMonth = scenario.Day;
        Game1.isRaining = false;
        Game1.isLightning = false;
        Game1.isSnowing = false;
        Game1.isGreenRain = false;
        Game1.timeOfDay = 600;
        Game1.gameTimeInterval = 0;
        var villagers = new List<NPC>();
        Utility.ForEachVillager(npc =>
        {
            villagers.Add(npc);
            return true;
        });
        foreach (NPC npc in villagers)
        {
            npc.islandScheduleName.Value = null;
            npc.currentScheduleDelay = 0f;
            npc.dayUpdate(Game1.dayOfMonth);
        }

        checks.Clear();
        nextTime = 0;
        var watch = Stopwatch.StartNew();
        FindPeople(asFarmhand: true);
        firstGuessMs = watch.Elapsed.TotalMilliseconds;
        scenarioStart = Game1.ticks;
        phase = Phase.Running;
    }

    private void RunPeople()
    {
        Farmer player = Game1.player;
        player.health = player.maxHealth;
        player.Stamina = player.MaxStamina;
        if (nextTime >= scenario.Times.Count || Game1.ticks - scenarioStart > 60 * 60 * 20)
        {
            FinishPeople();
            return;
        }
        if (Game1.timeOfDay < scenario.Times[nextTime])
            return;
        nextTime++;

        var real = FindPeople(asFarmhand: false).ToDictionary(p => p.Key);
        var guess = FindPeople(asFarmhand: true);
        int right = 0, onTheWay = 0, close = 0, wrong = 0;
        var misses = new List<string>();
        foreach (var g in guess)
        {
            if (!real.TryGetValue(g.Key, out var r))
                continue;
            const string way = "On the way to ";
            const string from = "By schedule, from ";
            string? heading = g.Place.StartsWith(way, StringComparison.Ordinal) ? g.Place.Substring(way.Length) : null;
            string? origin = g.Detail.StartsWith(from, StringComparison.Ordinal) ? g.Detail.Substring(from.Length) : null;
            if (g.Place == r.Place)
                right++;
            else if (heading is not null && r.Detail == "Walking to " + heading)
                onTheWay++;   // on that walk, as guessed
            else if (heading is not null && (r.Place == heading || r.Place == origin))
                close++;      // at one end of the walk the guess has them on
            else if (heading is null && r.Detail == "Walking to " + g.Place)
                close++;      // nearly there, guessed there
            else
            {
                wrong++;
                NPC? who = Game1.getCharacterFromName(g.Key);
                string state = who is null ? "" : $" [invisible {who.IsInvisible}, schedule {(who.Schedule is null ? "none" : who.Schedule.Count.ToString())}, key {who.dayScheduleName.Value}, follows {who.followSchedule}, hidden days {who.daysUntilNotInvisible}]";
                misses.Add($"{g.Key}: really {r.Place}{(r.Detail.Length > 0 ? " (" + r.Detail + ")" : "")}; guessed {g.Place} ({g.Detail}){state}");
            }
        }
        checks.Add(new Dictionary<string, object?>
        {
            ["time"] = Game1.timeOfDay,
            ["right"] = right,
            ["onTheWay"] = onTheWay,
            ["close"] = close,
            ["wrong"] = wrong,
            ["misses"] = misses,
        });
    }

    private void FinishPeople()
    {
        var names = new Dictionary<string, string>();
        foreach (GameLocation location in Game1.locations)
            names[location.Name] = $"{location.DisplayName} -> {(string)AccessTools.Method(WhereType, "PlaceName", new[] { typeof(string) })!.Invoke(null, new object[] { location.Name })!}";
        var result = new Dictionary<string, object?>
        {
            ["name"] = scenario.Name,
            ["kind"] = "people",
            ["day"] = $"{scenario.Season} {scenario.Day}",
            ["firstGuessMs"] = Math.Round(firstGuessMs, 1),
            ["listed"] = FindPeople(asFarmhand: false).Count,
            ["right"] = checks.Sum(c => (int)c["right"]!),
            ["onTheWay"] = checks.Sum(c => (int)c["onTheWay"]!),
            ["close"] = checks.Sum(c => (int)c["close"]!),
            ["wrong"] = checks.Sum(c => (int)c["wrong"]!),
            ["checks"] = checks.ToList(),
            ["placeNames"] = scenarioIndex == 0 ? names : null,
        };
        if (plan.Out.Length > 0)
            File.AppendAllText(plan.Out, JsonConvert.SerializeObject(result) + "\n");
        Monitor.Log($"Lab [{scenarioIndex + 1}/{plan.Scenarios.Count}] {scenario.Name}: guesses right {result["right"]}, on the way {result["onTheWay"]}, wrong {result["wrong"]}; first guess took {firstGuessMs:0} ms.", LogLevel.Info);
        phase = Phase.Between;
        waitUntil = Game1.ticks + 30;
    }

    /*********
    ** Pictures of the menu
    *********/
    private int shotStart;
    private int savedSpeed, savedDrawEvery;
    private string ShotMarker => Path.Combine(Path.GetDirectoryName(plan.Out) ?? ".", "shot-" + scenario.Shot + ".ready");

    private void BeginShot()
    {
        savedSpeed = speed;
        savedDrawEvery = drawEvery;
        speed = 1;
        drawEvery = 1;
        AccessTools.Property(WhereType, "EstimateEverything")!.SetValue(null, scenario.AsFarmhand);

        if (scenario.StartTime != 600)
            Game1.timeOfDay = scenario.StartTime;
        Type pages = AccessTools.TypeByName("StardewAssist.Menu.Pages");
        int tab = (int)AccessTools.Method(pages, "IndexOf")!.Invoke(null, new object[] { scenario.Tab, false })!;
        Type menuType = AccessTools.TypeByName("StardewAssist.Menu.AssistMenu");
        var menu = (IClickableMenu)AccessTools.Constructor(menuType, new[] { typeof(bool), typeof(int) })!.Invoke(new object[] { false, Math.Max(0, tab) });
        Game1.activeClickableMenu = menu;
        for (int i = 0; i < scenario.Scroll; i++)
            menu.receiveScrollWheelAction(-1);
        shotStart = Game1.ticks;
        scenarioStart = Game1.ticks;
        phase = Phase.Running;
    }

    private void RunShot()
    {
        int since = Game1.ticks - shotStart;
        if (since == 90)
            File.WriteAllText(ShotMarker, "");
        // The picture-taker deletes the marker once it has its picture.
        if (since > 90 && (!File.Exists(ShotMarker) || since > 900))
        {
            Game1.exitActiveMenu();
            AccessTools.Property(WhereType, "EstimateEverything")!.SetValue(null, false);
            speed = savedSpeed;
            drawEvery = savedDrawEvery;
            phase = Phase.Between;
            waitUntil = Game1.ticks + 20;
        }
    }
}
