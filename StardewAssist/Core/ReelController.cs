using System;

namespace StardewAssist.Core;

/// <summary>
/// What the controller sees on the frame the game reads the reel button. Values come straight from the
/// game's <c>BobberBar</c> fields at that point in <c>BobberBar.update</c>: the fish has already moved this
/// frame, the bar has not.
/// </summary>
public struct ReelState
{
    /// <summary><c>bobberPosition</c>: the fish's height on the track (0 = top, 532 = lowest).</summary>
    public float FishPos;

    /// <summary><c>bobberSpeed</c>.</summary>
    public float FishSpeed;

    /// <summary><c>bobberTargetPosition</c>, or -1 when the fish has no target.</summary>
    public float FishTarget;

    /// <summary><c>floaterSinkerAcceleration</c>.</summary>
    public float FishSinkAccel;

    /// <summary><c>difficulty</c>.</summary>
    public float Difficulty;

    /// <summary><c>motionType</c>: 0 mixed, 1 dart, 2 smooth, 3 sinker, 4 floater.</summary>
    public int MotionType;

    /// <summary><c>bobberBarPos</c>: top of the green bar.</summary>
    public float BarPos;

    /// <summary><c>bobberBarSpeed</c>.</summary>
    public float BarSpeed;

    /// <summary><c>bobberBarHeight</c>.</summary>
    public int BarHeight;

    /// <summary><c>bobberInBar</c> for this frame (it scales how hard the button pushes the bar).</summary>
    public bool FishInBar;

    /// <summary>Number of Barbed Hooks attached.</summary>
    public int BarbedHooks;

    /// <summary>Number of Lead Bobbers attached.</summary>
    public int LeadBobbers;

    /// <summary>Whether an uncollected treasure chest is on the track.</summary>
    public bool TreasureVisible;

    /// <summary><c>treasurePosition</c>.</summary>
    public float TreasurePos;

    /// <summary><c>perfect</c>: the fish hasn't left the bar yet.</summary>
    public bool StillPerfect;

    /// <summary><c>distanceFromCatching</c>: the catch meter (0 = the fish escapes, 1 = caught).</summary>
    public float Progress;

    /// <summary>
    /// How much the catch meter drops each frame the fish is outside the bar, worked out the way
    /// <c>BobberBar.update</c> does (Trap Bobbers, training rod, Statue of Blessings). 0 before the player's
    /// first catch, when the meter never drops.
    /// </summary>
    public float ProgressLoss;

    /// <summary><c>treasureCatchLevel</c>: how full the chest's meter is (caught at 1).</summary>
    public float TreasureLevel;

    /// <summary>A Treasure Hunter is attached: while the chest is in the bar, the fish leaving costs nothing.</summary>
    public bool TreasureHunter;

    /// <summary><c>fishShake</c> is non-zero: the fish was in the bar when the meter last moved, so it leaving now counts as an escape from the bar.</summary>
    public bool FishShake;

    /// <summary><c>challengeBaitFishes</c>: with Challenge Bait, fish left to lose (the fish escapes when it reaches 0). -1 without it.</summary>
    public int ChallengeFishes;
}

/// <summary>What auto-fishing does about treasure chests.</summary>
public enum TreasureMode
{
    /// <summary>Ignore chests.</summary>
    Off,

    /// <summary>Only take a chest if that doesn't cost the Perfect catch.</summary>
    KeepPerfect,

    /// <summary>Always take the chest, even if that costs the Perfect catch. Never risks losing the fish.</summary>
    Always,
}

/// <summary>Settings for the controller's search. The defaults were tuned with the simulator.</summary>
public sealed class ReelTuning
{
    /// <summary>How many frames ahead each plan is scored.</summary>
    public int Horizon = 40;

    /// <summary>
    /// How many possible fish futures to score each plan against, drawn with the game's own rules for how
    /// the fish picks where to dart. 0 = a single "no surprises" prediction.
    /// </summary>
    public int Samples = 32;

    /// <summary>How much less each later frame counts.</summary>
    public float Discount = 0.95f;

    /// <summary>
    /// While the catch is still perfect: cost of the fish first leaving the bar, times how many frames early
    /// that happens. Large enough to outweigh everything else, so the plan that keeps the fish longest wins.
    /// </summary>
    public float FirstExitPenalty = 1e6f;

    /// <summary>Cost of each frame the fish is outside the bar (this is what loses the fish).</summary>
    public float OutPenalty = 1000f;

    /// <summary>Extra cost per pixel the fish is outside the bar.</summary>
    public float OutSlope = 10f;

    /// <summary>How close to the bar's edge (as a share of half the catch zone) the fish may get before it costs.</summary>
    public float MarginFraction = 0.6f;

    /// <summary>Cost per squared pixel inside the margin.</summary>
    public float MarginWeight = 1f;

    /// <summary>Cost per squared pixel the fish is off the bar's centre.</summary>
    public float CenterWeight = 0.02f;

    /// <summary>
    /// Landing settings: used once the Perfect is lost and the only goal is filling the catch meter. 0 means
    /// "same as the normal value". Landing rewards looking further ahead (a long move toward where the fish
    /// is going pays off later), while keeping a Perfect is decided by the next few frames. Measured on fish
    /// of difficulty 60 and up over four rods, these three settings together raise catches from 86.3% to
    /// 87.7% and leave Perfect catches unchanged; longer fixed openings and lead plans added nothing.
    /// </summary>
    public int LandHorizon = 80;

    /// <summary>Landing: how much less each later frame counts (0 = <see cref="Discount"/>).</summary>
    public float LandDiscount = 0.98f;

    /// <summary>Landing: fish futures per plan (0 = <see cref="Samples"/>).</summary>
    public int LandSamples = 0;

    /// <summary>
    /// Landing: cost of the catch meter running out inside the look-ahead (0 = don't track the meter). Makes
    /// the controller prefer a plan that survives over one with slightly more time on the fish.
    /// </summary>
    public float EscapePenalty = 100_000f;

    /// <summary>
    /// Landing: also try longer fixed openings (hold or release for 48 or 64 frames). Off: it measured no
    /// better (87.75% against 87.69% caught) for 13% more work per frame.
    /// </summary>
    public bool LandLongPlans = false;

    /// <summary>
    /// Landing: also try plans that steer toward where the fish is heading (its target) instead of where
    /// it is now. The values are how many frames ahead to aim; 0 = off. Experimental: not measured yet.
    /// </summary>
    public int LandLeadPlans = 0;

    /// <summary>What to do about treasure chests.</summary>
    public TreasureMode Treasure = TreasureMode.Off;

    /// <summary>
    /// A chest plan is only used if, in every sampled future, the catch meter never drops below the reserve
    /// (so the fish can't slip away during or after the plan). This is the fixed part; harder and shakier
    /// fish need more: see <see cref="ReservePerDifficulty"/> and <see cref="ReserveRisk"/>.
    /// </summary>
    public float ProgressReserve = 0.04f;

    /// <summary>
    /// Extra reserve per point of difficulty above 50. Off: <see cref="ReserveRisk"/> covers this better,
    /// because it also knows the rod. With both, the same catches and 2 points fewer chests.
    /// </summary>
    public float ReservePerDifficulty = 0f;

    /// <summary>
    /// Extra reserve for fish the bar can't hold steadily, so that going for a chest never noticeably raises
    /// the odds of losing the fish. The controller measures how the catch meter moves when it just follows
    /// this fish: average gain and spread over the look-ahead. Their ratio (spread² / 2·gain) is the meter
    /// level at which the chance of the meter running out later falls by e; the reserve is this many times
    /// that. A fish held all the time adds nothing; a fish the bar barely holds makes the reserve unreachable,
    /// so only chests that cost no meter are taken. 0 = off.
    /// <para>Measured over four rods and every fish of difficulty 40 and up, with a chest in every catch
    /// (4,992 catches, same seeds): ignoring chests lands 92.21%. Without this, going for chests lands
    /// 91.49% and collects 91.1% of chests; the losses are all on fish that are hard for the rod. At 4 it
    /// lands 92.19% and collects 86.7%; at 7, 92.21% and 79.9% (with the difficulty reserve on).</para>
    /// </summary>
    public float ReserveRisk = 4f;

    /// <summary>Fish futures used for that measurement.</summary>
    public int RiskSamples = 48;

    /// <summary>A chest plan must collect the chest in at least this share of sampled futures.</summary>
    public float MinChestShare = 0.5f;

    /// <summary>
    /// In <see cref="TreasureMode.Always"/>: how many collected chests one lost Perfect is worth, when
    /// comparing plans over sampled futures. Small, so the chest comes first, but a plan that keeps the
    /// Perfect and almost always gets the chest wins over one that surely gets it and surely loses the Perfect.
    /// </summary>
    public float PerfectWeight = 0.25f;

    /// <summary>Longest horizon while a chest is on the track (it takes 74 frames in the bar to collect).</summary>
    public int TreasureHorizon = 150;

    /// <summary>Frames added to the chest's remaining fill time to get the horizon.</summary>
    public int TreasureHorizonExtra = 60;

    /// <summary>
    /// After a plan collects the chest, keep simulating at least this many frames (past the horizon if
    /// needed), so the reserve also has to hold while the bar travels back to the fish.
    /// </summary>
    public int TreasureRecovery = 60;

    /// <summary>Fish futures per plan while a chest is on the track (fewer, because the horizon is longer).</summary>
    public int TreasureSamples = 24;

    /// <summary>When false, skip the search and use only the follow rule (for comparisons in the simulator).</summary>
    public bool Search = true;
}

/// <summary>
/// Decides, each frame, whether to hold or release the reel button so the bar follows the fish. The bar
/// then moves by the game's own physics, exactly as if a player pressed the button.
///
/// Each frame it draws several possible futures for the fish (using the game's rules for when and where
/// fish dart), tries a set of plans against all of them, and does the first step of the plan that keeps
/// the fish inside the bar longest on average. Plans are "hold (or release) for k frames, then follow
/// the fish", and "follow the fish, keeping it a bit above/below the bar's centre". The offset plans
/// matter for hard fish: they usually dart back toward the middle of the track, and the bar is too slow
/// to catch a dart it isn't already leaning into.
/// </summary>
public static class ReelController
{
    private const float BarTrack = 568f;
    private const float FishTrackMax = 532f;

    private static readonly Plan[] Plans = BuildPlans();
    private static readonly Plan[] LongPlans = { new(true, 48, 0f), new(false, 48, 0f), new(true, 64, 0f), new(false, 64, 0f) };
    private static readonly Plan[] LeadPlans =
    {
        new(false, 0, 0f, Lead: 8), new(false, 0, 0f, Lead: 16), new(false, 0, 0f, Lead: 32), new(false, 0, 0f, Lead: 64),
        new(false, 0, -0.4f, Lead: 16), new(false, 0, 0.4f, Lead: 16),
    };
    private const int MaxPlans = 64;

    /// <summary>For the simulator's traces: the chest plan picked last on this thread, or -1 for the normal search.</summary>
    [ThreadStatic]
    public static int LastChestPlan;

    /// <summary>Describe a chest plan index from <see cref="LastChestPlan"/>.</summary>
    public static string DescribeChestPlan(int index) => index < 0 || index >= TreasurePlans.Length
        ? ""
        : TreasurePlans[index] switch
        {
            { Goal: Goal.Fish, Frames: 0 } p => $"Fish bias {p.Bias}",
            { Goal: Goal.Fish } p => $"{(p.Hold ? "Hold" : "Release")} {p.Frames}",
            { Switch: > 0 } p => $"{p.Goal} {p.Switch}",
            var p => p.Goal.ToString(),
        };

    /// <summary>Whether to hold the reel button this frame.</summary>
    public static bool ShouldHold(in ReelState s, ReelTuning t)
    {
        if (!t.Search)
            return FollowHold(s.BarPos, s.BarSpeed, s.FishInBar, s.FishPos, s.FishSpeed + s.FishSinkAccel, 0f, in s);

        if (t.Treasure != TreasureMode.Off && s.TreasureVisible && s.TreasureLevel < 1f && TryTreasure(in s, t, out bool hold))
            return hold;
        LastChestPlan = -1;

        // Once the Perfect is lost, the goal is the catch meter, which rewards looking further ahead.
        bool landing = !s.StillPerfect;
        int n = Math.Max(2, landing && t.LandHorizon > 0 ? t.LandHorizon : t.Horizon);
        int samples = Math.Max(1, landing && t.LandSamples > 0 ? t.LandSamples : t.Samples);
        float discount = landing && t.LandDiscount > 0f ? t.LandDiscount : t.Discount;
        float escapePenalty = landing && s.ProgressLoss > 0f ? t.EscapePenalty : 0f;

        Span<Plan> plans = stackalloc Plan[MaxPlans];
        int planCount = 0;
        foreach (Plan p in Plans) plans[planCount++] = p;
        if (landing && t.LandLongPlans)
            foreach (Plan p in LongPlans) plans[planCount++] = p;
        bool leads = landing && t.LandLeadPlans > 0;
        if (leads)
            foreach (Plan p in LeadPlans) plans[planCount++] = p;
        plans = plans[..planCount];

        Span<float> fish = stackalloc float[n + 1];
        Span<float> fishVel = stackalloc float[n + 1];
        Span<float> fishTarget = leads ? stackalloc float[n + 1] : default;
        Span<double> cost = stackalloc double[planCount];
        Span<bool> first = stackalloc bool[planCount];
        cost.Clear();
        float approach = leads ? ApproachRate(s.Difficulty) : 0f;

        var random = new FastRandom(Seed(in s));
        for (int k = 0; k < samples; k++)
        {
            if (t.Samples <= 0)
            {
                PredictFish(in s, fish, fishVel);
                fishTarget.Fill(-1f);
            }
            else
                SampleFish(in s, ref random, fish, fishVel, fishTarget);

            for (int p = 0; p < planCount; p++)
                cost[p] += Rollout(in s, t, fish, fishVel, fishTarget, plans[p], discount, escapePenalty, approach, out first[p]);
        }

        int best = 0;
        for (int p = 1; p < planCount; p++)
        {
            if (cost[p] < cost[best])
                best = p;
        }
        return first[best];
    }

    /// <summary>
    /// With a chest on the track, look for a plan that collects it safely: in every sampled future the
    /// fish never escapes and the catch meter stays above the reserve (and, when keeping the Perfect comes
    /// first, the fish never leaves the bar). If there is one, pick the best and return its first step;
    /// otherwise return false and keep fishing normally (a chest that isn't safe yet often becomes safe
    /// once the catch meter has filled more).
    /// </summary>
    private static bool TryTreasure(in ReelState s, ReelTuning t, out bool hold)
    {
        hold = false;
        int horizon = Math.Clamp((int)((1f - s.TreasureLevel) / TreasureFill) + t.TreasureHorizonExtra, 2, Math.Max(2, t.TreasureHorizon));
        int recovery = Math.Max(0, t.TreasureRecovery);
        int n = horizon + recovery;
        int samples = Math.Max(1, t.TreasureSamples);
        float reserve = t.ProgressReserve + t.ReservePerDifficulty * Math.Max(0f, s.Difficulty - 50f);
        if (t.ReserveRisk > 0f)
            reserve += t.ReserveRisk * Shakiness(in s, t, n);
        bool perfectFirst = t.Treasure == TreasureMode.KeepPerfect && s.StillPerfect;

        Span<float> fish = stackalloc float[n + 1];
        Span<float> fishVel = stackalloc float[n + 1];
        Span<bool> unsafePlan = stackalloc bool[TreasurePlans.Length];
        Span<int> chests = stackalloc int[TreasurePlans.Length];
        Span<int> perfectLosses = stackalloc int[TreasurePlans.Length];
        Span<double> comfort = stackalloc double[TreasurePlans.Length];
        Span<int> chestFrames = stackalloc int[TreasurePlans.Length];
        Span<bool> first = stackalloc bool[TreasurePlans.Length];
        unsafePlan.Clear();
        chestFrames.Clear();
        chests.Clear();
        perfectLosses.Clear();
        comfort.Clear();

        var random = new FastRandom(Seed(in s) ^ 0x9E3779B97F4A7C15UL);
        for (int k = 0; k < samples; k++)
        {
            SampleFish(in s, ref random, fish, fishVel, default);
            for (int p = 0; p < TreasurePlans.Length; p++)
            {
                if (unsafePlan[p])
                    continue;
                Outcome o = TreasureRollout(in s, t, fish, fishVel, TreasurePlans[p], reserve, horizon, recovery, out first[p]);
                if (o.Unsafe || (perfectFirst && o.PerfectLost))
                {
                    unsafePlan[p] = true;
                    continue;
                }
                if (o.Chest) chests[p]++;
                if (o.PerfectLost) perfectLosses[p]++;
                comfort[p] += o.Comfort;
                chestFrames[p] += o.ChestFrame;
            }
        }

        int best = -1;
        double bestScore = double.NegativeInfinity;
        for (int p = 0; p < TreasurePlans.Length; p++)
        {
            if (unsafePlan[p] || chests[p] < t.MinChestShare * samples)
                continue;
            // Ties go to the plan that collects the chest sooner (so the bar commits instead of dithering
            // between "now" and "a bit later"), then to the one that keeps the fish best.
            double score = chests[p] - t.PerfectWeight * perfectLosses[p];
            if (score > bestScore
                || (score == bestScore && (chestFrames[p] < chestFrames[best] || (chestFrames[p] == chestFrames[best] && comfort[p] < comfort[best]))))
            {
                best = p;
                bestScore = score;
            }
        }
        if (best < 0)
            return false;
        hold = first[best];
        LastChestPlan = best;
        return true;
    }

    /// <summary>
    /// How shaky the hold on this fish is: the catch-meter level at which the chance of losing the fish later
    /// falls by e (see <see cref="ReelTuning.ReserveRisk"/>). Measured by following the fish from a bar
    /// resting on it, so it describes the fish and the bar rather than where the bar happens to be now
    /// (halfway to a chest, say).
    /// </summary>
    private static float Shakiness(in ReelState s, ReelTuning t, int frames)
    {
        const float Hopeless = 10f;
        if (s.ProgressLoss <= 0f)
            return 0f; // the meter can't go down
        int samples = Math.Max(2, t.RiskSamples);
        int h = s.BarHeight;
        Span<float> fish = stackalloc float[frames + 1];
        Span<float> fishVel = stackalloc float[frames + 1];
        var random = new FastRandom(Seed(in s) ^ 0xD1B54A32D192ED03UL);
        double sum = 0, sumSquares = 0;
        for (int k = 0; k < samples; k++)
        {
            SampleFish(in s, ref random, fish, fishVel, default);
            float pos = Math.Clamp(fish[0] - (h - 60) / 2f, 0f, BarTrack - h);
            float speed = 0f;
            bool inBar = FishInBar(fish[0], pos, h);
            float delta = 0f;
            for (int j = 0; j < frames; j++)
            {
                bool press = FollowHold(pos, speed, inBar, fish[j], fishVel[j], 0f, in s);
                StepBar(ref pos, ref speed, press, inBar, fish[j], in s);
                delta += inBar ? ProgressGain : -s.ProgressLoss;
                inBar = FishInBar(fish[j + 1], pos, h);
            }
            sum += delta;
            sumSquares += (double)delta * delta;
        }
        double mean = sum / samples;
        double variance = Math.Max(0, (sumSquares - samples * mean * mean) / (samples - 1));
        if (mean <= 0)
            return Hopeless;
        return (float)Math.Min(Hopeless, variance / (2 * mean));
    }

    /// <summary>What a plan steers the bar toward after its fixed opening frames.</summary>
    private enum Goal
    {
        /// <summary>The fish (with the plan's bias).</summary>
        Fish,

        /// <summary>The chest until it's collected, then the fish.</summary>
        Chest,

        /// <summary>The chest, kept near the bar's edge on the fish's side, then the fish.</summary>
        ChestLean,

        /// <summary>Halfway between the fish and the chest (gets both when they're close), then the fish.</summary>
        Midpoint,

        /// <summary>The fish for <see cref="Plan.Switch"/> frames, then the chest, then the fish.</summary>
        FishThenChest,

        /// <summary>The chest for <see cref="Plan.Switch"/> frames, then the fish.</summary>
        ChestThenFish,
    }

    /// <summary>A candidate plan: a fixed button state for some frames, then follow a goal.</summary>
    /// <param name="Lead">Aim at where the fish will be this many frames ahead, given its target (0 = where it is now).</param>
    private readonly record struct Plan(bool Hold, int Frames, float Bias, Goal Goal = Goal.Fish, int Switch = 0, int Lead = 0);

    /// <summary>How much the chest's meter fills per frame in the bar.</summary>
    private const float TreasureFill = 0.0135f;

    /// <summary>How much the chest's meter drains per frame outside the bar.</summary>
    private const float TreasureDrain = 0.01f;

    /// <summary>How much the catch meter fills per frame the fish is in the bar.</summary>
    private const float ProgressGain = 0.002f;

    private static readonly Plan[] TreasurePlans = BuildTreasurePlans();

    private static Plan[] BuildPlans()
    {
        var plans = new System.Collections.Generic.List<Plan>();
        foreach (float bias in new[] { 0f, -0.3f, 0.3f, -0.6f, 0.6f })
            plans.Add(new Plan(false, 0, bias));
        foreach (int k in new[] { 1, 2, 3, 4, 6, 8, 12, 16, 24, 32 })
        {
            plans.Add(new Plan(true, k, 0f));
            plans.Add(new Plan(false, k, 0f));
        }
        return plans.ToArray();
    }

    private static Plan[] BuildTreasurePlans()
    {
        var plans = new System.Collections.Generic.List<Plan>(BuildPlans())
        {
            new(false, 0, 0f, Goal.Chest),
            new(false, 0, 0f, Goal.ChestLean),
            new(false, 0, 0f, Goal.Midpoint),
        };
        foreach (int k in new[] { 10, 20, 40, 60 })
            plans.Add(new Plan(false, 0, 0f, Goal.FishThenChest, k));
        foreach (int k in new[] { 20, 40 })
            plans.Add(new Plan(false, 0, 0f, Goal.ChestThenFish, k));
        return plans.ToArray();
    }

    /// <summary>Score one plan against one fish future.</summary>
    /// <param name="fishTarget">The fish's target on each frame (only needed for plans with a lead).</param>
    /// <param name="escapePenalty">If above 0, follow the catch meter and add this when it runs out.</param>
    /// <param name="approach">Share of the distance to its target the fish covers per frame (for plans with a lead).</param>
    private static double Rollout(in ReelState s, ReelTuning t, ReadOnlySpan<float> fish, ReadOnlySpan<float> fishVel, ReadOnlySpan<float> fishTarget, Plan plan, float discount, float escapePenalty, float approach, out bool firstAction)
    {
        float pos = s.BarPos;
        float speed = s.BarSpeed;
        bool inBar = s.FishInBar;
        double cost = 0;
        double weight = 1;
        bool exited = !s.StillPerfect;
        float meter = s.Progress;
        float keep = plan.Lead > 0 ? MathF.Pow(1f - approach, plan.Lead) : 1f;
        firstAction = false;

        int n = fish.Length - 1;
        for (int j = 0; j < n; j++)
        {
            // Decide using only what would be known on that frame: where the fish is, how it's moving, and its target.
            bool press;
            if (j < plan.Frames)
                press = plan.Hold;
            else if (plan.Lead > 0 && fishTarget[j] >= 0f && Math.Abs(fish[j] - fishTarget[j]) > 3f)
            {
                // Aim at where the fish will be when it has covered most of the way to its target.
                float aim = fishTarget[j] + (fish[j] - fishTarget[j]) * keep;
                float aimVel = (fishTarget[j] - aim) * approach;
                press = FollowHold(pos, speed, inBar, aim - aimVel, aimVel, plan.Bias, in s);
            }
            else
                press = FollowHold(pos, speed, inBar, fish[j], fishVel[j], plan.Bias, in s);
            if (j == 0)
                firstAction = press;

            // The catch meter moves by whether the fish was in the bar before the bar moved (the game's order).
            if (escapePenalty > 0f)
            {
                meter += inBar ? ProgressGain : -s.ProgressLoss;
                if (meter >= 1f)
                    break; // landed: nothing after this matters
                if (meter <= 0f)
                {
                    cost += weight * escapePenalty;
                    break;
                }
            }

            StepBar(ref pos, ref speed, press, inBar, fish[j], in s);
            inBar = FishInBar(fish[j + 1], pos, s.BarHeight);
            if (!inBar && !exited)
            {
                exited = true;
                cost += (double)t.FirstExitPenalty * (n - j);
            }
            cost += weight * FrameCost(fish[j + 1], pos, inBar, in s, t);
            weight *= discount;
        }
        return cost;
    }

    /// <summary>
    /// The average share of the remaining distance to its target that a fish covers each frame: the game
    /// divides the distance by a random 10-29 plus (100 - difficulty).
    /// </summary>
    private static float ApproachRate(float difficulty)
    {
        float offset = 100f - Math.Min(100f, difficulty);
        float sum = 0f;
        for (int r = 10; r < 30; r++)
            sum += 1f / (r + offset);
        return sum / 20f;
    }

    /// <summary>How one plan played out against one sampled fish future.</summary>
    private struct Outcome
    {
        /// <summary>The fish escaped, or the catch meter dropped below the reserve.</summary>
        public bool Unsafe;

        /// <summary>The chest was collected before the fish was landed.</summary>
        public bool Chest;

        /// <summary>The fish left the bar while the catch was still Perfect.</summary>
        public bool PerfectLost;

        /// <summary>The frame the chest was collected (the horizon if it wasn't).</summary>
        public int ChestFrame;

        /// <summary>How well the fish was kept in the bar (lower is better; same measure as the normal search).</summary>
        public double Comfort;
    }

    /// <summary>
    /// Play one plan against one fish future while a chest is on the track. Unlike <see cref="Rollout"/>,
    /// this tracks the catch meter and the chest's meter frame by frame, in the same order as
    /// <c>BobberBar.update</c> (bar moves, then the chest check, then the catch meter).
    /// </summary>
    /// <param name="horizon">Frames to simulate if the chest isn't collected.</param>
    /// <param name="recovery">Frames to keep simulating after the chest is collected (the fish samples cover <paramref name="horizon"/> + this).</param>
    private static Outcome TreasureRollout(in ReelState s, ReelTuning t, ReadOnlySpan<float> fish, ReadOnlySpan<float> fishVel, Plan plan, float reserve, int horizon, int recovery, out bool firstAction)
    {
        int h = s.BarHeight;
        float pos = s.BarPos;
        float speed = s.BarSpeed;
        bool inBar = s.FishInBar;
        float progress = s.Progress;
        float level = s.TreasureLevel;
        bool shake = s.FishShake;
        int challenge = s.ChallengeFishes;
        int n = fish.Length - 1;
        int end = Math.Min(horizon, n);
        var o = new Outcome { ChestFrame = n };
        bool perfect = s.StillPerfect;
        double weight = 1;
        firstAction = false;

        for (int j = 0; j < end; j++)
        {
            bool press;
            if (j < plan.Frames)
                press = plan.Hold;
            else
            {
                bool toChest = !o.Chest && plan.Goal switch
                {
                    Goal.Chest or Goal.ChestLean or Goal.Midpoint => true,
                    Goal.FishThenChest => j >= plan.Switch,
                    Goal.ChestThenFish => j < plan.Switch,
                    _ => false,
                };
                if (!toChest)
                    press = FollowHold(pos, speed, inBar, fish[j], fishVel[j], plan.Goal == Goal.Fish ? plan.Bias : 0f, in s);
                else if (plan.Goal == Goal.Midpoint)
                    press = FollowHold(pos, speed, inBar, (fish[j] + s.TreasurePos) * 0.5f, fishVel[j] * 0.5f, 0f, in s);
                else
                {
                    float lean = plan.Goal == Goal.ChestLean ? (fish[j] > s.TreasurePos ? 0.6f : -0.6f) : 0f;
                    press = FollowHold(pos, speed, inBar, s.TreasurePos, 0f, lean, in s);
                }
            }
            if (j == 0)
                firstAction = press;

            StepBar(ref pos, ref speed, press, inBar, fish[j], in s);

            // The chest check uses where the bar is after this frame's move.
            bool chestIn = false;
            if (!o.Chest)
            {
                chestIn = s.TreasurePos + 12f <= pos - 32f + h && s.TreasurePos - 16f >= pos - 32f;
                if (chestIn)
                {
                    level += TreasureFill;
                    if (level >= 1f)
                    {
                        o.Chest = true;
                        o.ChestFrame = j;
                        end = Math.Max(end, Math.Min(n, j + 1 + recovery)); // the trip back to the fish counts too
                    }
                }
                else
                    level = Math.Max(0f, level - TreasureDrain);
            }

            // The catch meter uses whether the fish was in the bar before it moved. With a Treasure Hunter,
            // the fish being out costs nothing while the chest is in the bar (until the frame it's collected).
            if (inBar)
            {
                progress += ProgressGain;
                shake = true;
            }
            else if (!chestIn || o.Chest || !s.TreasureHunter)
            {
                if (shake)
                {
                    if (perfect)
                    {
                        perfect = false;
                        o.PerfectLost = true;
                    }
                    if (challenge > 0 && --challenge == 0)
                        progress = 0f;
                    shake = false;
                }
                progress -= s.ProgressLoss;
            }
            progress = Math.Clamp(progress, 0f, 1f);

            if (progress >= 1f)
                return o; // fish landed: an uncollected chest is gone, and nothing after this matters
            if (progress < reserve && progress < s.Progress)
            {
                // Below the reserve (or escaped). Starting below it is fine as long as the meter isn't dropping further.
                o.Unsafe = true;
                return o;
            }

            inBar = FishInBar(fish[j + 1], pos, h);
            o.Comfort += weight * FrameCost(fish[j + 1], pos, inBar, in s, t);
            weight *= t.Discount;
        }

        return o;
    }

    /// <summary>
    /// Follow rule: press when the bar is (or, given its speed, soon will be) below where it should be.
    /// This is the time-optimal switch rule for a push-or-fall control. <paramref name="bias"/> shifts
    /// where the fish should sit, as a share of half the catch zone (negative = fish below the centre).
    /// </summary>
    private static bool FollowHold(float barPos, float barSpeed, bool inBar, float targetPos, float targetVel, float bias, in ReelState s)
    {
        // The fish and the chest use the same in-bar test, so the same rule follows either.
        int h = s.BarHeight;
        float halfZone = (h - 28) / 2f;
        float targetNext = targetPos + targetVel;
        float desired = Math.Clamp(targetNext + bias * halfZone - (h - 60) / 2f, 0f, BarTrack - h);
        float error = barPos - desired; // > 0: bar is below where it should be
        float relSpeed = barSpeed - targetVel;
        float accel = 0.25f * (inBar ? (s.BarbedHooks > 0 ? 0.3f : 0.6f) : 1f);
        return error + relSpeed * Math.Abs(relSpeed) / (2f * accel) > 0f;
    }

    private static double FrameCost(float fishPos, float barPos, bool inBar, in ReelState s, ReelTuning t)
    {
        int h = s.BarHeight;
        float lo = barPos - 16f;
        float hi = barPos + h - 44f;
        double cost;

        if (!inBar)
        {
            float outBy = fishPos < lo ? lo - fishPos : fishPos - hi;
            cost = t.OutPenalty + t.OutSlope * Math.Max(0f, outBy);
        }
        else
        {
            // A bar resting on the bottom holds a fish near the bottom however low it goes, so only the
            // top edge is a risk there. It is still a risk: the bar is slow to lift off.
            bool onBottom = fishPos >= 548 - h && barPos >= BarTrack - h - 4;
            float margin = (hi - lo) * 0.5f * t.MarginFraction;
            float room = onBottom ? fishPos - lo : Math.Min(fishPos - lo, hi - fishPos);
            cost = 0;
            if (room < margin)
            {
                float g = margin - room;
                cost += t.MarginWeight * g * g;
            }
            if (!onBottom)
            {
                float off = fishPos - (lo + hi) * 0.5f;
                cost += t.CenterWeight * off * off;
            }
        }

        return cost;
    }

    /// <summary>The game's rule for whether the fish is inside the bar.</summary>
    private static bool FishInBar(float fishPos, float barPos, int h)
    {
        if (fishPos + 12f <= barPos - 32f + h && fishPos - 16f >= barPos - 32f)
            return true;
        return fishPos >= 548 - h && barPos >= BarTrack - h - 4;
    }

    /// <summary>One frame of the game's bar physics.</summary>
    private static void StepBar(ref float pos, ref float speed, bool press, bool inBar, float fishPos, in ReelState s)
    {
        int h = s.BarHeight;
        float accel = press ? -0.25f : 0.25f;
        if (press && (pos == 0f || pos == BarTrack - h))
            speed = 0f;
        if (inBar)
        {
            accel *= s.BarbedHooks > 0 ? 0.3f : 0.6f;
            for (int i = 0; i < s.BarbedHooks; i++)
            {
                if (fishPos + 16f < pos + h / 2)
                    speed -= i > 0 ? 0.05f : 0.2f;
                else
                    speed += i > 0 ? 0.05f : 0.2f;
                if (i > 0)
                    accel *= 0.9f;
            }
        }
        speed += accel;
        pos += speed;
        if (pos + h > BarTrack)
        {
            pos = BarTrack - h;
            speed = -speed * 2f / 3f * (s.LeadBobbers > 0 ? s.LeadBobbers * 0.1f : 1f);
        }
        else if (pos < 0f)
        {
            pos = 0f;
            speed = -speed * 2f / 3f;
        }
    }

    /// <summary>Draw one possible future for the fish, following the game's fish movement rules.</summary>
    /// <param name="fishTarget">If not empty, also receives the fish's target on each frame (-1 for none).</param>
    private static void SampleFish(in ReelState s, ref FastRandom random, Span<float> fish, Span<float> fishVel, Span<float> fishTarget)
    {
        float pos = s.FishPos;
        float speed = s.FishSpeed;
        float target = s.FishTarget;
        float sink = s.FishSinkAccel;
        float difficulty = s.Difficulty;
        int motion = s.MotionType;

        bool wantTargets = !fishTarget.IsEmpty;
        fish[0] = pos;
        fishVel[0] = speed + sink;
        if (wantTargets)
            fishTarget[0] = target;
        for (int j = 1; j < fish.Length; j++)
        {
            if (random.NextDouble() < difficulty * (motion != 2 ? 1 : 20) / 4000f && (motion != 2 || target == -1f))
            {
                float down = 548f - pos;
                float scale = Math.Min(99f, difficulty + random.Next(10, 45)) / 100f;
                target = pos + random.Next((int)Math.Min(-pos, down), (int)down) * scale;
            }
            if (motion == 4)
                sink = Math.Max(sink - 0.01f, -1.5f);
            else if (motion == 3)
                sink = Math.Min(sink + 0.01f, 1.5f);

            if (Math.Abs(pos - target) > 3f && target != -1f)
            {
                float accel = (target - pos) / (random.Next(10, 30) + (100f - Math.Min(100f, difficulty)));
                speed += (accel - speed) / 5f;
            }
            else if (motion != 2 && random.NextDouble() < difficulty / 2000f)
                target = pos + (random.Next(0, 2) == 0 ? random.Next(-100, -51) : random.Next(50, 101));
            else
                target = -1f;

            if (motion == 1 && random.NextDouble() < difficulty / 1000f)
            {
                target = pos + (random.Next(0, 2) == 0
                    ? random.Next(-100 - (int)difficulty * 2, -51)
                    : random.Next(50, 101 + (int)difficulty * 2));
            }
            target = Math.Max(-1f, Math.Min(target, 548f));

            float prev = pos;
            pos = Math.Clamp(pos + speed + sink, 0f, FishTrackMax);
            fish[j] = pos;
            fishVel[j] = pos - prev;
            if (wantTargets)
                fishTarget[j] = target;
        }
    }

    /// <summary>Predict the fish's path with no surprises (no darts), using average values.</summary>
    private static void PredictFish(in ReelState s, Span<float> fish, Span<float> fishVel)
    {
        float pos = s.FishPos;
        float speed = s.FishSpeed;
        float target = s.FishTarget;
        float sink = s.FishSinkAccel;

        float offset = 100f - Math.Min(100f, s.Difficulty);
        float invDen = 0f;
        for (int r = 10; r < 30; r++)
            invDen += 1f / (r + offset);
        invDen /= 20f;

        fish[0] = pos;
        fishVel[0] = speed + sink;
        for (int j = 1; j < fish.Length; j++)
        {
            if (s.MotionType == 4)
                sink = Math.Max(sink - 0.01f, -1.5f);
            else if (s.MotionType == 3)
                sink = Math.Min(sink + 0.01f, 1.5f);

            if (target != -1f && Math.Abs(pos - target) > 3f)
                speed += ((target - pos) * invDen - speed) / 5f;
            else
                target = -1f;

            float prev = pos;
            pos = Math.Clamp(pos + speed + sink, 0f, FishTrackMax);
            fish[j] = pos;
            fishVel[j] = pos - prev;
        }
    }

    /// <summary>Seed from the current state, so the same situation always gets the same decision.</summary>
    private static ulong Seed(in ReelState s)
    {
        unchecked
        {
            ulong h = 1469598103934665603UL;
            h = (h ^ (uint)BitConverter.SingleToInt32Bits(s.FishPos)) * 1099511628211UL;
            h = (h ^ (uint)BitConverter.SingleToInt32Bits(s.BarPos)) * 1099511628211UL;
            h = (h ^ (uint)BitConverter.SingleToInt32Bits(s.BarSpeed)) * 1099511628211UL;
            h = (h ^ (uint)BitConverter.SingleToInt32Bits(s.FishSpeed)) * 1099511628211UL;
            return h == 0 ? 1 : h;
        }
    }

    /// <summary>Small fast random generator (xorshift64) for drawing fish futures.</summary>
    private struct FastRandom
    {
        private ulong state;

        public FastRandom(ulong seed) => state = seed;

        private ulong NextULong()
        {
            state ^= state << 13;
            state ^= state >> 7;
            state ^= state << 17;
            return state;
        }

        public double NextDouble() => (NextULong() >> 11) * (1.0 / (1UL << 53));

        /// <summary>Like <see cref="Random.Next(int, int)"/>: from min (inclusive) to max (exclusive).</summary>
        public int Next(int min, int max) => min >= max ? min : min + (int)((NextULong() >> 33) % (ulong)(max - min));
    }
}
