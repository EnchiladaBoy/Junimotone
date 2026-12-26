using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using HarmonyLib;

namespace JunimotoneLab;

/// <summary>How much of each tick the mod's helpers take: what a player would feel as a slower game, or as a hitch.</summary>
internal static class Cost
{
    private sealed class Taken
    {
        public readonly List<double> Ms = new();
    }

    /// <summary>From how many milliseconds on a tick is written down by itself, with what it went on.</summary>
    private const double Slow = 12.0;

    private static readonly Dictionary<string, Taken> taken = new();
    private static readonly List<string> slowest = new();

    /// <summary>The slow ticks since the last time this was asked, one by one.</summary>
    public static List<string> SlowOnes()
    {
        var ones = new List<string>(slowest);
        slowest.Clear();
        return ones;
    }

    public static void Apply(Harmony harmony)
    {
        foreach (string pilot in new[] { "Foraging.ForagePilot", "Walking.WalkPilot", "Homing.HomePilot", "Quests.QuestPilot", "Items.ErrandPilot" })
        {
            if (AccessTools.Method(AccessTools.TypeByName("Junimotone." + pilot), "Update") is { } update)
                harmony.Patch(update, prefix: new HarmonyMethod(typeof(Cost), nameof(Before)), postfix: new HarmonyMethod(typeof(Cost), nameof(After)));
        }
    }

    /// <summary>Helper by helper, in milliseconds a tick: the average, the 99th of a hundred, the longest, and how many took over 30. Counts afresh from here.</summary>
    public static Dictionary<string, double[]> Report()
    {
        var report = new Dictionary<string, double[]>();
        foreach ((string name, Taken cost) in taken)
        {
            if (cost.Ms.Count == 0)
                continue;
            cost.Ms.Sort();
            report[name] = new[] { Math.Round(cost.Ms.Average(), 3), Math.Round(cost.Ms[(int)(cost.Ms.Count * 0.99)], 2), Math.Round(cost.Ms[^1], 1), cost.Ms.Count(ms => ms > 30.0) };
            cost.Ms.Clear();
        }
        return report;
    }

    private static void Before(out (long Began, TimeSpan Compiling, int Methods, int Tidied) __state) =>
        __state = (Stopwatch.GetTimestamp(), System.Runtime.JitInfo.GetCompilationTime(currentThread: true), (int)System.Runtime.JitInfo.GetCompiledMethodCount(currentThread: true), GC.CollectionCount(0));

    private static void After(object __instance, (long Began, TimeSpan Compiling, int Methods, int Tidied) __state)
    {
        double ms = (Stopwatch.GetTimestamp() - __state.Began) * 1000.0 / Stopwatch.Frequency;
        string name = __instance.GetType().Name;
        if (!taken.TryGetValue(name, out Taken? cost))
            taken[name] = cost = new Taken();
        cost.Ms.Add(ms);
        // (Code that runs for the first time in a session is compiled then and there: that's not a cost that comes back.)
        if (ms > Slow)
            slowest.Add($"{name} tick {cost.Ms.Count}: {ms:0.0} ms, {(System.Runtime.JitInfo.GetCompilationTime(currentThread: true) - __state.Compiling).TotalMilliseconds:0.0} of them compiling {System.Runtime.JitInfo.GetCompiledMethodCount(currentThread: true) - __state.Methods} methods, memory tidied {GC.CollectionCount(0) - __state.Tidied} times");
    }
}
