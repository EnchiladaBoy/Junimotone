using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Simulator;

/// <summary>
/// Upper bound on Perfect catches. Given the fish's whole future path, search every hold/release sequence
/// (merging bar states that are within a hair of each other) for one that keeps the fish in the bar on
/// every frame until it's caught. No real controller can beat this, because none can see the future.
/// </summary>
public static class Oracle
{
    /// <summary>Frames of the fish in the bar needed to go from 0.3 to a catch at +0.002 per frame, plus slack.</summary>
    private const int FramesToCatch = 352;

    public static bool PerfectPossible(FishInfo fish, Setup setup, int seed)
    {
        // Record the fish's path; it doesn't depend on the bar.
        var game = new GameMinigame(fish, setup, new Random(seed)) { Endless = true };
        var path = new List<float>();
        while (path.Count < FramesToCatch)
            game.Update(g => { path.Add(g.bobberPosition); return false; });

        int h = game.bobberBarHeight;
        var states = new List<(float Pos, float Speed)> { (568 - h, 0f) };
        var next = new List<(float, float)>();
        var seen = new HashSet<long>();

        foreach (float fishPos in path)
        {
            next.Clear();
            seen.Clear();
            foreach (var (pos, speed) in states)
            {
                bool inBar = (fishPos + 12f <= pos - 32f + h && fishPos - 16f >= pos - 32f) || (fishPos >= 548 - h && pos >= 568 - h - 4);
                if (!inBar)
                    continue;
                for (int a = 0; a < 2; a++)
                {
                    bool press = a == 1;
                    float p = pos, v = speed;
                    float accel = press ? -0.25f : 0.25f;
                    if (press && (p == 0f || p == 568 - h))
                        v = 0f;
                    // Same as the game's bar code (the fish is always in the bar on frames kept here).
                    accel *= setup.BarbedHooks > 0 ? 0.3f : 0.6f;
                    for (int i = 0; i < setup.BarbedHooks; i++)
                    {
                        if (fishPos + 16f < pos + h / 2) v -= i > 0 ? 0.05f : 0.2f; else v += i > 0 ? 0.05f : 0.2f;
                        if (i > 0) accel *= 0.9f;
                    }
                    v += accel;
                    p += v;
                    if (p + h > 568f) { p = 568 - h; v = -v * 2f / 3f * (setup.LeadBobbers > 0 ? setup.LeadBobbers * 0.1f : 1f); }
                    else if (p < 0f) { p = 0f; v = -v * 2f / 3f; }

                    long key = ((long)MathF.Round(p) << 32) ^ (uint)(int)MathF.Round(v * 10f);
                    if (seen.Add(key))
                        next.Add((p, v));
                }
            }
            if (next.Count == 0)
                return false;
            (states, next) = (next, states);
        }
        return true;
    }

    public static int Run(List<FishInfo> fish, Setup setup, int trials)
    {
        Console.WriteLine($"{setup.Label}: share of catches where a Perfect is physically possible (oracle knows the future)");
        foreach (var band in fish.GroupBy(f => (int)(f.Difficulty / 20) * 20).OrderBy(g => g.Key))
        {
            int n = 0, ok = 0;
            object gate = new();
            Parallel.ForEach(band.SelectMany(f => Enumerable.Range(0, trials).Select(t => (f, t))), x =>
            {
                bool possible = PerfectPossible(x.f, setup, Seeds.For(x.f.Id + setup.Label, x.t));
                lock (gate) { n++; if (possible) ok++; }
            });
            Console.WriteLine($"  difficulty {band.Key,3}-{band.Key + 19,-3}: possible {(double)ok / n,6:P1}");
        }
        foreach (var f in fish.Where(f => f.Difficulty >= 85).OrderByDescending(f => f.Difficulty))
        {
            int ok = Enumerable.Range(0, trials).AsParallel().Count(t => PerfectPossible(f, setup, Seeds.For(f.Id + setup.Label, t)));
            Console.WriteLine($"    {f.Name,-18} ({f.Difficulty} {f.Motion switch { 0 => "mixed", 1 => "dart", 2 => "smooth", 3 => "sinker", _ => "floater" }}): {(double)ok / trials,6:P0}");
        }
        return 0;
    }
}
