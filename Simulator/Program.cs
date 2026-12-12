using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using StardewAssist.Core;

namespace Simulator;

/// <summary>
/// Plays many simulated catches of every fish in the game and reports how often the controller gets a
/// Perfect catch. Usage:
///   dotnet run -c Release -- [--trials N] [--controllers naive,follow,planner] [--treasure]
///       [--treasure-mode off|keepperfect|always] [--set Field=value ...]
/// </summary>
public static class Program
{
    private static readonly Setup[] Setups =
    {
        new("Lv 0 bamboo rod", 0),
        new("Lv 2 fiberglass", 2),
        new("Lv 6 iridium", 6),
        new("Lv 10 iridium", 10),
        new("Lv 10 + cork bobber", 10, CorkBobbers: 1),
        new("Lv 10 + barbed hook", 10, BarbedHooks: 1),
        new("Lv 10 + lead bobber", 10, LeadBobbers: 1),
        new("Lv 10 + treasure hunter", 10, TreasureHunter: true),
    };

    public static int Main(string[] args)
    {
        int trials = 200;
        string[] controllers = { "naive", "follow", "planner" };
        bool treasure = false;
        var tuning = new ReelTuning();
        TreasureMode? treasureMode = null;
        string fishPath = Path.Combine(AppContext.BaseDirectory, "fish.tsv");

        string? mode = null, modeArg = null;
        float minDifficulty = 0f;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--trials": trials = int.Parse(args[++i]); break;
                case "--controllers": controllers = args[++i].Split(','); break;
                case "--treasure": treasure = true; break;
                case "--treasure-mode": treasureMode = Enum.Parse<TreasureMode>(args[++i], ignoreCase: true); treasure = true; break;
                case "--fish": fishPath = args[++i]; break;
                case "--min-difficulty": minDifficulty = float.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--set": SetField(tuning, args[++i]); break;
                case "--trace" or "--oracle" or "--catch-oracle" or "--detail" or "--escape": mode = args[i]; modeArg = args[++i]; break;
                case "--bench": mode = "--bench"; break;
                case "--landing": mode = "--landing"; break;
                default: Console.Error.WriteLine($"Unknown argument {args[i]}"); return 1;
            }
        }
        // --treasure alone uses the mod's default ("always grab it").
        tuning.Treasure = treasureMode ?? (treasure ? TreasureMode.Always : TreasureMode.Off);

        // Modes run after every argument is read, so --set applies wherever it appears.
        switch (mode)
        {
            case "--landing": return Landing(LoadFish(fishPath).Where(f => f.Difficulty >= minDifficulty).ToList(), trials, treasure, tuning);
            case "--bench": return Bench.Run(LoadFish(fishPath), Setups[3] with { Treasure = treasure }, tuning);
            case "--trace": return Trace.Run(LoadFish(fishPath), modeArg!, Setups[3], trials, tuning);
            case "--escape": return EscapeTrace.Run(LoadFish(fishPath), modeArg!, Setups[3] with { Treasure = treasure }, trials, tuning);
            case "--oracle": return Oracle.Run(LoadFish(fishPath), Setups.First(x => x.Label == modeArg), trials);
            case "--catch-oracle": return CatchOracle.Run(LoadFish(fishPath).Where(f => f.Difficulty >= minDifficulty).ToList(), Setups.First(x => x.Label == modeArg), trials, tuning);
            case "--detail": return Detail(LoadFish(fishPath).Where(f => f.Difficulty >= minDifficulty).ToList(), Setups.First(x => x.Label == modeArg) with { Treasure = treasure }, trials, controllers, tuning);
        }

        List<FishInfo> fish = LoadFish(fishPath);
        Console.WriteLine($"{fish.Count} fish, {trials} catches each per row. Every catch has a chest: {(treasure ? "yes" : "no")}. Controller treasure mode: {tuning.Treasure}.");
        Console.WriteLine();

        foreach (Setup baseSetup in Setups)
        {
            if (baseSetup.TreasureHunter && !treasure)
                continue;
            Setup setup = baseSetup with { Treasure = treasure };
            foreach (string controller in controllers)
            {
                Result total = new();
                var perFish = new (FishInfo Fish, Result Result)[fish.Count];
                Parallel.For(0, fish.Count, f =>
                {
                    Result r = new();
                    for (int t = 0; t < trials; t++)
                    {
                        var random = new Random(Seeds.For(fish[f].Id + setup.Label, t));
                        r.Add(Play(fish[f], setup, random, controller, tuning));
                    }
                    perFish[f] = (fish[f], r);
                });
                foreach (var (_, r) in perFish)
                    total.Merge(r);

                var worst = perFish.OrderBy(p => p.Result.PerfectRate).ThenBy(p => p.Result.CaughtRate).Take(4)
                    .Select(p => $"{p.Fish.Name} {p.Result.PerfectRate:P0}");
                string treasureText = treasure ? $"  treasure {total.TreasureRate,6:P1}" : "";
                Console.WriteLine($"{setup.Label,-22} {controller,-8} perfect {total.PerfectRate,6:P1}  caught {total.CaughtRate,6:P1}{treasureText}  hardest: {string.Join(", ", worst)}");
            }
            Console.WriteLine();
        }
        return 0;
    }

    /// <summary>
    /// Compact comparison table for tuning: catch and Perfect rates by difficulty band for four rod setups, on
    /// the same fish paths every run (so two runs with different settings can be compared catch by catch).
    /// </summary>
    private static int Landing(List<FishInfo> fish, int trials, bool treasure, ReelTuning tuning)
    {
        Setup[] setups = { Setups[0], Setups[1], Setups[2], Setups[3] };
        int[] bandStarts = fish.Select(f => Math.Min(100, (int)(f.Difficulty / 20) * 20)).Distinct().OrderBy(b => b).ToArray();
        var jobs = (from s in Enumerable.Range(0, setups.Length) from f in fish select (s, f)).ToList();
        var caught = new int[setups.Length, 6];
        var perfect = new int[setups.Length, 6];
        var chests = new int[setups.Length, 6];
        var count = new int[setups.Length, 6];
        var frames = new long[setups.Length, 6];
        object gate = new();
        Parallel.ForEach(jobs, job =>
        {
            Setup setup = setups[job.s] with { Treasure = treasure };
            int band = Math.Min(100, (int)(job.f.Difficulty / 20) * 20) / 20;
            int c = 0, p = 0, ch = 0;
            long fr = 0;
            for (int t = 0; t < trials; t++)
            {
                var g = new GameMinigame(job.f, setup, new Random(Seeds.For(job.f.Id + setups[job.s].Label, t)));
                while (!g.Done && g.Frames < 20_000)
                    g.Update(x => ReelController.ShouldHold(Snapshot(x, setup), tuning));
                if (g.Caught) { c++; fr += g.Frames; }
                if (g.Caught && g.perfect) p++;
                if (g.Caught && g.treasureCaught) ch++;
            }
            lock (gate)
            {
                caught[job.s, band] += c;
                perfect[job.s, band] += p;
                chests[job.s, band] += ch;
                count[job.s, band] += trials;
                frames[job.s, band] += fr;
            }
        });

        long allCaught = 0, allPerfect = 0, allChests = 0, all = 0;
        for (int s = 0; s < setups.Length; s++)
        {
            var parts = new List<string>();
            foreach (int start in bandStarts)
            {
                int b = start / 20;
                if (count[s, b] == 0) continue;
                allCaught += caught[s, b];
                allPerfect += perfect[s, b];
                allChests += chests[s, b];
                all += count[s, b];
                string chest = treasure ? $" chest {100.0 * chests[s, b] / count[s, b],5:F1}" : "";
                parts.Add($"{start,3}+: caught {100.0 * caught[s, b] / count[s, b],5:F1} perfect {100.0 * perfect[s, b] / count[s, b],5:F1}{chest} ({(caught[s, b] > 0 ? frames[s, b] / 60.0 / caught[s, b] : 0),4:F1}s)");
            }
            Console.WriteLine($"{setups[s].Label,-16} {string.Join("  |  ", parts)}");
        }
        Console.WriteLine($"TOTAL caught {100.0 * allCaught / all:F2}  perfect {100.0 * allPerfect / all:F2}{(treasure ? $"  chest {100.0 * allChests / all:F2}" : "")}  ({all} catches)");
        return 0;
    }

    /// <summary>Per-difficulty breakdown for one setup, including when the fish first escaped.</summary>
    private static int Detail(List<FishInfo> fish, Setup setup, int trials, string[] controllers, ReelTuning tuning)
    {
        foreach (string controller in controllers)
        {
            Console.WriteLine($"{setup.Label} / {controller}");
            foreach (var band in fish.GroupBy(f => (int)(f.Difficulty / 20) * 20).OrderBy(g => g.Key))
            {
                int n = 0, perfect = 0, early = 0, treasures = 0, caught = 0, lostAfterChest = 0, lostDuringChest = 0;
                object gate = new();
                Parallel.ForEach(band, f =>
                {
                    for (int t = 0; t < trials; t++)
                    {
                        var g = new GameMinigame(f, setup, new Random(Seeds.For(f.Id + setup.Label, t)));
                        Func<GameMinigame, bool> read = MakeController(controller, setup, tuning);
                        int firstExit = -1;
                        bool chestSeen = false;
                        while (!g.Done && g.Frames < 20_000)
                        {
                            g.Update(read);
                            if (firstExit < 0 && !g.perfect) firstExit = g.Frames;
                            if (g.treasureAppearTimer <= 0f) chestSeen = true;
                        }
                        lock (gate)
                        {
                            n++;
                            if (g.Caught) caught++;
                            if (g.Caught && g.perfect) perfect++;
                            if (g.Caught && g.treasureCaught) treasures++;
                            if (!g.Caught && g.treasureCaught) lostAfterChest++;
                            if (!g.Caught && chestSeen && !g.treasureCaught) lostDuringChest++;
                            if (firstExit >= 0 && firstExit < 21 + 90) early++;
                        }
                    }
                });
                string chestText = setup.Treasure ? $"  treasure {(double)treasures / n,6:P1}  lost after chest {(double)lostAfterChest / n,5:P1}  lost with chest up {(double)lostDuringChest / n,5:P1}" : "";
                Console.WriteLine($"  difficulty {band.Key,3}-{band.Key + 19,-3} ({band.Count(),2} fish): caught {(double)caught / n,6:P1}  perfect {(double)perfect / n,6:P1}  lost in first 1.5 s {(double)early / n,6:P1}{chestText}");
            }
        }
        return 0;
    }

    private static Func<GameMinigame, bool> MakeController(string controller, Setup setup, ReelTuning tuning) => controller switch
    {
        "naive" => g => g.bobberPosition < g.bobberBarPos + (g.bobberBarHeight - 60) / 2f,
        "follow" => g => ReelController.ShouldHold(Snapshot(g, setup), new ReelTuning { Search = false }),
        "planner" => g => ReelController.ShouldHold(Snapshot(g, setup), tuning),
        _ => throw new ArgumentException($"Unknown controller {controller}"),
    };

    private static Game Play(FishInfo fish, Setup setup, Random random, string controller, ReelTuning tuning)
    {
        var game = new GameMinigame(fish, setup, random);
        Func<GameMinigame, bool> readButton = MakeController(controller, setup, tuning);
        while (!game.Done && game.Frames < 20_000)
            game.Update(readButton);
        return new Game(game.Caught, game.Caught && game.perfect, game.treasureCaught);
    }

    /// <summary>Build the controller's input from the game state, the same way the mod does.</summary>
    internal static ReelState Snapshot(GameMinigame g, Setup setup) => new()
    {
        FishPos = g.bobberPosition,
        FishSpeed = g.bobberSpeed,
        FishTarget = g.bobberTargetPosition,
        FishSinkAccel = g.floaterSinkerAcceleration,
        Difficulty = g.difficulty,
        MotionType = g.motionType,
        BarPos = g.bobberBarPos,
        BarSpeed = g.bobberBarSpeed,
        BarHeight = g.bobberBarHeight,
        FishInBar = g.bobberInBar,
        BarbedHooks = setup.BarbedHooks,
        LeadBobbers = setup.LeadBobbers,
        TreasureVisible = g.treasure && !g.treasureCaught && g.treasureAppearTimer <= 0f && g.treasureScale > 0f,
        TreasurePos = g.treasurePosition,
        StillPerfect = g.perfect,
        Progress = g.distanceFromCatching,
        ProgressLoss = setup.TrainingRod ? 0.002f : 0.003f,
        TreasureLevel = g.treasureCatchLevel,
        TreasureHunter = setup.TreasureHunter,
        FishShake = g.fishShakeNonZero,
        ChallengeFishes = -1,
    };

    private static List<FishInfo> LoadFish(string path)
    {
        var list = new List<FishInfo>();
        foreach (string line in File.ReadLines(path))
        {
            string[] p = line.Split('\t');
            if (p.Length < 4) continue;
            int motion = p[3].ToLowerInvariant() switch
            {
                "mixed" => 0, "dart" => 1, "smooth" => 2, "sinker" => 3, "floater" => 4, _ => 0,
            };
            list.Add(new FishInfo(p[0], p[1], float.Parse(p[2], CultureInfo.InvariantCulture), motion));
        }
        return list;
    }

    private static void SetField(ReelTuning tuning, string assignment)
    {
        string[] kv = assignment.Split('=', 2);
        var field = typeof(ReelTuning).GetField(kv[0]) ?? throw new ArgumentException($"No tuning field {kv[0]}");
        field.SetValue(tuning, Convert.ChangeType(kv[1], field.FieldType, CultureInfo.InvariantCulture));
    }

    private readonly record struct Game(bool Caught, bool Perfect, bool Treasure);

    private sealed class Result
    {
        private int n, caught, perfect, treasure;
        public double CaughtRate => n == 0 ? 0 : (double)caught / n;
        public double PerfectRate => n == 0 ? 0 : (double)perfect / n;
        public double TreasureRate => n == 0 ? 0 : (double)treasure / n;
        public void Add(Game g) { n++; if (g.Caught) caught++; if (g.Perfect) perfect++; if (g.Treasure) treasure++; }
        public void Merge(Result r) { n += r.n; caught += r.caught; perfect += r.perfect; treasure += r.treasure; }
    }
}
