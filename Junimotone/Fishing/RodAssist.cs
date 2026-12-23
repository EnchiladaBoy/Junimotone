using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Junimotone.Core;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Tools;

namespace Junimotone.Fishing;

/// <summary>
/// The player's part of fishing around the reeling minigame, done at the right moment for you:
/// <list type="bullet">
/// <item><b>Facing the water.</b> As a cast starts (<c>FishingRod.beginUsing</c>), you're turned to face the
/// best water you can reach, before the game reads which way you're facing. The game makes the same turn
/// itself for a mouse click (<c>Game1.pressUseToolButton</c> faces you toward the cursor).</item>
/// <item><b>Perfect cast.</b> The game releases a cast by calling <c>FishingRod.startCasting</c> when you let go
/// of the button. That one call in <c>FishingRod.tickUpdate</c> is routed through <see cref="OnRelease"/>,
/// which holds it back until the power meter reaches the best power; and if you're still holding at that
/// point, the call is made for you. The meter fills by the game's own code, so a full-power cast is a
/// real "MAX" cast. (The call site is rewritten, rather than <c>startCasting</c> patched, because a method
/// that small can be inlined into its caller, where a patch on it wouldn't run.)</item>
/// <item><b>Hooking.</b> When a fish bites, this makes the same call the game's own Auto-Hook rod
/// enchantment makes (<c>FishingRod.DoFunction</c> at the bobber), a moment after the bite.</item>
/// </list>
/// One more thing follows from the perfect cast: while the line is out, the game treats letting go of the tool
/// button as "reel in". If you were still holding the button when the cast was released for you, letting
/// go afterwards would pull the line straight back out, so that one release is ignored.
/// </summary>
internal static class RodAssist
{
    /// <summary>How long after the bite to hook, so the "!" and the chime come first (the game allows 800 ms).</summary>
    private const float HookDelayMs = 120f;

    private static Func<ModConfig> getConfig = null!;
    private static IMonitor monitor = null!;
    private static Action<FishingRod>? startCasting;
    private static int releaseHooks;
    private static bool loggedError;

    /// <summary>The cast being charged on each screen: which rod, and the power to release it at.</summary>
    private static readonly PerScreen<CastPlan> Plan = new(() => new CastPlan());

    /// <summary>For an errand after one kind of fish: the only water to cast into, by its tile and how far it is from the shore. None in normal play.</summary>
    public static Func<Point, int, bool>? Only
    {
        get => only.Value;
        set => only.Value = value;
    }

    private static readonly PerScreen<Func<Point, int, bool>?> only = new();

    /// <summary>Whether a cast from where the player stands reaches water worth casting into, whichever way they turn.</summary>
    public static bool ReachesWater(Farmer who) => Choose(who, anyDirection: true).Score > 0;

    private sealed class CastPlan
    {
        public FishingRod? Rod;
        public float Power = -1f;

        /// <summary>The cast was started by <see cref="FishingLoop"/>, so it's released at the best power whatever the setting.</summary>
        public bool ByLoop;

        /// <summary>The tool button has been held since this cast was released for the player.</summary>
        public bool HeldSinceRelease;

        /// <summary>The last tick the button was seen held (the release is handled within a tick of that).</summary>
        public int LastHeldTick;
    }

    /// <summary>Apply the patches. Returns the names of any game methods that couldn't be found (empty if all were).</summary>
    public static string Apply(Harmony harmony, IMonitor monitor, Func<ModConfig> getConfig)
    {
        RodAssist.getConfig = getConfig;
        RodAssist.monitor = monitor;
        var missing = new List<string>();

        MethodInfo? start = AccessTools.Method(typeof(FishingRod), "startCasting", Type.EmptyTypes);
        MethodInfo? begin = AccessTools.Method(typeof(FishingRod), nameof(FishingRod.beginUsing), new[] { typeof(GameLocation), typeof(int), typeof(int), typeof(Farmer) });
        MethodInfo? tick = AccessTools.Method(typeof(FishingRod), nameof(FishingRod.tickUpdate), new[] { typeof(GameTime), typeof(Farmer) });
        MethodInfo? end = AccessTools.Method(typeof(Tool), nameof(Tool.endUsing), new[] { typeof(GameLocation), typeof(Farmer) });
        if (start is null) missing.Add("FishingRod.startCasting");
        if (begin is null) missing.Add("FishingRod.beginUsing");
        if (tick is null) missing.Add("FishingRod.tickUpdate");
        if (end is null) missing.Add("Tool.endUsing");
        if (start is null || begin is null || tick is null || end is null)
            return string.Join(", ", missing);

        startCasting = AccessTools.MethodDelegate<Action<FishingRod>>(start);
        harmony.Patch(begin,
            prefix: new HarmonyMethod(typeof(RodAssist), nameof(BeforeBeginUsing)),
            postfix: new HarmonyMethod(typeof(RodAssist), nameof(AfterBeginUsing)));
        harmony.Patch(tick,
            postfix: new HarmonyMethod(typeof(RodAssist), nameof(AfterTickUpdate)),
            transpiler: new HarmonyMethod(typeof(RodAssist), nameof(Transpile)));
        harmony.Patch(end, prefix: new HarmonyMethod(typeof(RodAssist), nameof(BeforeEndUsing)));
        // Without the release hook a cast still goes at full power if you keep holding, but letting go early casts early.
        return releaseHooks == 1 ? "" : "the cast release in FishingRod.tickUpdate";
    }

    /*********
    ** Patches
    *********/
    /// <summary>A cast is about to start charging: turn to face the best water first.</summary>
    private static void BeforeBeginUsing(Farmer who)
    {
        try
        {
            // (An exhausted player gets no cast from the game, so there's nothing to aim.)
            if (who is null || !who.IsLocalPlayer || who.Stamina <= 1f || !getConfig().AimsForYou)
                return;
            CastChoice cast = Choose(who, anyDirection: true);
            if (cast.Score > 0 && cast.Direction != who.FacingDirection)
                who.FacingDirection = cast.Direction;
        }
        catch (Exception ex)
        {
            LogOnce(ex);
        }
    }

    /// <summary>A new cast started charging: its release power is worked out on the first tick, and the fishing loop is told.</summary>
    private static void AfterBeginUsing(FishingRod __instance, Farmer who)
    {
        try
        {
            if (who is null || !who.IsLocalPlayer)
                return;
            CastPlan plan = Plan.Value;
            plan.Rod = __instance;
            plan.Power = -1f;
            plan.HeldSinceRelease = false;
            plan.ByLoop = FishingLoop.IsStartingCast;
            if (__instance.isTimingCast) // (an exhausted player gets no cast)
                FishingLoop.CastStarted(__instance, who);
        }
        catch (Exception ex)
        {
            LogOnce(ex);
        }
    }

    /// <summary>Route the game's one "release the cast" call through <see cref="OnRelease"/>.</summary>
    private static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        MethodInfo? start = AccessTools.Method(typeof(FishingRod), "startCasting", Type.EmptyTypes);
        MethodInfo? hook = AccessTools.Method(typeof(RodAssist), nameof(OnRelease));
        if (start is null || hook is null)
            return code;
        var calls = code.Where(i => i.Calls(start)).ToList();
        if (calls.Count != 1)
            return code; // not the code this was written for: leave it alone
        calls[0].opcode = OpCodes.Call;
        calls[0].operand = hook; // the rod is already on the stack as the argument
        releaseHooks = 1;
        return code;
    }

    /// <summary>
    /// Called by the patched game code where it would release the cast because you let go of the button.
    /// Holds the release back until the chosen power, then lets it through.
    /// </summary>
    public static void OnRelease(FishingRod rod)
    {
        try
        {
            Farmer who = rod.lastUser;
            if (who is not null && who.IsLocalPlayer && rod.isTimingCast && ReleasesForYou(rod, Plan.Value) && !ReachedPower(rod, who, Plan.Value))
                return; // keep charging
        }
        catch (Exception ex)
        {
            LogOnce(ex);
        }
        startCasting!(rod);
    }

    /// <summary>After each rod tick: release the cast at the chosen power, and hook a fish that's biting.</summary>
    private static void AfterTickUpdate(FishingRod __instance, GameTime time, Farmer who)
    {
        try
        {
            if (who is null || !who.IsLocalPlayer)
                return;
            ModConfig config = getConfig();

            CastPlan plan = Plan.Value;
            if (__instance.isTimingCast)
            {
                // Still charging here means you're still holding (or the release hook is missing): let go for you.
                if (ReleasesForYou(__instance, plan) && startCasting is not null && ReachedPower(__instance, who, plan))
                {
                    startCasting(__instance);
                    plan.HeldSinceRelease = ToolButtonDown();
                    plan.LastHeldTick = Game1.ticks;
                }
                return;
            }

            // Still holding the button from the cast that was released for them?
            if (plan.HeldSinceRelease)
            {
                if (ToolButtonDown())
                    plan.LastHeldTick = Game1.ticks;
                else if (Game1.ticks - plan.LastHeldTick > 1)
                    plan.HeldSinceRelease = false;
            }

            // A fish is biting and nobody has reacted yet (a rod with the Auto-Hook enchantment already has).
            if (config.HooksForYou
                && __instance.isFishing && __instance.isNibbling && !__instance.hit
                && !__instance.isReeling && !__instance.pullingOutOfWater && !__instance.fishCaught
                && __instance.fishingNibbleAccumulator >= HookDelayMs
                && who.currentLocation is not null && Game1.activeClickableMenu is null)
            {
                Vector2 bobber = __instance.bobber.Value;
                __instance.DoFunction(who.currentLocation, (int)bobber.X, (int)bobber.Y, 1, who);
            }
        }
        catch (Exception ex)
        {
            LogOnce(ex);
        }
    }

    /// <summary>
    /// The game is about to act on the tool button being let go. For a rod with its line out that means
    /// "reel in", which isn't what letting go of a cast that was already released for you should do.
    /// </summary>
    private static bool BeforeEndUsing(Tool __instance, Farmer who)
    {
        try
        {
            if (__instance is not FishingRod rod || who is null || !who.IsLocalPlayer)
                return true;
            CastPlan plan = Plan.Value;
            if (!plan.HeldSinceRelease || !ReferenceEquals(plan.Rod, rod))
                return true;
            plan.HeldSinceRelease = false;
            return Game1.ticks - plan.LastHeldTick > 1; // false = this is that stale release: ignore it
        }
        catch (Exception ex)
        {
            LogOnce(ex);
            return true;
        }
    }

    /// <summary>Whether any of the buttons the game casts with is down (the same ones it checks).</summary>
    private static bool ToolButtonDown()
    {
        return Game1.input.GetMouseState().LeftButton == ButtonState.Pressed
            || Game1.isOneOfTheseKeysDown(Game1.GetKeyboardState(), Game1.options.useToolButton)
            || (Game1.options.gamepadControls && Game1.input.GetGamePadState().IsButtonDown(Buttons.X));
    }

    /*********
    ** Cast power
    *********/
    /// <summary>Whether this cast is let go for the player: the setting is on, or nobody's holding the button because the mod started it.</summary>
    private static bool ReleasesForYou(FishingRod rod, CastPlan plan)
    {
        return getConfig().CastsForYou || (plan.ByLoop && ReferenceEquals(plan.Rod, rod));
    }

    /// <summary>Whether the meter has reached the power this cast should be released at.</summary>
    private static bool ReachedPower(FishingRod rod, Farmer who, CastPlan plan)
    {
        if (!ReferenceEquals(plan.Rod, rod) || plan.Power < 0f)
        {
            plan.Rod = rod;
            plan.Power = Choose(who, anyDirection: false).Power;
        }
        // The meter is on its way down (the setting was turned on mid-cast): don't wait for another lap.
        if (rod.castingTimerSpeed < 0f)
            return true;
        // Full power means the meter's actual top (the game clamps it to exactly 1), not "close to it".
        return plan.Power >= 1f ? rod.castingPower >= 1f : rod.castingPower >= plan.Power - CastAim.PowerPerTick / 2f;
    }

    /// <summary>
    /// The cast to make from where the player stands: the best power for the way they're facing, or for
    /// whichever way reaches the best water. "Best" is bubbles first, then distance from shore (which
    /// improves the fish), then the way they're already facing, then the longer cast. A score of 0 means
    /// no cast lands in water (the power is then full power, as for a normal cast).
    /// </summary>
    private static CastChoice Choose(Farmer who, bool anyDirection)
    {
        int facing = who.FacingDirection;
        GameLocation? location = who.currentLocation;
        if (location is null || !location.canFishHere())
            return new CastChoice(facing, 1f, 0);

        Func<Point, int, bool>? wanted = Only;
        Point splash = location.fishSplashPoint.Value;
        var water = new Dictionary<Point, int>(); // per tile: 0 = can't fish there, else 1 + distance from shore

        // How good the water is where the bobber lands (0 = not water).
        int Score(Vec landing)
        {
            var tile = new Point((int)(landing.X / 64f), (int)(landing.Y / 64f));
            if (!water.TryGetValue(tile, out int score))
            {
                score = location.isTileFishable(tile.X, tile.Y) ? 1 + FishingRod.distanceToLand(tile.X, tile.Y, location) : 0;
                if (score > 0 && wanted is not null && !wanted(tile, score - 1))
                    score = 0;
                water[tile] = score;
            }
            if (score > 0 && splash != Point.Zero && new Rectangle((int)landing.X - 32, (int)landing.Y - 32, 64, 64).Intersects(new Rectangle(splash.X * 64, splash.Y * 64, 64, 64)))
                score += 100; // bubbles: fish bite much sooner there
            return score;
        }

        Point standing = who.StandingPixel;
        var from = new Vec(standing.X, standing.Y);
        int added = CastAim.AddedDistance(who.FishingLevel);
        // In a contest that only counts the fish, the quickest cast is the best one.
        if (ModConfig.ContestQuickCasts)
        {
            return anyDirection
                ? CastAim.QuickestDirection(from, facing, added, Score)
                : CastAim.QuickestPower(from, facing, added, Score);
        }
        return anyDirection
            ? CastAim.BestDirection(from, facing, added, Score)
            : CastAim.BestPower(from, facing, added, Score);
    }

    private static void LogOnce(Exception ex)
    {
        if (loggedError)
            return;
        loggedError = true;
        monitor.Log($"Casting and hooking help failed, so those are yours to do for now.\n{ex}", LogLevel.Error);
    }
}
