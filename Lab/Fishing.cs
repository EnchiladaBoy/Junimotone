using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Newtonsoft.Json;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Tools;

namespace JunimotoneLab;

/// <summary>
/// Fishing scenarios (<c>"Kind": "fishing"</c>): stand at the test pond, make one cast, and then touch
/// nothing. Everything after that first cast (the release, the hook, the reeling, the treasure, putting
/// the catch away and casting again) is the mod under test. Counts what was caught and how.
/// </summary>
internal sealed partial class LabEntry
{
    private bool IsFishing => scenario.Kind.Equals("fishing", StringComparison.OrdinalIgnoreCase);

    /// <summary>What the backpack held at the start; anything else is taken out again so it never fills.</summary>
    private readonly HashSet<Item> fishingKept = new(ReferenceEqualityComparer.Instance);
    private uint fishBefore;
    private int fishBars, fishLanded, fishPerfect, fishTreasure, fishLost;
    private BobberBar? fishBar;
    private bool fishBarPerfect, fishBarTreasure;
    private float fishBarProgress;
    private int fishLastBusy;

    private void TravelToFishing()
    {
        object range = Range;
        var location = (GameLocation)AccessTools.Method(range.GetType(), "Attach")!.Invoke(range, null)!;
        var spot = (Point)AccessTools.Property(range.GetType(), "PondSpot")!.GetValue(range)!;
        if (!ReferenceEquals(Game1.currentLocation, location))
            Game1.warpFarmer(location.NameOrUniqueName, spot.X, spot.Y, 2);
        else
            Game1.player.Position = new Vector2(spot.X * 64f, spot.Y * 64f);
    }

    private void BeginFishing()
    {
        Farmer player = Game1.player;
        ClearField(arena);

        var settings = new Dictionary<string, string>(plan.Config);
        foreach (var pair in scenario.Config)
            settings[pair.Key] = pair.Value;
        settings["Test.StockMeadow"] = "false";
        if (scenario.Fish.Length > 0)
            settings["Test.Fish"] = scenario.Fish;
        foreach (var pair in settings)
            SetConfig(pair.Key, pair.Value);

        if (player.UsingTool)
            player.completelyStopAnimatingOrDoingAction();
        player.CanMove = true;
        player.health = player.maxHealth;
        player.Stamina = player.MaxStamina;
        player.ClearBuffs();

        object range = Range;
        var spot = (Point)AccessTools.Property(range.GetType(), "PondSpot")!.GetValue(range)!;
        int facing = (int)AccessTools.Property(range.GetType(), "PondFacing")!.GetValue(range)!;
        player.Position = new Vector2(spot.X * 64f, spot.Y * 64f);
        // Turned away from the water on purpose: facing it is the mod's job.
        player.faceDirection(scenario.FaceAway ? (facing + 2) % 4 : facing);
        HoldWeapon(player, scenario.Rod);
        if (player.CurrentTool is not FishingRod)
            throw new InvalidOperationException($"'{scenario.Rod}' isn't a fishing rod");

        fishingKept.Clear();
        foreach (Item? item in player.Items)
        {
            if (item is not null)
                fishingKept.Add(item);
        }
        fishBefore = Game1.stats.FishCaught;
        fishBars = fishLanded = fishPerfect = fishTreasure = fishLost = 0;
        fishBar = null;
        Game1.random = new Random(scenario.Seed * 104729 + 17);
        scenarioStart = fishLastBusy = Game1.ticks;
        phase = Phase.Running;

        // The one thing the lab does: the first cast, as a tap of the tool button.
        player.BeginUsingTool();
    }

    private void RunFishing()
    {
        Farmer player = Game1.player;
        Game1.gameTimeInterval = 0; // the clock stands still, so a long session never reaches bedtime
        Game1.timeOfDay = 1200;
        player.Stamina = player.MaxStamina;

        if (Game1.activeClickableMenu is BobberBar bar)
        {
            if (!ReferenceEquals(bar, fishBar))
            {
                fishBar = bar;
                fishBars++;
            }
            fishBarPerfect = bar.perfect;
            fishBarTreasure = bar.treasureCaught;
            fishBarProgress = bar.distanceFromCatching;
        }
        else
        {
            if (fishBar is not null)
            {
                // The minigame just closed: the catch meter was full, or it had run out.
                if (fishBarProgress >= 0.5f)
                {
                    fishLanded++;
                    if (fishBarPerfect)
                        fishPerfect++;
                    if (fishBarTreasure)
                        fishTreasure++;
                }
                else
                    fishLost++;
                fishBar = null;
            }
            if (Game1.activeClickableMenu is null)
            {
                for (int i = 0; i < player.Items.Count; i++)
                {
                    if (player.Items[i] is { } item && !fishingKept.Contains(item))
                        player.Items[i] = null;
                }
            }
        }

        if (player.UsingTool || Game1.activeClickableMenu is not null)
            fishLastBusy = Game1.ticks;
        if (Game1.ticks - scenarioStart >= scenario.Ticks)
            FinishFishing(null);
        else if (Game1.ticks - fishLastBusy > 600)
            FinishFishing("it stopped fishing by itself");
    }

    private void FinishFishing(string? note)
    {
        Farmer player = Game1.player;
        int ticks = Game1.ticks - scenarioStart;
        uint caught = Game1.stats.FishCaught - fishBefore;
        var result = new Dictionary<string, object?>
        {
            ["name"] = scenario.Name,
            ["kind"] = "fishing",
            ["fish"] = scenario.Fish,
            ["rod"] = scenario.Rod,
            ["seed"] = scenario.Seed,
            ["ticks"] = ticks,
            ["bites"] = fishBars,
            ["landed"] = fishLanded,
            ["perfect"] = fishPerfect,
            ["treasure"] = fishTreasure,
            ["lost"] = fishLost,
            ["caught"] = caught,
            ["note"] = note,
        };
        if (plan.Out.Length > 0)
            File.AppendAllText(plan.Out, JsonConvert.SerializeObject(result) + "\n");
        Monitor.Log($"Lab [{scenarioIndex + 1}/{plan.Scenarios.Count}] {scenario.Name}: {fishBars} bites, {fishLanded} landed ({fishPerfect} perfect, {fishTreasure} with the chest), {fishLost} lost, in {ticks} ticks{(note is null ? "" : "; " + note)}.", LogLevel.Info);

        if (Game1.activeClickableMenu is not null)
            Game1.exitActiveMenu();
        if (player.UsingTool)
            player.completelyStopAnimatingOrDoingAction();
        player.CanMove = true;
        fishBar = null;
        phase = Phase.Between;
        waitUntil = Game1.ticks + 60;
    }
}
