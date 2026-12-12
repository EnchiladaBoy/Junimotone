using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using StardewAssist.Core;

namespace Simulator;

/// <summary>
/// Upper bound on the catch rate. Given the fish's whole future path, find the button sequence that keeps
/// the catch meter highest: a search over every bar position and speed, keeping the best meter value for
/// each (bar states within a pixel and a tenth of a pixel per frame of each other are merged). If even this
/// can't land the fish, nothing can. No real controller can match it, because none can see the future.
/// </summary>
public static class CatchOracle
{
    private const float SpeedStep = 0.1f;
    private const int SpeedHalf = 220; // covers +/-22 px per frame; the bar tops out near 16

    /// <summary>Scratch buffers for one search (reused per thread).</summary>
    private sealed class Buffers
    {
        public float[] Meter = Array.Empty<float>(), Pos = Array.Empty<float>(), Speed = Array.Empty<float>();
        public float[] Meter2 = Array.Empty<float>(), Pos2 = Array.Empty<float>(), Speed2 = Array.Empty<float>();
        public List<int> Active = new(), Active2 = new();

        public void Ensure(int size)
        {
            if (Meter.Length >= size)
                return;
            Meter = new float[size]; Pos = new float[size]; Speed = new float[size];
            Meter2 = new float[size]; Pos2 = new float[size]; Speed2 = new float[size];
        }
    }

    [ThreadStatic]
    private static Buffers? buffers;

    /// <summary>Whether the fish can be landed at all, and how many frames the fastest catch takes.</summary>
    public static (bool Caught, int Frames) Solve(FishInfo fish, Setup setup, int seed, int maxFrames = 20_000)
    {
        var game = new GameMinigame(fish, setup, new Random(seed)) { Endless = true };
        var path = new List<float>();
        int h = game.bobberBarHeight;
        float loss = setup.TrainingRod ? 0.002f : 0.003f;
        int posBins = 568 - h + 1;
        int speedBins = SpeedHalf * 2 + 1;

        Buffers b = buffers ??= new Buffers();
        b.Ensure(posBins * speedBins);
        float[] meter = b.Meter, pos = b.Pos, speed = b.Speed, meter2 = b.Meter2, pos2 = b.Pos2, speed2 = b.Speed2;
        List<int> active = b.Active, active2 = b.Active2;
        foreach (int i in active) meter[i] = 0f;
        foreach (int i in active2) meter2[i] = 0f;
        active.Clear();
        active2.Clear();

        int start = Key(568 - h, 0f, speedBins);
        meter[start] = 0.3f;
        pos[start] = 568 - h;
        speed[start] = 0f;
        active.Add(start);

        for (int frame = 0; frame < maxFrames; frame++)
        {
            while (path.Count <= frame)
                game.Update(g => { path.Add(g.bobberPosition); return false; });
            float fishPos = path[frame];

            foreach (int i in active)
            {
                float p0 = pos[i], v0 = speed[i];
                bool inBar = (fishPos + 12f <= p0 - 32f + h && fishPos - 16f >= p0 - 32f) || (fishPos >= 548 - h && p0 >= 568 - h - 4);
                float m = meter[i] + (inBar ? 0.002f : -loss);
                meter[i] = 0f;
                if (m >= 1f)
                {
                    foreach (int j in active) meter[j] = 0f;
                    foreach (int j in active2) meter2[j] = 0f;
                    active.Clear();
                    active2.Clear();
                    return (true, frame + 1);
                }
                if (m <= 0f)
                    continue;

                for (int a = 0; a < 2; a++)
                {
                    bool press = a == 1;
                    float p = p0, v = v0;
                    float accel = press ? -0.25f : 0.25f;
                    if (press && (p == 0f || p == 568 - h))
                        v = 0f;
                    if (inBar)
                    {
                        accel *= setup.BarbedHooks > 0 ? 0.3f : 0.6f;
                        for (int k = 0; k < setup.BarbedHooks; k++)
                        {
                            if (fishPos + 16f < p0 + h / 2) v -= k > 0 ? 0.05f : 0.2f; else v += k > 0 ? 0.05f : 0.2f;
                            if (k > 0) accel *= 0.9f;
                        }
                    }
                    v += accel;
                    p += v;
                    if (p + h > 568f) { p = 568 - h; v = -v * 2f / 3f * (setup.LeadBobbers > 0 ? setup.LeadBobbers * 0.1f : 1f); }
                    else if (p < 0f) { p = 0f; v = -v * 2f / 3f; }

                    int key = Key(p, v, speedBins);
                    float old = meter2[key];
                    if (old == 0f)
                        active2.Add(key);
                    if (m > old)
                    {
                        meter2[key] = m;
                        pos2[key] = p;
                        speed2[key] = v;
                    }
                }
            }
            active.Clear();
            if (active2.Count == 0)
                return (false, frame + 1);
            (meter, meter2) = (meter2, meter);
            (pos, pos2) = (pos2, pos);
            (speed, speed2) = (speed2, speed);
            (active, active2) = (active2, active);
        }

        foreach (int j in active) meter[j] = 0f;
        active.Clear();
        return (false, maxFrames);
    }

    private static int Key(float p, float v, int speedBins)
    {
        int vi = Math.Clamp((int)MathF.Round(v / SpeedStep), -SpeedHalf, SpeedHalf) + SpeedHalf;
        return (int)MathF.Round(p) * speedBins + vi;
    }

    /// <summary>
    /// For each difficulty band: how often a catch is possible at all, next to what the controller gets on the
    /// same fish paths, and where the controller's losses happen.
    /// </summary>
    public static int Run(List<FishInfo> fish, Setup setup, int trials, ReelTuning tuning)
    {
        Console.WriteLine($"{setup.Label}: catch rate, best possible (oracle knows the future) vs the controller, same fish paths");
        var perFish = new List<(FishInfo Fish, int N, int Possible, int Caught, int Opening)>();
        foreach (var band in fish.GroupBy(f => (int)(f.Difficulty / 20) * 20).OrderBy(g => g.Key))
        {
            int n = 0, possible = 0, caught = 0, caughtButImpossible = 0, opening = 0;
            long oracleFrames = 0, controllerFrames = 0;
            int both = 0;
            object gate = new();
            Parallel.ForEach(band, f =>
            {
                int fn = 0, fPossible = 0, fCaught = 0, fOpening = 0;
                for (int t = 0; t < trials; t++)
                {
                    int seed = Seeds.For(f.Id + setup.Label, t);
                    var (ok, frames) = Solve(f, setup, seed);

                    var g = new GameMinigame(f, setup, new Random(seed));
                    float peak = g.distanceFromCatching;
                    while (!g.Done && g.Frames < 20_000)
                    {
                        g.Update(x => ReelController.ShouldHold(Program.Snapshot(x, setup), tuning));
                        peak = Math.Max(peak, g.distanceFromCatching);
                    }
                    bool openingLoss = !g.Caught && peak <= 0.3f + 0.05f;

                    fn++;
                    if (ok) fPossible++;
                    if (g.Caught) fCaught++;
                    if (openingLoss) fOpening++;
                    lock (gate)
                    {
                        n++;
                        if (ok) possible++;
                        if (g.Caught) caught++;
                        if (g.Caught && !ok) caughtButImpossible++;
                        if (openingLoss) opening++;
                        if (ok && g.Caught) { both++; oracleFrames += frames; controllerFrames += g.Frames - 20; }
                    }
                }
                lock (gate) perFish.Add((f, fn, fPossible, fCaught, fOpening));
            });
            string time = both > 0 ? $"  time to catch when both do: oracle {oracleFrames / 60.0 / both:F1} s, controller {controllerFrames / 60.0 / both:F1} s" : "";
            Console.WriteLine($"  difficulty {band.Key,3}-{band.Key + 19,-3} ({band.Count(),2} fish): possible {(double)possible / n,6:P1}  controller {(double)caught / n,6:P1}  lost in the opening {(double)opening / n,6:P1}{time}{(caughtButImpossible > 0 ? $"  (oracle missed {caughtButImpossible})" : "")}");
        }
        foreach (var x in perFish.Where(x => x.Possible - x.Caught >= Math.Max(2, x.N / 20)).OrderByDescending(x => x.Possible - x.Caught).Take(24))
            Console.WriteLine($"    {x.Fish.Name,-18} ({x.Fish.Difficulty,3} {x.Fish.Motion switch { 0 => "mixed", 1 => "dart", 2 => "smooth", 3 => "sinker", _ => "floater" }}): possible {(double)x.Possible / x.N,5:P0}  controller {(double)x.Caught / x.N,5:P0}  lost in the opening {(double)x.Opening / x.N,5:P0}");
        return 0;
    }
}
