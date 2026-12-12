using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Newtonsoft.Json;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Network;

namespace StardewAssistLab;

/// <summary>
/// The co-op half of the lab. Instead of making a test save, this copy of the game joins a farm hosted by a
/// second copy that has no Stardew Assist, through the game's own join screen. Every scenario after that
/// runs on a farmhand's game, which is how the mod is really used.
/// <para>
/// "watch" scenarios stand somewhere and write down the mod's list of where everyone is each time the clock
/// moves; the host copy writes down where they really are, and the two files are compared afterwards.
/// </para>
/// </summary>
internal sealed partial class LabEntry
{
    private int joinStart;
    private bool joinPicked;

    private void BeginJoin()
    {
        Client client = Game1.Multiplayer.InitClient(new LidgrenClient(plan.Join));
        TitleMenu.subMenu = new FarmhandMenu(client);
        joinStart = Game1.ticks;
        joinPicked = false;
        phase = Phase.Joining;
        Monitor.Log($"Lab: joining the farm at {plan.Join}.", LogLevel.Info);
    }

    private void StepJoin()
    {
        if (Game1.ticks - joinStart > 60 * 90 * Math.Max(1, speed))
            throw new InvalidOperationException("couldn't join the host's farm in time");
        if (Context.IsWorldReady && Game1.client is { readyToPlay: true })
        {
            Joined = true;
            phase = Phase.Loading;
            return;
        }
        if (joinPicked || TitleMenu.subMenu is not FarmhandMenu menu)
            return;
        if (menu.client?.connectionMessage is string message)
            throw new InvalidOperationException("the host refused: " + message);
        FarmhandMenu.FarmhandSlot? slot = menu.MenuSlots?.OfType<FarmhandMenu.FarmhandSlot>().FirstOrDefault();
        if (slot is null)
            return;

        // The new-farmhand character screen, filled in.
        Farmer farmer = slot.Farmer;
        farmer.Name = "Hand";
        farmer.displayName = farmer.Name;
        farmer.favoriteThing.Value = "Testing";
        farmer.isCustomized.Value = true;
        farmer.mailReceived.Add("button_tut_1");
        farmer.mailReceived.Add("button_tut_2");
        slot.Activate();
        joinPicked = true;
        Monitor.Log("Lab: took the free cabin.", LogLevel.Info);
    }

    /*********
    ** Watching the list of where everyone is
    *********/
    private bool IsWatch => scenario.Kind.Equals("watch", StringComparison.OrdinalIgnoreCase);

    private int watchTime;
    private string WatchPlace => scenario.Stand.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "Farm";

    private void TravelToWatch()
    {
        string[] parts = scenario.Stand.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 3 && Game1.currentLocation?.NameOrUniqueName != parts[0])
            Game1.warpFarmer(parts[0], int.Parse(parts[1]), int.Parse(parts[2]), 2);
    }

    private bool WatchInPlace() => scenario.Stand.Length == 0 || Game1.currentLocation?.Name == WatchPlace;

    private void BeginWatch()
    {
        watchTime = -1;
        scenarioStart = Game1.ticks;
        phase = Phase.Running;
    }

    private void RunWatch()
    {
        Farmer player = Game1.player;
        player.health = player.maxHealth;
        player.Stamina = player.MaxStamina;
        if (Game1.activeClickableMenu is not null)
            Game1.exitActiveMenu();
        if (Game1.timeOfDay >= scenario.Until || Game1.ticks - scenarioStart > scenario.Ticks)
        {
            Monitor.Log($"Lab [{scenarioIndex + 1}/{plan.Scenarios.Count}] {scenario.Name}: watched from {WatchPlace} until {Game1.timeOfDay}.", LogLevel.Info);
            phase = Phase.Between;
            waitUntil = Game1.ticks + 10;
            return;
        }
        if (Game1.timeOfDay == watchTime)
            return;
        watchTime = Game1.timeOfDay;

        Type order = AccessTools.TypeByName("StardewAssist.PeopleOrder");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var list = (IEnumerable)AccessTools.Method(WhereType, "Find")!.Invoke(null, new[] { Enum.Parse(order, "Name") })!;
        double ms = watch.Elapsed.TotalMilliseconds;
        var people = new Dictionary<string, object?[]>();
        var players = new Dictionary<string, string>();
        foreach (object person in list)
        {
            Type t = person.GetType();
            string name = (string)AccessTools.Field(t, "Name")!.GetValue(person)!;
            string place = (string)AccessTools.Field(t, "Place")!.GetValue(person)!;
            string detail = (string)AccessTools.Field(t, "Detail")!.GetValue(person)!;
            bool estimated = (bool)AccessTools.Field(t, "Estimated")!.GetValue(person)!;
            if (AccessTools.Field(t, "Npc")!.GetValue(person) is NPC npc)
                people[npc.Name] = new object?[] { place, detail, estimated, name };
            else
                players[name] = place;
        }

        // The mod's name for every place, so the host's list (which has the game's internal names) can be compared.
        var names = new Dictionary<string, string>();
        var placeName = AccessTools.Method(WhereType, "PlaceName", new[] { typeof(string) })!;
        foreach (GameLocation location in Game1.locations)
            names[location.Name] = (string)placeName.Invoke(null, new object[] { location.Name })!;

        if (plan.Out.Length > 0)
        {
            File.AppendAllText(plan.Out, JsonConvert.SerializeObject(new
            {
                kind = "watch",
                name = scenario.Name,
                time = Game1.timeOfDay,
                standing = Game1.currentLocation?.NameOrUniqueName,
                farmhand = !Context.IsMainPlayer,
                guesses = (bool)AccessTools.Property(WhereType, "Guesses")!.GetValue(null)!,
                ms = Math.Round(ms, 1),
                people,
                players,
                names,
            }) + "\n");
        }
    }
}
