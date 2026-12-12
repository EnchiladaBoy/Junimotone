using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewAssist.Core;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Enchantments;
using StardewValley.Monsters;
using StardewValley.Projectiles;
using StardewValley.Tools;

namespace StardewAssist.Combat;

/// <summary>
/// Combat assist: auto-block, auto-attack (monsters and incoming shots), and aim help for swings and the
/// slingshot. Every action goes through the same game calls your own input would (a block is the right-click
/// special move, a swing is the left-click attack), so damage, cooldowns, sounds and multiplayer sync all
/// behave normally. When to block and swing is decided in <see cref="Tactics"/>.
/// </summary>
internal sealed class CombatAssist
{
    /// <summary>How far ahead of the slingshot the aim point is placed (400 px = fully drawn).</summary>
    private const float SlingshotAimDistance = 400f;

    /// <summary>The game's time step in milliseconds.</summary>
    private const double TickMs = 16.6667;

    /// <summary>What the assist keeps for each local player (split-screen has one per screen).</summary>
    private sealed class Screen
    {
        public readonly MonsterTracker Tracker = new();
        public readonly StrikeLog Strikes = new();
        public GameLocation? Location;
    }

    private readonly Func<ModConfig> getConfig;
    private readonly IMonitor monitor;
    private readonly PerScreen<Screen> screens = new(() => new Screen());
    private readonly Dictionary<(string, int, int, int, int), Rectangle[][]> swingAreaCache = new();
    private readonly int[] frameTicks = SwingMath.FrameTicks(exhausted: false);
    private readonly int[] tiredFrameTicks = SwingMath.FrameTicks(exhausted: true);
    private readonly SwingFrame[][] swordFrames = { new SwingFrame[6], new SwingFrame[6], new SwingFrame[6], new SwingFrame[6] };
    private readonly SwingFrame[][] daggerFrames = { new SwingFrame[1], new SwingFrame[1], new SwingFrame[1], new SwingFrame[1] };
    private static readonly SwingFrame[][] NoFrames = { Array.Empty<SwingFrame>(), Array.Empty<SwingFrame>(), Array.Empty<SwingFrame>(), Array.Empty<SwingFrame>() };

    /// <summary>The fight as it stands this tick, and the monsters behind <see cref="Scene.Foes"/> (same order).</summary>
    private readonly Scene scene = new();
    private readonly List<Monster> sceneMonsters = new();
    private readonly List<Box[]> pathPool = new();
    private readonly List<Target> targets = new();
    private readonly Func<int, int, bool> blocksDamage;
    private GameLocation? damageLineLocation;
    private bool swingingForYou;
    private bool loggedError;

    /// <summary>The active instance, for the Harmony patches.</summary>
    public static CombatAssist? Instance { get; private set; }

    public CombatAssist(Func<ModConfig> getConfig, IMonitor monitor)
    {
        this.getConfig = getConfig;
        this.monitor = monitor;
        blocksDamage = BlocksDamage;
        Instance = this;
    }

    public void Register(IModEvents events)
    {
        events.GameLoop.UpdateTicking += OnUpdateTicking;
        events.GameLoop.UpdateTicked += OnUpdateTicked;
    }

    /// <summary>After the game moves everything: record positions for predictions.</summary>
    private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        if (!Context.IsWorldReady || !getConfig().CombatRunning)
            return;
        Guard(() =>
        {
            Screen screen = Sync(Game1.currentLocation);
            screen.Tracker.Update(Game1.player, Game1.currentLocation);
        });
    }

    /// <summary>Before the game updates: swing if a swing is sure to land and won't leave you open.</summary>
    private void OnUpdateTicking(object? sender, UpdateTickingEventArgs e)
    {
        try
        {
            ModConfig config = getConfig();
            if (!config.AttacksForYou || !Context.IsPlayerFree)
                return;

            Farmer player = Game1.player;
            GameLocation location = Game1.currentLocation;
            if (player.CurrentTool is not MeleeWeapon weapon || weapon.isScythe() || !InCombatArea(location) || !CanSwing(player))
                return;

            Screen screen = Sync(location);
            int tick = Game1.ticks;
            screen.Strikes.Update(tick);
            BuildScene(screen, player, weapon, location, config, tick, withSwing: true);
            Choice choice = Tactics.WhenFree(scene);
            if (choice.Act == Act.Swing)
                Swing(screen, player, choice, tick);
        }
        catch (Exception ex)
        {
            LogOnce(ex);
        }
    }

    /// <summary>
    /// Called by the patch as the game is about to hurt the local player. If the hit comes from a monster's
    /// touch, this is the moment to block: the block starts on the very tick it's needed, so the game's own
    /// check right after this sees it and turns the hit into a parry. With no block ready, a swing that
    /// hits the monster at once does the same job, because a monster that has just been hit can't hurt.
    /// </summary>
    public void OnAboutToBeHit(Farmer who, bool overrideParry, Monster? damager)
    {
        // Only body hits can be parried; shots, bombs and the like come with no monster or with the parry ruled out.
        if (damager is null || overrideParry || !ReferenceEquals(who, Game1.player))
            return;
        ModConfig config = getConfig();
        if (!config.BlocksForYou && !config.AttacksForYou)
            return;

        try
        {
            // The hit won't land anyway: the monster is flashing, you are, or a ring makes slimes harmless.
            if (!Context.IsPlayerFree || damager.isInvincible() || !who.CanBeDamaged() || who.FarmerSprite.isPassingOut())
                return;
            if (damager is GreenSlime or BigSlime && who.isWearingRing("520"))
                return;
            if (who.CurrentTool is not MeleeWeapon weapon || weapon.isScythe() || weapon.isOnSpecial || !InCombatArea(who.currentLocation))
                return;
            // Only when you could have pressed the button yourself.
            if (!who.CanMove || who.UsingTool || who.canOnlyWalk || who.onBridge.Value || Game1.fadeToBlack)
                return;

            GameLocation location = who.currentLocation;
            Screen screen = Sync(location);
            int tick = Game1.ticks;
            bool canSwing = config.AttacksForYou && CanSwing(who);
            BuildScene(screen, who, weapon, location, config, tick, withSwing: canSwing, reactive: true);

            int toucher = sceneMonsters.IndexOf(damager);
            if (toucher < 0)
            {
                // Not on the list (it shouldn't happen: it's alive and touching you). A block needs no more than that.
                if (scene.BlockReady)
                    weapon.animateSpecialMove(who);
                return;
            }

            Choice choice = Tactics.OnContact(scene, toucher);
            if (choice.Act == Act.Block)
                weapon.animateSpecialMove(who);
            else if (choice.Act == Act.Swing)
                Swing(screen, who, choice, tick);
        }
        catch (Exception ex)
        {
            LogOnce(ex);
        }
    }

    /// <summary>Called by the patch just before the local player starts a tool swing (click, button, or auto-attack).</summary>
    public void OnBeginUsingTool(Farmer who)
    {
        ModConfig config = getConfig();
        if (swingingForYou || !config.AimsSwingsForYou || !ReferenceEquals(who, Game1.player))
            return;
        if (who.CurrentTool is not MeleeWeapon weapon || weapon.isScythe() || weapon.isOnSpecial || !InCombatArea(who.currentLocation))
            return;

        Guard(() =>
        {
            Screen screen = Sync(who.currentLocation);
            BuildScene(screen, who, weapon, who.currentLocation, config, Game1.ticks, withSwing: true);
            Choice choice = Tactics.Aim(scene);
            if (choice.Act == Act.Swing)
            {
                who.FacingDirection = choice.Direction;
                Vec target = choice.Target >= 0 ? scene.Foes[choice.Target].Box.Center : scene.Player.Center;
                who.lastClick = new Vector2(target.X, target.Y);
            }
        });
    }

    /// <summary>Called by the patch each time the slingshot works out where it's aimed.</summary>
    public void OnSlingshotAimUpdated(Slingshot slingshot)
    {
        ModConfig config = getConfig();
        Farmer? who = slingshot.lastUser;
        if (!config.AimsSlingshotForYou || who is null || !ReferenceEquals(who, Game1.player) || !InCombatArea(who.currentLocation))
            return;

        Guard(() =>
        {
            // Slingshot shots aren't stopped by what's in between, so every monster that can be hurt counts.
            Screen screen = Sync(who.currentLocation);
            targets.Clear();
            foreach (NPC npc in who.currentLocation.characters)
            {
                if (npc is Monster monster && IsTargetable(monster))
                    targets.Add(new Target(MonsterTracker.ToBox(monster.GetBoundingBox()), screen.Tracker.VelocityOf(monster)));
            }
            if (targets.Count == 0)
                return;

            // Default firing shoots toward the aim point. Legacy firing shoots away from it (pull back to
            // aim), and measures the aim point 40 px higher.
            bool legacy = Game1.options.useLegacySlingshotFiring;
            Vector2 shootOrigin = slingshot.GetShootOrigin(who);
            Vec origin = new(shootOrigin.X, shootOrigin.Y);
            Vec raw = new(slingshot.aimPos.X, slingshot.aimPos.Y);
            Vec heightOffset = new(0f, 40f);
            Vec playerAim = legacy ? origin - (raw - heightOffset) : raw - origin;

            int index = CombatMath.PickAimTarget(origin, playerAim, targets, config.SlingshotRange * 64f, config.SlingshotLockAngle);
            if (index < 0)
                return;

            // Shots fly at (15 + 4 or 5) px per tick, scaled by weapon speed buffs.
            float shotSpeed = 19.5f * (1f + who.buffs.WeaponSpeedMultiplier);
            Vec hit = CombatMath.Intercept(origin, targets[index].Box.Center, targets[index].Velocity, shotSpeed, out _);
            Vec direction = (hit - origin).Normalized();
            if (direction == default)
                return;

            Vec point = legacy
                ? origin - direction * SlingshotAimDistance + heightOffset
                : origin + direction * SlingshotAimDistance;
            slingshot.aimPos.X = (int)MathF.Round(point.X);
            slingshot.aimPos.Y = (int)MathF.Round(point.Y);
        });
    }

    /// <summary>Whether the game would let you start a swing right now.</summary>
    private static bool CanSwing(Farmer player) =>
        player.CanMove && !player.UsingTool && !player.canOnlyWalk && !player.isRidingHorse() && !player.swimming.Value
        && !player.onBridge.Value && !player.isEating && !player.IsSitting() && !Game1.eventUp && !Game1.fadeToBlack;

    /// <summary>Whether the game would let you start a block right now (swords only; it has a cooldown).</summary>
    private static bool BlockReady(MeleeWeapon weapon) =>
        weapon.type.Value == MeleeWeapon.defenseSword && MeleeWeapon.defenseCooldown <= 0 && !weapon.isOnSpecial;

    /// <summary>Start a swing the way a click does, facing the chosen way.</summary>
    private void Swing(Screen screen, Farmer player, Choice choice, int tick)
    {
        Vec target = choice.Target >= 0 ? scene.Foes[choice.Target].Box.Center : scene.Player.Center;
        player.FacingDirection = choice.Direction;
        player.lastClick = new Vector2(target.X, target.Y);

        // Remember who this swing should reach, to notice monsters that swings don't hurt.
        IReadOnlyList<SwingFrame> frames = scene.Frames[choice.Direction];
        for (int i = 0; i < scene.Foes.Count; i++)
        {
            Foe foe = scene.Foes[i];
            if (!foe.CanBeHit || !foe.WorthHitting)
                continue;
            var asTarget = new Target(foe.Box, foe.Velocity);
            if (SwingMath.FirstSureHit(frames, in asTarget, Math.Max(0, foe.HarmlessFor)) >= 0)
                screen.Strikes.SwungAt(sceneMonsters[i], tick);
        }

        if (Mining.MinePilot.Log is { } log)
        {
            var text = new System.Text.StringBuilder($"  assist swing dir {choice.Direction} target {choice.Target} lock {scene.SwingLock} blockReady {scene.BlockReady} frames");
            foreach (SwingFrame frame in frames)
                text.Append($" t{frame.Tick}[{frame.Area.X - scene.Player.X:0},{frame.Area.Y - scene.Player.Y:0} {frame.Area.W:0}x{frame.Area.H:0}]");
            for (int i = 0; i < scene.Foes.Count; i++)
            {
                Foe foe = scene.Foes[i];
                text.Append($" | foe{i} {sceneMonsters[i].Name} [{foe.Box.X - scene.Player.X:0},{foe.Box.Y - scene.Player.Y:0} {foe.Box.W:0}x{foe.Box.H:0}] v({foe.Velocity.X:0.#},{foe.Velocity.Y:0.#}) hurts {foe.Hurts} canBeHit {foe.CanBeHit} worth {foe.WorthHitting} path {foe.Path} drift {foe.Drift} harmless {foe.HarmlessFor}");
            }
            log(text.ToString());
        }

        swingingForYou = true;
        try
        {
            player.BeginUsingTool();
        }
        finally
        {
            swingingForYou = false;
        }
    }

    /// <summary>Describe the fight as it stands for <see cref="Tactics"/>: the player, the swing, the monsters and the shots.</summary>
    /// <param name="withSwing">Whether a swing is an option (if not, the scene has no swing to offer).</param>
    /// <param name="reactive">
    /// The swing would start on a touch, in the middle of the player's update rather than before it. Its
    /// first check still comes at once, but the rest of it runs a tick later.
    /// </param>
    private void BuildScene(Screen screen, Farmer player, MeleeWeapon weapon, GameLocation location, ModConfig config, int tick, bool withSwing, bool reactive = false)
    {
        scene.Player = MonsterTracker.ToBox(player.GetBoundingBox());
        scene.Facing = player.FacingDirection;
        scene.BlockReady = config.BlocksForYou && BlockReady(weapon);
        scene.BlockReadyIn = config.BlocksForYou && weapon.type.Value == MeleeWeapon.defenseSword
            ? Math.Max(1, (MeleeWeapon.defenseCooldown + Foresight.TimerStep - 1) / Foresight.TimerStep)
            : int.MaxValue;
        scene.SwatShots = config.SwatsForYou;
        scene.Frames = withSwing ? FillSwingFrames(player, weapon, reactive) : NoFrames;
        scene.SwingLock = SwingLock(player, weapon) + (reactive ? 1 : 0);
        scene.HitStun = weapon.type.Value == MeleeWeapon.dagger ? 10 : 15;

        // How long the player still flashes from the last hit: nothing can hurt them until it ends.
        scene.SafeFor = player.temporarilyInvincible
            ? Math.Max(0, (player.currentTemporaryInvincibilityDuration - player.temporaryInvincibilityTimer) / Foresight.TimerStep)
            : 0;

        scene.Foes.Clear();
        scene.Shots.Clear();
        scene.Paths.Clear();
        sceneMonsters.Clear();
        MonsterTracker t = screen.Tracker;
        bool slimesHarmless = player.isWearingRing("520");
        foreach (NPC npc in location.characters)
        {
            if (npc is not Monster monster || monster.Health <= 0 || monster.IsInvisible)
                continue;

            Vec lastMove = t.VelocityOf(monster);
            Box[] path = BorrowPath(scene.Paths.Count);
            for (int other = 0; other < altPaths.Length; other++)
                altPaths[other] = BorrowPath(scene.Paths.Count + 1 + other);
            Outlook outlook = Foresight.Predict(monster, player, lastMove, path, altPaths);
            // It carries the speed of a slide but hasn't moved for a few ticks: a rock or a wall is in its
            // way (in the mines that's common). It stays put until it gets free. Not when it's the player it
            // is pressed against: that one is hitting, and the slide says so.
            if (outlook.Slides && t.HeldFor(monster) >= BlockedTicks && !PressedAgainst(monster, player))
            {
                Foresight.Stay(path, monster.GetBoundingBox());
                outlook.Alts = 0;
            }
            // Something a weapon can't hurt right now (a crab in its shell, an armoured bug, a spiker) that's
            // all but standing still: it stays where it is. Swinging at it "in case it comes" only pins the
            // player to the spot.
            if (!outlook.Known && t.IsIdle(monster) && CannotBeHurt(monster, weapon))
            {
                Foresight.Stay(path, monster.GetBoundingBox());
                outlook.Known = true;
                outlook.Alts = 0;
            }
            int pathIndex = -1, altIndex = -1;
            if (outlook.Known)
            {
                pathIndex = scene.Paths.Count;
                scene.Paths.Add(path);
                if (outlook.Alts > 0)
                {
                    altIndex = scene.Paths.Count;
                    for (int other = 0; other < outlook.Alts; other++)
                        scene.Paths.Add(altPaths[other]);
                }
            }

            // A monster flashing from a hit can't be hit or hurt until the flash ends (the game counts it
            // down 16 ms a tick). One that's untouchable for another reason is out of the fight for now.
            int harmlessFor = 0;
            if (monster.invincibleCountdown > 0)
                harmlessFor = (monster.invincibleCountdown + Foresight.TimerStep - 1) / Foresight.TimerStep;
            else if (outlook.HarmlessFor >= 0)
                harmlessFor = outlook.HarmlessFor;
            else if (monster.isInvincible())
                harmlessFor = Tactics.Horizon;

            bool hurts = monster.DamageToFarmer > 0 && !(slimesHarmless && monster is GreenSlime or BigSlime);
            bool canBeHit = HasDamageLine(player, monster, location);
            bool worthHitting = !CannotBeHurt(monster, weapon) && !screen.Strikes.IsResting(monster, tick);
            int index = scene.Foes.Count;
            // The hitbox sits on whole pixels but the monster doesn't: keep the part of a pixel it's
            // past that, or its arrival can be a tick out. With no known path it may also speed up or turn in.
            Vector2 at = monster.Position;
            var fraction = new Vec(at.X - MathF.Floor(at.X), at.Y - MathF.Floor(at.Y));
            float drift = pathIndex >= 0 ? 0f : monster.isGlider.Value ? GliderDrift : WalkerDrift;
            scene.Foes.Add(new Foe(MonsterTracker.ToBox(monster.GetBoundingBox()), lastMove, hurts, canBeHit, harmlessFor, worthHitting,
                pathIndex, outlook.SurpriseFrom, outlook.KnownFor, drift, altIndex, Math.Max(1, outlook.Alts), fraction, DiesToAHit(monster, weapon)));
            sceneMonsters.Add(monster);
            if (outlook.Fires)
                scene.Shots.Add(outlook.Shot with { Source = index });
        }

        foreach (Projectile shot in location.projectiles)
        {
            if (!IsHostile(shot))
                continue;
            Rectangle box = shot.getBoundingBox();
            float grow = shot.boundingBoxWidth.Value * shot.scaleGrow.Value;
            int reach = int.MaxValue;
            float speed = MathF.Sqrt(shot.xVelocity.Value * shot.xVelocity.Value + shot.yVelocity.Value * shot.yVelocity.Value);
            if (shot.maxTravelDistance.Value >= 0 && speed > 0.01f)
                reach = Math.Max(0, (int)Math.Ceiling((shot.maxTravelDistance.Value - shot.travelDistance) / speed));
            scene.Shots.Add(new Shot(MonsterTracker.ToBox(box), new Vec(shot.xVelocity.Value, shot.yVelocity.Value), CanSwat(shot), grow, Reach: reach));
        }
    }

    /// <summary>Whether this weapon's weakest hit is sure to kill a monster (no dodge, no shell, nothing left behind).</summary>
    private static bool DiesToAHit(Monster monster, MeleeWeapon weapon) =>
        monster.missChance.Value <= 0 && monster is not (BigSlime or Mummy or RockCrab or Bug)
        && weapon.minDamage.Value - monster.resilience.Value >= monster.Health;

    private readonly Box[][] altPaths = new Box[2][];

    /// <summary>
    /// How far forward (pixels) a sword or club swing has carried the player by each of its six hit checks.
    /// The game gives the farmer a push of half a pixel a tick from the second check on, which fades
    /// (<c>Farmer.showSwordSwipe</c>); these are the figures measured in play.
    /// </summary>
    private static readonly int[] SwingCarry = { 0, 0, 2, 3, 3, 3 };

    /// <summary>How far a flying monster may stray from a straight line toward you, in pixels per tick: they speed up as they close in.</summary>
    private const float GliderDrift = 0.75f;

    /// <summary>The same for one on foot.</summary>
    private const float WalkerDrift = 0.5f;

    /// <summary>A monster that should be sliding but hasn't moved for this many ticks is up against something.</summary>
    private const int BlockedTicks = 3;

    /// <summary>How near (pixels) a held-up monster's hitbox must be to the player's for the player to be what holds it up.</summary>
    private const int PressedMargin = 24;

    /// <summary>Whether a monster that isn't moving is stopped by the player rather than by a rock or a wall.</summary>
    private static bool PressedAgainst(Monster monster, Farmer player)
    {
        Rectangle box = monster.GetBoundingBox();
        box.Inflate(PressedMargin, PressedMargin);
        return box.Intersects(player.GetBoundingBox());
    }

    /// <summary>A scratch path for the scene being built (reused from tick to tick).</summary>
    private Box[] BorrowPath(int index)
    {
        while (pathPool.Count <= index)
            pathPool.Add(new Box[Tactics.Horizon + 1]);
        return pathPool[index];
    }

    /// <summary>
    /// How many ticks a swing started now would hold you, from the game's animation timings: a sword or club
    /// swing is five short frames and a last one whose length depends on the weapon's speed; a dagger stab is
    /// two frames of the same length.
    /// </summary>
    private static int SwingLock(Farmer player, MeleeWeapon weapon)
    {
        float swipe = (400 - weapon.speed.Value * 40) - player.addedSpeed * 40f;
        swipe *= 1f - player.buffs.WeaponSpeedMultiplier;
        bool tired = player.Stamina <= 0f;
        if (weapon.type.Value == MeleeWeapon.dagger)
        {
            int frameMs = (short)(swipe / 4f) * (tired ? 2 : 1);
            int perFrame = (int)Math.Floor(Math.Max(0, frameMs) / TickMs) + 1;
            return perFrame * 2 + 1;
        }
        float interval = swipe / (weapon.type.Value == MeleeWeapon.club ? 5f : 8f) * 1.3f;
        return SwingMath.LockTicks((short)interval * 2, tired);
    }

    /// <summary>
    /// When and where each direction's swing checks for hits right now. The areas come from the game's own
    /// <see cref="MeleeWeapon.getAreaOfEffect"/> for each frame of the swing (cached per weapon, relative to
    /// the player). Daggers stab once, as the swing starts.
    /// </summary>
    private SwingFrame[][] FillSwingFrames(Farmer player, MeleeWeapon weapon, bool reactive)
    {
        bool dagger = weapon.type.Value == MeleeWeapon.dagger;
        int frameCount = dagger ? 1 : 6;
        Rectangle bb = player.GetBoundingBox();
        var key = (weapon.QualifiedItemId, weapon.type.Value, weapon.addedAreaOfEffect.Value, bb.Width, bb.Height);
        if (!swingAreaCache.TryGetValue(key, out Rectangle[][]? relative))
        {
            relative = new Rectangle[4][];
            for (int dir = 0; dir < 4; dir++)
            {
                Vector2 tool = ToolLocation(bb, dir);
                relative[dir] = new Rectangle[frameCount];
                for (int frame = 0; frame < frameCount; frame++)
                {
                    Vector2 tile1 = Vector2.Zero, tile2 = Vector2.Zero;
                    Rectangle area = weapon.getAreaOfEffect((int)tool.X, (int)tool.Y, dir, ref tile1, ref tile2, bb, frame);
                    area.Offset(-bb.X, -bb.Y);
                    relative[dir][frame] = area;
                }
            }
            swingAreaCache[key] = relative;
        }

        SwingFrame[][] frames = dagger ? daggerFrames : swordFrames;
        int[] ticks = player.Stamina <= 0f ? tiredFrameTicks : frameTicks;
        for (int dir = 0; dir < 4; dir++)
        {
            for (int frame = 0; frame < frameCount; frame++)
            {
                Rectangle r = relative[dir][frame];
                int at = ticks[frame] + (reactive && ticks[frame] > 0 ? 1 : 0);
                // A sword or club swing carries the player forward as it goes, and its hit areas with them.
                int carried = dagger ? 0 : SwingCarry[frame];
                int dx = dir == 1 ? carried : dir == 3 ? -carried : 0;
                int dy = dir == 2 ? carried : dir == 0 ? -carried : 0;
                frames[dir][frame] = new SwingFrame(at, new Box(r.X + bb.X + dx, r.Y + bb.Y + dy, r.Width, r.Height));
            }
        }
        return frames;
    }

    /// <summary>Where a swing is centred for each direction (<c>Character.GetToolLocation</c> when ignoring the cursor).</summary>
    private static Vector2 ToolLocation(Rectangle bb, int dir) => dir switch
    {
        0 => new Vector2(bb.X + bb.Width / 2, bb.Y - 48),
        1 => new Vector2(bb.X + bb.Width + 48, bb.Y + bb.Height / 2),
        2 => new Vector2(bb.X + bb.Width / 2, bb.Y + bb.Height + 48),
        _ => new Vector2(bb.X - 48, bb.Y + bb.Height / 2),
    };

    /// <summary>Monsters worth attacking or blocking: alive, visible, and able to take damage right now.</summary>
    private static bool IsTargetable(Monster monster) => monster.Health > 0 && !monster.IsInvisible && !monster.isInvincible();

    /// <summary>
    /// Monsters this weapon can't hurt at the moment, by the game's own rules: a mummy that's down (only
    /// bombs finish it), an armoured bug without the Bug Killer enchantment, a rock crab tucked into its shell.
    /// </summary>
    internal static bool CannotBeHurt(Monster monster, MeleeWeapon weapon) => monster switch
    {
        Mummy mummy => mummy.reviveTimer.Value > 0,
        Bug bug => bug.isArmoredBug.Value && !weapon.hasEnchantmentOfType<BugKillerEnchantment>(),
        RockCrab crab => InShell(crab),
        Spiker => true,   // nothing hurts a spiker
        _ => false,
    };

    /// <summary>A rock crab shrugs off hits on every fourth frame of its animation, which includes sitting still as a rock.</summary>
    internal static bool InShell(RockCrab crab) => !crab.shellGone.Value && crab.Sprite is not null && crab.Sprite.currentFrame % 4 == 0;

    /// <summary>
    /// Shots that damage the player (not the player's own). Curses and the like, which only weaken you,
    /// aren't counted: a swing can't stop them and they don't hurt.
    /// </summary>
    private static bool IsHostile(Projectile shot) =>
        shot is BasicProjectile basic && basic.damageToFarmer.Value > 0 && !shot.damagesMonsters.Value && !shot.ignoreCharacterCollisions.Value && !shot.destroyMe;

    /// <summary>Shots a swing destroys.</summary>
    private static bool CanSwat(Projectile shot) => !shot.ignoreMeleeAttacks.Value && !shot.ignoreObjectCollisions.Value;

    /// <summary>The game's rule that walls and solid objects between you and a walking monster stop melee hits.</summary>
    private bool HasDamageLine(Farmer player, Monster monster, GameLocation location)
    {
        if (monster.isGlider.Value || monster.ignoreDamageLOS.Value)
            return true;
        damageLineLocation = location;
        Point from = player.TilePoint;
        Point to = monster.TilePoint;
        return SwingMath.HasDamageLine(from.X, from.Y, to.X, to.Y, blocksDamage);
    }

    private bool BlocksDamage(int x, int y)
    {
        GameLocation? location = damageLineLocation;
        if (location is null)
            return false;
        return (location.objects.TryGetValue(new Vector2(x, y), out StardewValley.Object? obj) && !obj.isPassable()) || location.BlocksDamageLOS(x, y);
    }

    /// <summary>Never fight in the slime hutch: those are your farm's slimes.</summary>
    private static bool InCombatArea(GameLocation? location) => location is not null and not SlimeHutch;

    /// <summary>This screen's state, cleared of anything about the last map if the player has changed location.</summary>
    private Screen Sync(GameLocation? location)
    {
        Screen screen = screens.Value;
        if (!ReferenceEquals(screen.Location, location))
        {
            screen.Location = location;
            screen.Strikes.Clear();
        }
        return screen;
    }

    private void Guard(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            LogOnce(ex);
        }
    }

    private void LogOnce(Exception ex)
    {
        if (loggedError)
            return;
        loggedError = true;
        monitor.Log($"The combat assist hit an error and skipped an action. It keeps running, but please report this.\n{ex}", LogLevel.Error);
    }
}
