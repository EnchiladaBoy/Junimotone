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
        if (Hungry)
            PackForMeals(player);
        HoldWeapon(player, scenario.Rod);
        if (player.CurrentTool is not FishingRod)
            throw new InvalidOperationException($"'{scenario.Rod}' isn't a fishing rod");

        fishingKept.Clear();
        foreach (Item? item in player.Items)
        {
            if (item is not null)
                fishingKept.Add(item);
        }
        // The first geode a farmer ever takes from a chest is held up with a message of the game's, and
        // the mod's cast-again loop rightly ends at a message. The test farmer has never had one, so that
        // came up once per launch, in whichever scenario the dice chose, and cost it most of its catch.
        player.mailReceived.Add("geodeFound");
        fishBefore = Game1.stats.FishCaught;
        fishBars = fishLanded = fishPerfect = fishTreasure = fishLost = 0;
        fishBar = null;
        fishTimeline.Clear();
        fishWas = "";
        fishMessage = null;
        Game1.random = new Random(scenario.Seed * 104729 + 17);
        scenarioStart = fishLastBusy = Game1.ticks;
        phase = Phase.Running;
        BeginMeals(player);

        // The one thing the lab does: the first cast, as a tap of the tool button.
        player.BeginUsingTool();
    }

    private void RunFishing()
    {
        Farmer player = Game1.player;
        Game1.gameTimeInterval = 0; // the clock stands still, so a long session never reaches bedtime
        Game1.timeOfDay = 1200;
        if (Hungry)
            WatchMeals(player);
        else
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

        NoteRod(player);
        if (player.UsingTool || Game1.activeClickableMenu is not null)
            fishLastBusy = Game1.ticks;
        if (Game1.ticks - scenarioStart >= scenario.Ticks)
            FinishFishing(null);
        else if (Game1.ticks - fishLastBusy > 600)
            FinishFishing("it stopped fishing by itself");
    }

    /// <summary>What the rod and the screen were doing, written down each time it changes: the tick (from the scenario's start) and the state.</summary>
    private readonly List<string> fishTimeline = new();
    private string fishWas = "";

    /// <summary>The first message of the game's own that came up during the scenario (a first geode held up, say), or null. The mod's cast-again loop ends at one.</summary>
    private string? fishMessage;

    private void NoteRod(Farmer player)
    {
        string menu = Game1.activeClickableMenu?.GetType().Name ?? "";
        if (fishMessage is null && Game1.activeClickableMenu is DialogueBox box)
            fishMessage = $"{box.getCurrentString()} (at tick {Game1.ticks - scenarioStart})";
        string now = player.CurrentTool is not FishingRod rod ? "no-rod"
            : rod.fishCaught ? (rod.showingTreasure ? "treasure" : "landed") : rod.pullingOutOfWater ? "pulling" : rod.isReeling ? "reeling" : rod.hit ? "hooked"
            : rod.isNibbling ? "bite" : rod.isFishing ? "waiting" : rod.isTimingCast ? "meter" : rod.isCasting ? "throwing" : rod.castedButBobberStillInAir ? "flying" : "idle";
        now += (player.UsingTool ? "" : "/free") + (player.CanMove ? "" : "/held") + (menu.Length > 0 ? $"[{menu}]" : "") + (Game1.eventUp ? "/event" : "") + (Game1.dialogueUp ? "/talk" : "");
        if (now == fishWas || fishTimeline.Count >= 600)
            return;
        fishWas = now;
        fishTimeline.Add($"{Game1.ticks - scenarioStart}:{now}");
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
            ["message"] = fishMessage,
            ["timeline"] = string.Join(" ", fishTimeline),
        };
        if (Hungry)
            ReportMeals(player, result);
        if (plan.Out.Length > 0)
            File.AppendAllText(plan.Out, JsonConvert.SerializeObject(result) + "\n");
        Monitor.Log($"Lab [{scenarioIndex + 1}/{plan.Scenarios.Count}] {scenario.Name}: {fishBars} bites, {fishLanded} landed ({fishPerfect} perfect, {fishTreasure} with the chest), {fishLost} lost, in {ticks} ticks{(note is null ? "" : "; " + note)}{(fishMessage is null ? "" : "; the game stopped it with a message: " + fishMessage)}.", LogLevel.Info);

        if (Game1.activeClickableMenu is not null)
            Game1.exitActiveMenu();
        if (player.UsingTool)
            player.completelyStopAnimatingOrDoingAction();
        // A scenario can end in the second between a catch and its chest opening. The chest's opening is
        // queued on the rod, and left there it would open its menu a few ticks into the next scenario,
        // undoing that one's only cast. So every rod is put back to rest.
        foreach (Item? item in player.Items)
        {
            if (item is FishingRod rod)
            {
                rod.animations.Clear();
                rod.resetState();
            }
        }
        player.freezePause = 0;
        Game1.dialogueUp = false;
        player.CanMove = true;
        fishBar = null;
        phase = Phase.Between;
        waitUntil = Game1.ticks + 60;
    }

    /*********
    ** With energy that runs out, and food
    *********/
    /// <summary>The farmer gets tired in this one.</summary>
    private bool Hungry => scenario.Energy > 0;

    private readonly List<string> meals = new(), mealTold = new();
    private readonly List<int> castFacings = new();
    private Dictionary<string, int> mealPack = new();
    private Item? mealFirst;
    private bool mealOn, mealActed, mealCasting;
    private int mealCasts, mealCastsAtAct, mealLandedBefore;
    private float mealLowest;

    /// <summary>Nothing in the backpack but the rod, a few tools and what the case lists.</summary>
    private void PackForMeals(Farmer player)
    {
        player.MaxItems = 36;
        while (player.Items.Count < 36)
            player.Items.Add(null);
        for (int i = 0; i < player.Items.Count; i++)
            player.Items[i] = null;
        string[] tools = { "(T)Axe", "(T)Pickaxe", scenario.Rod };
        for (int i = 0; i < tools.Length; i++)
            player.Items[i] = ItemRegistry.Create(tools[i]);
        int slot = scenario.Spread ? 27 : tools.Length;
        foreach (string entry in scenario.Pack.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] parts = entry.Split('*');
            player.Items[slot++] = ItemRegistry.Create(parts[0], parts.Length > 1 ? int.Parse(parts[1]) : 1);
        }
    }

    private void BeginMeals(Farmer player)
    {
        if (!Hungry)
            return;
        meals.Clear();
        mealTold.Clear();
        castFacings.Clear();
        mealPack = PackCounts(player);
        mealFirst = player.Items[0];
        mealOn = mealActed = mealCasting = false;
        mealCasts = mealCastsAtAct = 0;
        mealLandedBefore = -1;
        Game1.hudMessages.Clear();
        player.Stamina = mealLowest = scenario.Energy;
        if (scenario.EffectOf.Length > 0)
        {
            foreach (Buff buff in ItemRegistry.Create(scenario.EffectOf).GetFoodOrDrinkBuffs())
                player.applyBuff(buff);
        }
    }

    private void WatchMeals(Farmer player)
    {
        mealLowest = Math.Min(mealLowest, player.Stamina);
        foreach (HUDMessage message in Game1.hudMessages)
        {
            if (message.message is { } text && !mealTold.Contains(text))
                mealTold.Add(text);
        }
        bool casting = player.CurrentTool is FishingRod { isTimingCast: true };
        if (casting && !mealCasting)
        {
            mealCasts++;
            castFacings.Add(player.FacingDirection);
        }
        mealCasting = casting;
        if (player.isEating)
            fishLastBusy = Game1.ticks;
        if (player.isEating && !mealOn)
        {
            meals.Add($"{player.itemToEat?.QualifiedItemId}@{player.Stamina:0}");
            if (mealLandedBefore < 0)
                mealLandedBefore = fishLanded;
            if (!mealActed && scenario.Act.Length > 0)
            {
                mealActed = true;
                mealCastsAtAct = mealCasts;
                switch (scenario.Act)
                {
                    case "walk":
                        player.Position += new Vector2(16f, 0f);
                        break;
                    case "menu":
                        Game1.activeClickableMenu = new GameMenu();
                        break;
                    case "home":
                        break;
                    default:
                        throw new InvalidOperationException($"The lab doesn't know how to '{scenario.Act}' at a meal");
                }
            }
        }
        mealOn = player.isEating;
        if (mealActed && scenario.Act == "home")
            AccessTools.Method(AccessTools.TypeByName("Junimotone.Fishing.FishingLoop"), "WindUp")!.Invoke(null, null);
    }

    private void ReportMeals(Farmer player, Dictionary<string, object?> result)
    {
        Dictionary<string, int> now = PackCounts(player);
        result["meals"] = meals.ToList();
        result["landedAfter"] = mealLandedBefore < 0 ? 0 : fishLanded - mealLandedBefore;
        result["casts"] = mealCasts;
        result["castsAfterAct"] = mealActed ? mealCasts - mealCastsAtAct : 0;
        result["facings"] = castFacings.Distinct().ToList();
        result["lowest"] = Math.Round(mealLowest, 1);
        result["energy"] = Math.Round(player.Stamina, 1);
        result["exhausted"] = player.exhausted.Value;
        result["told"] = mealTold.ToList();
        result["rodInHand"] = player.CurrentTool is FishingRod;
        result["rowSame"] = ReferenceEquals(player.Items[0], mealFirst);
        result["gone"] = mealPack.Select(pair => (pair.Key, Less: pair.Value - now.GetValueOrDefault(pair.Key))).Where(pair => pair.Less > 0).ToDictionary(pair => pair.Key, pair => pair.Less);
        result["buffs"] = player.buffs.AppliedBuffs.Values.Select(buff => $"{buff.id}: {buff.displayName}").ToList();
    }
}
