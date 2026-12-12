using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Monsters;
using StardewValley.Projectiles;
using StardewValley.Tools;

namespace StardewAssistLab;

/// <summary>
/// Watches a fight from inside the game and counts what happened: every hit the player took (and what the
/// player was doing at that moment), blocks, parries, swings and whether they connected, and kills.
/// </summary>
internal static class Recorder
{
    /// <summary>One hit that got through.</summary>
    public sealed class Hit
    {
        public int Tick;
        public string Source = "";
        public int Damage;
        /// <summary>What the player was doing: free, swinging, blocking, cooldown.</summary>
        public string State = "";
        public int SinceSwing, SinceBlock, Cooldown;
        public int Dx, Dy;
        public float Vx, Vy;
    }

    public static bool Active;
    public static int StartTick;
    public static readonly List<Hit> Hits = new();
    public static int Parries, Blocks, Specials, Swings, SwingsThatHit, FrameChecks, FrameHits, Kills, Spawned, DebuffShots, ShotsSwatted;
    public static long DamageDealt;
    public static int DamageTaken;
    public static readonly Dictionary<string, int> Debuffs = new();

    /// <summary>The shortest and longest a swing and a block held the player (ticks from start to free again).</summary>
    public static int SwingLockMin, SwingLockMax, BlockLockMin, BlockLockMax;
    private static bool wasBusy;
    private static int busySince;
    private static bool busyIsBlock;

    private static int lastSwingTick = -9999, lastBlockTick = -9999;
    private static System.Reflection.MethodInfo? lockMethod;

    /// <summary>The mod's own figure for how long the last swing holds the player.</summary>
    public static int LockSaid;
    private static bool currentSwingHit;
    private static Projectile? collidingShot;
    private static readonly Dictionary<Monster, (int Health, Vector2 Position, Vector2 Velocity)> tracked = new(ReferenceEqualityComparer.Instance);
    private static readonly HashSet<string> buffsBefore = new();
    private static GameLocation? lastLocation;

    /// <summary>The last ticks, as text, for writing out when a hit lands.</summary>
    private static readonly Queue<string> recent = new();
    private const int RecentTicks = 50;
    public static readonly List<string> TraceOut = new();
    public static int TraceBudget;

    /// <summary>How many runs of swings that hit nothing get their lead-up written to the trace.</summary>
    public static int MissTraceBudget;
    public static int LongestMissRun;
    private static int missRun;

    public static string Apply(Harmony harmony)
    {
        var missing = new List<string>();
        void Patch(MethodBase? method, string name, string? prefix = null, string? postfix = null)
        {
            if (method is null)
            {
                missing.Add(name);
                return;
            }
            harmony.Patch(method,
                prefix: prefix is null ? null : new HarmonyMethod(typeof(Recorder), prefix) { priority = Priority.First },
                postfix: postfix is null ? null : new HarmonyMethod(typeof(Recorder), postfix) { priority = Priority.Last });
        }

        Patch(AccessTools.Method(typeof(Farmer), nameof(Farmer.takeDamage), new[] { typeof(int), typeof(bool), typeof(Monster) }), "Farmer.takeDamage", nameof(BeforeTakeDamage), nameof(AfterTakeDamage));
        Patch(AccessTools.Method(typeof(Monster), nameof(Monster.parried)), "Monster.parried", nameof(BeforeParried));
        Patch(AccessTools.Method(typeof(MeleeWeapon), "doAnimateSpecialMove"), "MeleeWeapon.doAnimateSpecialMove", nameof(BeforeSpecialMove));
        Patch(AccessTools.Method(typeof(Farmer), "performBeginUsingTool"), "Farmer.performBeginUsingTool", nameof(BeforeBeginUsingTool));
        Patch(AccessTools.Method(typeof(GameLocation), nameof(GameLocation.damageMonster), new[] { typeof(Rectangle), typeof(int), typeof(int), typeof(bool), typeof(float), typeof(int), typeof(float), typeof(float), typeof(bool), typeof(Farmer), typeof(bool) }),
            "GameLocation.damageMonster", null, nameof(AfterDamageMonster));
        Patch(AccessTools.Method(typeof(BasicProjectile), nameof(BasicProjectile.behaviorOnCollisionWithPlayer)), "BasicProjectile.behaviorOnCollisionWithPlayer", nameof(BeforeShotHitsPlayer), nameof(AfterShotHitsPlayer));
        Patch(AccessTools.Method(typeof(DebuffingProjectile), nameof(DebuffingProjectile.behaviorOnCollisionWithPlayer)), "DebuffingProjectile.behaviorOnCollisionWithPlayer", nameof(BeforeDebuffShotHitsPlayer));
        Patch(AccessTools.Method(typeof(BasicProjectile), nameof(BasicProjectile.behaviorOnCollisionWithOther)), "BasicProjectile.behaviorOnCollisionWithOther", nameof(BeforeShotHitsOther));
        return string.Join(", ", missing);
    }

    public static void Begin(int traceBudget)
    {
        Hits.Clear();
        Debuffs.Clear();
        tracked.Clear();
        recent.Clear();
        buffsBefore.Clear();
        Parries = Blocks = Specials = Swings = SwingsThatHit = FrameChecks = FrameHits = Kills = Spawned = DebuffShots = ShotsSwatted = 0;
        DamageDealt = 0;
        DamageTaken = 0;
        lastSwingTick = lastBlockTick = -9999;
        currentSwingHit = false;
        SwingLockMin = BlockLockMin = int.MaxValue;
        SwingLockMax = BlockLockMax = 0;
        wasBusy = false;
        StartTick = Game1.ticks;
        TraceBudget = traceBudget;
        MissTraceBudget = 0;
        LongestMissRun = 0;
        missRun = 0;
        Active = true;
    }

    public static void End() => Active = false;

    /// <summary>Once a tick, after the game has updated: follow the monsters and note this tick for the trace.</summary>
    public static void Tick(GameLocation location)
    {
        if (!Active)
            return;
        Farmer player = Game1.player;

        // How long each swing and block holds the player.
        bool busy = player.UsingTool || !player.CanMove;
        if (busy && !wasBusy)
        {
            busySince = Math.Max(lastSwingTick, lastBlockTick);
            busyIsBlock = lastBlockTick > lastSwingTick;
        }
        else if (!busy && wasBusy && busySince > 0)
        {
            int held = Game1.ticks + 1 - busySince;
            if (busyIsBlock)
            {
                BlockLockMin = Math.Min(BlockLockMin, held);
                BlockLockMax = Math.Max(BlockLockMax, held);
            }
            else
            {
                SwingLockMin = Math.Min(SwingLockMin, held);
                SwingLockMax = Math.Max(SwingLockMax, held);
            }
        }
        wasBusy = busy;

        // Monsters: damage dealt and kills. (On another floor, the ones left behind weren't killed.)
        if (!ReferenceEquals(location, lastLocation))
        {
            tracked.Clear();
            lastLocation = location;
        }
        var alive = new HashSet<Monster>(ReferenceEqualityComparer.Instance);
        foreach (NPC npc in location.characters)
        {
            if (npc is not Monster m)
                continue;
            alive.Add(m);
            if (tracked.TryGetValue(m, out var was))
            {
                if (m.Health < was.Health)
                    DamageDealt += was.Health - Math.Max(0, m.Health);
                tracked[m] = (m.Health, m.Position, m.Position - was.Position);
            }
            else
                tracked[m] = (m.Health, m.Position, Vector2.Zero);
        }
        foreach (Monster gone in tracked.Keys.Where(k => !alive.Contains(k)).ToList())
        {
            Kills++;
            if (tracked[gone].Health > 0)
                DamageDealt += tracked[gone].Health;
            tracked.Remove(gone);
        }

        // Debuffs picked up this tick.
        foreach (string id in player.buffs.AppliedBuffIds)
        {
            if (buffsBefore.Add(id))
                Debuffs[id] = Debuffs.GetValueOrDefault(id) + 1;
        }
        buffsBefore.RemoveWhere(id => !player.buffs.IsApplied(id));

        recent.Enqueue(Describe(player, location));
        while (recent.Count > RecentTicks)
            recent.Dequeue();
    }

    private static string Describe(Farmer player, GameLocation location)
    {
        var sb = new StringBuilder();
        Rectangle me = player.GetBoundingBox();
        MeleeWeapon? weapon = player.CurrentTool as MeleeWeapon;
        sb.Append(CultureInfo.InvariantCulture, $"t{Game1.ticks - StartTick,5} me({me.X},{me.Y}) f{player.FacingDirection}");
        sb.Append(player.UsingTool ? (weapon?.isOnSpecial == true ? " BLOCK" : " SWING") : " free ");
        sb.Append(CultureInfo.InvariantCulture, $" fr{player.FarmerSprite.currentAnimationIndex} cd{MeleeWeapon.defenseCooldown,4} {(player.temporarilyInvincible ? "INV" : "   ")}");
        foreach (NPC npc in location.characters)
        {
            if (npc is not Monster m)
                continue;
            Rectangle b = m.GetBoundingBox();
            if (Math.Abs(b.Center.X - me.Center.X) > 420 || Math.Abs(b.Center.Y - me.Center.Y) > 420)
                continue;
            tracked.TryGetValue(m, out var t);
            string extra = m switch
            {
                Ghost g => $" st{g.currentState.Value}",
                _ => "",
            };
            sb.Append(CultureInfo.InvariantCulture, $" | {m.Name} [{b.X - me.X},{b.Y - me.Y} {b.Width}x{b.Height}] v({t.Velocity.X:0.#},{t.Velocity.Y:0.#}) hp{m.Health}{(m.isInvincible() ? " inv" + m.invincibleCountdown : "")}{extra}");
        }
        foreach (Projectile p in location.projectiles)
        {
            Rectangle b = p.getBoundingBox();
            if (Math.Abs(b.Center.X - me.Center.X) > 420 || Math.Abs(b.Center.Y - me.Center.Y) > 420)
                continue;
            sb.Append(CultureInfo.InvariantCulture, $" | *{p.GetType().Name}{(p.damagesMonsters.Value ? "(mine)" : "")} [{b.X - me.X},{b.Y - me.Y} {b.Width}x{b.Height}] v({p.xVelocity.Value:0.#},{p.yVelocity.Value:0.#})");
        }
        return sb.ToString();
    }

    /*********
    ** Patches
    *********/
    private static void BeforeTakeDamage(Farmer __instance, Monster damager, out (int Health, string State, int Cooldown) __state)
    {
        __state = default;
        if (!Active || !__instance.IsLocalPlayer)
            return;
        MeleeWeapon? weapon = __instance.CurrentTool as MeleeWeapon;
        string state =
            __instance.temporarilyInvincible ? "invincible"
            : weapon?.isOnSpecial == true ? "blocking"
            : __instance.UsingTool ? "swinging"
            : !__instance.CanMove ? "locked"
            : weapon is { } w && w.type.Value == MeleeWeapon.defenseSword && MeleeWeapon.defenseCooldown > 0 ? "cooldown"
            : "free";
        __state = (__instance.health, state, MeleeWeapon.defenseCooldown);
    }

    private static void AfterTakeDamage(Farmer __instance, Monster damager, (int Health, string State, int Cooldown) __state)
    {
        // On a farmhand's game the test save's no-death switch isn't there: hold health at 1 the same way,
        // so a death is counted rather than played out.
        if (LabEntry.Joined && __instance.IsLocalPlayer && __instance.health < 1)
            __instance.health = 1;
        if (!Active || !__instance.IsLocalPlayer || __state.State is null)
            return;
        int lost = __state.Health - __instance.health;
        if (lost <= 0)
            return;

        DamageTaken += lost;
        int tick = Game1.ticks - StartTick;
        var hit = new Hit
        {
            Tick = tick,
            Damage = lost,
            State = __state.State,
            Cooldown = __state.Cooldown,
            SinceSwing = Game1.ticks - lastSwingTick,
            SinceBlock = Game1.ticks - lastBlockTick,
        };
        Rectangle me = __instance.GetBoundingBox();
        if (damager is not null)
        {
            hit.Source = damager.Name;
            Rectangle b = damager.GetBoundingBox();
            hit.Dx = b.Center.X - me.Center.X;
            hit.Dy = b.Center.Y - me.Center.Y;
            if (tracked.TryGetValue(damager, out var t))
            {
                hit.Vx = t.Velocity.X;
                hit.Vy = t.Velocity.Y;
            }
        }
        else if (collidingShot is not null)
        {
            string from = collidingShot.theOneWhoFiredMe.Get(__instance.currentLocation) is Monster shooter ? shooter.Name : "?";
            hit.Source = $"shot:{from}";
            hit.Vx = collidingShot.xVelocity.Value;
            hit.Vy = collidingShot.yVelocity.Value;
        }
        else
            hit.Source = "other";
        Hits.Add(hit);

        if (TraceBudget > 0)
        {
            TraceBudget--;
            TraceOut.Add($"--- hit at t{tick}: {hit.Source} for {lost}, player was {hit.State} (since swing {hit.SinceSwing}, since block {hit.SinceBlock}, cooldown {hit.Cooldown})");
            TraceOut.AddRange(recent);
            TraceOut.Add("    now: " + Describe(__instance, __instance.currentLocation));
        }
    }

    private static void BeforeParried()
    {
        if (Active)
            Parries++;
    }

    private static void BeforeSpecialMove(MeleeWeapon __instance)
    {
        if (!Active || __instance.lastUser is not { IsLocalPlayer: true })
            return;
        if (__instance.type.Value == MeleeWeapon.defenseSword)
        {
            Blocks++;
            lastBlockTick = Game1.ticks;
        }
        else
            Specials++;
    }

    private static void BeforeBeginUsingTool(Farmer __instance)
    {
        if (!Active || !__instance.IsLocalPlayer || __instance.CurrentTool is not MeleeWeapon)
            return;
        // A run of swings that hit nothing is worth a look.
        if (Swings > 0 && !currentSwingHit)
        {
            missRun++;
            LongestMissRun = Math.Max(LongestMissRun, missRun);
            if (missRun == 5 && MissTraceBudget > 0)
            {
                MissTraceBudget--;
                TraceOut.Add($"--- five swings in a row hit nothing, at t{Game1.ticks - StartTick}");
                TraceOut.AddRange(recent);
            }
        }
        else
            missRun = 0;
        Swings++;
        lastSwingTick = Game1.ticks;
        // What the mod thinks this swing's length is, to compare with what it turns out to be.
        lockMethod ??= AccessTools.Method(AccessTools.TypeByName("StardewAssist.Combat.CombatAssist"), "SwingLock");
        if (lockMethod is not null && Game1.player.CurrentTool is StardewValley.Tools.MeleeWeapon weapon)
            LockSaid = (int)lockMethod.Invoke(null, new object[] { Game1.player, weapon })!;
        currentSwingHit = false;
    }

    private static void AfterDamageMonster(bool isBomb, Farmer who, bool __result)
    {
        if (!Active || isBomb || who is not { IsLocalPlayer: true })
            return;
        FrameChecks++;
        if (!__result)
            return;
        FrameHits++;
        if (!currentSwingHit)
        {
            currentSwingHit = true;
            SwingsThatHit++;
        }
    }

    private static void BeforeShotHitsPlayer(BasicProjectile __instance) => collidingShot = __instance;

    private static void AfterShotHitsPlayer() => collidingShot = null;

    private static void BeforeDebuffShotHitsPlayer()
    {
        if (Active)
            DebuffShots++;
    }

    private static void BeforeShotHitsOther(BasicProjectile __instance)
    {
        // A hostile shot that ends without reaching the player. Swings are the usual reason next to the player.
        if (Active && !__instance.damagesMonsters.Value && Game1.player.UsingTool)
            ShotsSwatted++;
    }
}
