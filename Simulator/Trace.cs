using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using StardewAssist.Core;
namespace Simulator;

/// <summary>Find catches the oracle could make Perfect but the planner didn't, and print the first one.</summary>
public static class Trace
{
    public static int Run(List<FishInfo> all, string fishName, Setup setup, int trials, ReelTuning tuning)
    {
        FishInfo info = all.First(f => f.Name == fishName);
        int oracleOk = 0, plannerOk = 0, shown = 0;
        for (int t = 0; t < trials; t++)
        {
            int seed = Seeds.For(info.Id + setup.Label, t);
            bool possible = Oracle.PerfectPossible(info, setup, seed);
            var g = new GameMinigame(info, setup, new Random(seed));
            var log = new List<string>();
            while (!g.Done && g.perfect)
            {
                bool held = false;
                g.Update(x => { held = ReelController.ShouldHold(Program.Snapshot(x, setup), tuning); return held; });
                log.Add($"f{g.Frames,4} fish {g.bobberPosition,6:F1} v {g.bobberSpeed,6:F2} tgt {g.bobberTargetPosition,6:F1} | bar {g.bobberBarPos,6:F1} v {g.bobberBarSpeed,6:F2} win [{g.bobberBarPos - 16,6:F1},{g.bobberBarPos + g.bobberBarHeight - 44,6:F1}] in {(g.bobberInBar ? 1 : 0)} hold {(held ? 1 : 0)}");
            }
            bool perfect = g.perfect;
            if (possible) oracleOk++;
            if (perfect) plannerOk++;
            if (possible && !perfect && shown++ == 0)
            {
                Console.WriteLine($"trial {t}: oracle found a Perfect, planner lost it at frame {g.Frames}");
                foreach (var l in log.Skip(Math.Max(0, log.Count - 40))) Console.WriteLine(l);
            }
        }
        Console.WriteLine($"{fishName}: oracle {oracleOk}/{trials}, planner {plannerOk}/{trials}");
        return 0;
    }
}

/// <summary>Print the first catch of a fish that escaped after a chest appeared, from the chest on.</summary>
public static class EscapeTrace
{
    public static int Run(List<FishInfo> all, string fishName, Setup setup, int trials, ReelTuning tuning)
    {
        FishInfo info = all.First(f => f.Name == fishName);
        int escaped = 0;
        for (int t = 0; t < trials; t++)
        {
            var g = new GameMinigame(info, setup, new Random(Seeds.For(info.Id + setup.Label, t)));
            var log = new List<string>();
            while (!g.Done && g.Frames < 20_000)
            {
                bool held = false;
                g.Update(x => { held = ReelController.ShouldHold(Program.Snapshot(x, setup), tuning); return held; });
                if (g.treasureAppearTimer <= 0f)
                    log.Add($"f{g.Frames,4} fish {g.bobberPosition,5:F0} win [{g.bobberBarPos - 16,4:F0},{g.bobberBarPos + g.bobberBarHeight - 44,4:F0}] in {(g.bobberInBar ? 1 : 0)} chest {g.treasurePosition,4:F0} lvl {g.treasureCatchLevel,4:F2}{(g.treasureCaught ? "*" : " ")} prog {g.distanceFromCatching,5:F3} hold {(held ? 1 : 0)} {ReelController.DescribeChestPlan(ReelController.LastChestPlan)}");
            }
            if (g.Caught) continue;
            if (escaped++ == 0)
            {
                Console.WriteLine($"trial {t}: escaped at frame {g.Frames}");
                for (int i = 0; i < log.Count; i++)
                    if (i % 4 == 0 || i > log.Count - 12) Console.WriteLine(log[i]);
            }
        }
        Console.WriteLine($"{fishName}: escaped {escaped}/{trials}");
        return 0;
    }
}
