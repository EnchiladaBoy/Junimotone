using System;
using System.Collections.Generic;
using System.Diagnostics;
using StardewAssist.Core;
namespace Simulator;

/// <summary>Time one controller decision on real mid-catch states, single-threaded.</summary>
public static class Bench
{
    public static int Run(List<FishInfo> fish, Setup setup, ReelTuning tuning)
    {
        var states = new List<ReelState>();
        var random = new Random(1);
        foreach (var f in fish)
        {
            var g = new GameMinigame(f, setup, new Random(random.Next()));
            while (!g.Done && states.Count < 100_000)
                g.Update(x => { states.Add(Program.Snapshot(x, setup)); return ReelController.ShouldHold(Program.Snapshot(x, setup), new ReelTuning { Search = false }); });
        }
        // How often the button goes from released to pressed (each one plays the rod-bend sound in game).
        {
            long frames = 0, presses = 0;
            foreach (var f in fish)
            {
                var g = new GameMinigame(f, setup, new Random(random.Next()));
                bool last = false;
                while (!g.Done)
                {
                    g.Update(x => ReelController.ShouldHold(Program.Snapshot(x, setup), tuning));
                    if (g.buttonPressed && !last) presses++;
                    last = g.buttonPressed;
                    frames++;
                }
            }
            Console.WriteLine($"Button presses per second: {presses * 60.0 / frames:F1}");
        }
        foreach (int samples in new[] { 8, 16, 24, 32 })
        {
            tuning.Samples = samples;
            for (int i = 0; i < 200; i++) ReelController.ShouldHold(states[i], tuning); // warm up
            var sw = Stopwatch.StartNew();
            int n = Math.Min(states.Count, 3000);
            for (int i = 0; i < n; i++) ReelController.ShouldHold(states[i * (states.Count / n)], tuning);
            Console.WriteLine($"Samples={samples,2}: {sw.Elapsed.TotalMilliseconds / n:F3} ms per frame (game frame budget is 16.7 ms)");
        }

        // Once the Perfect is lost the controller looks further ahead, so those frames cost more.
        tuning.Samples = new ReelTuning().Samples;
        foreach (bool perfect in new[] { true, false })
        {
            var subset = states.FindAll(s => s.StillPerfect == perfect && !(s.TreasureVisible && s.TreasureLevel < 1f));
            if (subset.Count == 0) continue;
            int n = Math.Min(subset.Count, 3000);
            double total = 0, worst = 0;
            for (int i = 0; i < 100; i++) ReelController.ShouldHold(subset[i % subset.Count], tuning); // warm up
            for (int i = 0; i < n; i++)
            {
                var sw = Stopwatch.StartNew();
                ReelController.ShouldHold(subset[i * (subset.Count / n)], tuning);
                double ms = sw.Elapsed.TotalMilliseconds;
                total += ms;
                worst = Math.Max(worst, ms);
            }
            Console.WriteLine($"{(perfect ? "While still Perfect" : "After the Perfect is lost")}: {total / n:F3} ms per frame on average, worst {worst:F2} ms ({n} frames)");
        }

        // Frames with a chest on the track run the longer treasure search (with --treasure).
        var chestStates = states.FindAll(s => s.TreasureVisible && s.TreasureLevel < 1f);
        if (chestStates.Count > 0 && tuning.Treasure != TreasureMode.Off)
        {
            int n = Math.Min(chestStates.Count, 3000);
            double total = 0, worst = 0;
            for (int i = 0; i < 100; i++) ReelController.ShouldHold(chestStates[i % chestStates.Count], tuning); // warm up
            for (int i = 0; i < n; i++)
            {
                var sw = Stopwatch.StartNew();
                ReelController.ShouldHold(chestStates[i * (chestStates.Count / n)], tuning);
                double ms = sw.Elapsed.TotalMilliseconds;
                total += ms;
                worst = Math.Max(worst, ms);
            }
            Console.WriteLine($"With a chest on the track ({tuning.Treasure}): {total / n:F3} ms per frame on average, worst {worst:F2} ms ({n} frames)");
        }
        return 0;
    }
}
