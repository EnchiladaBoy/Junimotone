using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Monsters;
using StardewValley.Tools;

namespace StardewAssist.Testing;

/// <summary>
/// Game patches for the test tools: pick the fish, force treasure chests, and keep you alive. Each one
/// does nothing unless a test save is loaded.
/// </summary>
internal static class TestPatches
{
    private static Func<ModConfig> getConfig = null!;
    private static TestTools tools = null!;
    private static List<string>? randomFish;

    /// <summary>Apply the patches. Returns the names of any that couldn't be applied (empty if all were).</summary>
    public static string Apply(Harmony harmony, Func<ModConfig> getConfig, TestTools tools)
    {
        TestPatches.getConfig = getConfig;
        TestPatches.tools = tools;
        var missing = new List<string>();

        // Which fish bites: the base method and every location type that overrides it.
        var getFishMethods = AccessTools.GetTypesFromAssembly(typeof(GameLocation).Assembly)
            .Where(t => typeof(GameLocation).IsAssignableFrom(t))
            .Select(t => t.GetMethod(nameof(GameLocation.getFish), BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
            .Where(m => m is not null)
            .ToList();
        if (getFishMethods.Count == 0)
            missing.Add("GameLocation.getFish");
        foreach (MethodInfo? method in getFishMethods)
            harmony.Patch(method, postfix: new HarmonyMethod(typeof(TestPatches), nameof(AfterGetFish)));

        ConstructorInfo? bobberBar = AccessTools.Constructor(typeof(BobberBar), new[] { typeof(string), typeof(float), typeof(bool), typeof(List<string>), typeof(string), typeof(bool), typeof(string), typeof(bool) });
        if (bobberBar is null)
            missing.Add("BobberBar constructor");
        else
            harmony.Patch(bobberBar, prefix: new HarmonyMethod(typeof(TestPatches), nameof(BeforeBobberBar)));

        MethodInfo? takeDamage = AccessTools.Method(typeof(Farmer), nameof(Farmer.takeDamage), new[] { typeof(int), typeof(bool), typeof(Monster) });
        if (takeDamage is null)
            missing.Add("Farmer.takeDamage");
        else
            harmony.Patch(takeDamage, postfix: new HarmonyMethod(typeof(TestPatches), nameof(AfterTakeDamage)));

        return string.Join(", ", missing);
    }

    /// <summary>Each tick in a test save: fast bites and the no-death safety net.</summary>
    public static void OnUpdateTicked()
    {
        if (!TestSave.IsActive)
            return;
        TestSettings test = getConfig().Test;
        Farmer player = Game1.player;
        if (test.FastBites && player.CurrentTool is FishingRod { isFishing: true, isNibbling: false } rod && rod.timeUntilFishingBite > 600f)
            rod.timeUntilFishingBite = 600f;
        if (test.NoDeath && player.health < 1)
            player.health = 1;
    }

    /// <summary>Swap in the chosen fish (or, in the test area, which has no fish of its own, a random one).</summary>
    private static void AfterGetFish(GameLocation __instance, ref Item __result)
    {
        try
        {
            if (!TestSave.IsActive)
                return;
            string chosen = getConfig().Test.Fish;
            if (!string.IsNullOrEmpty(chosen) && ItemRegistry.GetData(chosen) is not null)
                __result = ItemRegistry.Create(chosen);
            else if (ReferenceEquals(__instance, tools.Range.Location))
            {
                randomFish ??= TestTools.CatchableFish().Select(f => f.Id).ToList();
                if (randomFish.Count > 0)
                    __result = ItemRegistry.Create(randomFish[Game1.random.Next(randomFish.Count)]);
            }
        }
        catch
        {
            // leave the game's choice
        }
    }

    /// <summary>Give the minigame a treasure chest (golden if chosen).</summary>
    private static void BeforeBobberBar(ref bool treasure, ref bool goldenTreasure)
    {
        if (!TestSave.IsActive)
            return;
        TestSettings test = getConfig().Test;
        if (test.AlwaysTreasure)
            treasure = true;
        if (treasure && test.GoldenTreasure)
        {
            goldenTreasure = true;
            // The rod decides what the chest holds from its own copy of this flag.
            if (Game1.player.CurrentTool is FishingRod rod)
                rod.goldenTreasure = true;
        }
    }

    /// <summary>Never let a hit take you to 0 health (the game checks for passing out right after).</summary>
    private static void AfterTakeDamage(Farmer __instance)
    {
        if (__instance.health < 1 && __instance.IsLocalPlayer && TestSave.IsActive && getConfig().Test.NoDeath)
            __instance.health = 1;
    }
}
