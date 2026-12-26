using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Newtonsoft.Json;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Monsters;
using StardewValley.Tools;

namespace JunimotoneLab;

/// <summary>
/// Runs Junimotone through a list of fights in the real game, hands off: it makes a test save, and for
/// each scenario puts the player in the test meadow with a weapon, keeps a set number of monsters on them,
/// optionally walks the player around, and writes down every hit taken. Nothing here helps the player
/// fight; blocking and attacking are entirely the mod under test.
/// </summary>
internal sealed partial class LabEntry : Mod
{
    private enum Phase { Off, Title, Joining, Loading, Reloading, Between, Travelling, Running, Finished }

    /// <summary>This game joined someone else's farm: it's a farmhand, and the world belongs to the host.</summary>
    internal static bool Joined;

    private Plan plan = new();
    /// <summary>How long getting to where a scenario takes place may last before it's given up (ticks).</summary>
    private const int TravelLimit = 20000;

    private Phase phase = Phase.Off;
    private int scenarioIndex = -1;
    private Scenario scenario = new();
    private int waitUntil;
    private int scenarioStart;
    private int lastSpawnTick;
    private Vector2 home;
    private GameLocation? arena;
    private readonly Mover mover = new();
    private Random random = new(1);
    private string[] kinds = Array.Empty<string>();
    private int recentred;

    internal static int speed = 1;
    private static bool steady;
    private static readonly System.Diagnostics.Stopwatch sinceFrame = System.Diagnostics.Stopwatch.StartNew();
    internal static int drawEvery = 1;
    private static long frame;
    private static FieldInfo? accumulatedField;
    private static readonly FieldInfo? SimulatorField = typeof(Game1).GetField("inputSimulator", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

    public override void Entry(IModHelper helper)
    {
        string? path = Environment.GetEnvironmentVariable("ASSIST_LAB_PLAN");
        if (string.IsNullOrEmpty(path))
            return;
        if (!File.Exists(path))
        {
            Monitor.Log($"Lab plan not found: {path}", LogLevel.Error);
            return;
        }
        plan = JsonConvert.DeserializeObject<Plan>(File.ReadAllText(path)) ?? new Plan();
        if (plan.Scenarios.Count == 0)
        {
            Monitor.Log("Lab plan has no scenarios.", LogLevel.Error);
            return;
        }

        var harmony = new Harmony(ModManifest.UniqueID);
        string missing = Recorder.Apply(harmony);
        if (missing.Length > 0)
            Monitor.Log($"Lab couldn't hook: {missing}", LogLevel.Error);
        FarmWatch.Apply(harmony);
        Bars.Apply(harmony);
        Cost.Apply(harmony);

        speed = Math.Clamp(plan.Speed, 1, 30);
        steady = plan.ClockFile.Length > 0;
        drawEvery = Math.Max(1, plan.DrawEvery);
        accumulatedField = AccessTools.Field(typeof(Game), "_accumulatedElapsedTime");
        MethodInfo? tick = AccessTools.Method(typeof(Game), nameof(Game.Tick));
        if (accumulatedField is null || tick is null)
            Monitor.Log("Lab couldn't find the game's frame timer; running at normal speed.", LogLevel.Warn);
        else
            harmony.Patch(tick, prefix: new HarmonyMethod(typeof(LabEntry), nameof(BeforeFrame)));

        if (AccessTools.Method(AccessTools.TypeByName("Junimotone.Homing.HomePilot"), "Grow") is { } grow)
            harmony.Patch(grow, prefix: new HarmonyMethod(typeof(LabEntry), nameof(BeforeGrow)), postfix: new HarmonyMethod(typeof(LabEntry), nameof(AfterGrow)));

        if (plan.Out.Length > 0)
            File.WriteAllText(plan.Out, "");
        if (plan.Trace.Length > 0)
            File.WriteAllText(plan.Trace, "");

        phase = Phase.Title;
        helper.Events.GameLoop.UpdateTicking += OnUpdateTicking;
        helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
        helper.Events.GameLoop.Saved += (_, _) => saved = true;
        Monitor.Log($"Lab: {plan.Scenarios.Count} scenarios, speed x{speed}.", LogLevel.Info);
    }

    /// <summary>Run several game updates per frame and skip most drawing.</summary>
    private static void BeforeFrame(Game __instance)
    {
        frame++;
        if (speed > 1 && accumulatedField is not null)
        {
            var accumulated = (TimeSpan)accumulatedField.GetValue(__instance)!;
            // (Flat out, unless two copies of the game share a clock: then so many times real time, so that both keep the same pace.)
            TimeSpan more = steady ? sinceFrame.Elapsed * (speed - 1) : TimeSpan.FromTicks(__instance.TargetElapsedTime.Ticks * (speed - 1));
            sinceFrame.Restart();
            accumulatedField.SetValue(__instance, accumulated + more);
        }
        if (frame % drawEvery != 0)
            __instance.SuppressDraw();
    }

    private void OnUpdateTicking(object? sender, UpdateTickingEventArgs e)
    {
        if (phase != Phase.Running || IsDescent || IsPeople || IsShot || IsMenu || IsWatch || IsFishing || IsFarming || IsWalk || IsItem || IsForage || IsQuest || IsFestival || IsHome)
            return;
        // Hold the movement keys for this scenario's pattern (the game reads this slot during its input step).
        mover.Tick = Game1.ticks - scenarioStart;
        if (SimulatorField is not null && !ReferenceEquals(SimulatorField.GetValue(null), mover))
            SimulatorField.SetValue(null, mover);
    }

    private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        try
        {
            Step();
        }
        catch (Exception ex)
        {
            Monitor.Log($"Lab error in scenario {scenarioIndex} ({scenario.Name}): {ex}", LogLevel.Error);
            Recorder.End();
            if (phase is Phase.Title or Phase.Loading)
            {
                // Can't get into the game at all: give up rather than spin.
                phase = Phase.Finished;
                Environment.Exit(2);
            }
            phase = Phase.Between;
            waitUntil = Game1.ticks + 30;
        }
    }

    private void Step()
    {
        if (Game1.options is not null)
            Game1.options.pauseWhenOutOfFocus = false;

        if (phase is Phase.Between or Phase.Travelling || (phase == Phase.Running && !IsDescent && !IsShot && !IsMenu && !IsWatch && !IsFishing && !IsFarming && !IsWalk && !IsItem && !IsForage && !IsQuest && !IsFestival && !IsHome))
            KeepClear();

        switch (phase)
        {
            case Phase.Title:
                if (Game1.activeClickableMenu is TitleMenu title && Game1.ticks > 240 && !Game1.fadeToBlack)
                {
                    // (Not in the middle of a title case: it also puts a controller back on the first thing there is.)
                    if (menuTitleAt >= plan.Title.Count || scenarioStart == 0)
                        title.skipToTitleButtons();
                    if (StepTitleMenu())
                        break;
                    if (plan.Join.Length > 0)
                    {
                        BeginJoin();
                        break;
                    }
                    MethodInfo create = AccessTools.Method(AccessTools.TypeByName("JunimotoneTestSave.TestSave"), "Create", new[] { typeof(TitleMenu) }) ?? throw new InvalidOperationException("TestSave.Create not found");
                    create.Invoke(null, new object[] { title });
                    phase = Phase.Loading;
                    Monitor.Log("Lab: creating the test save.", LogLevel.Info);
                }
                break;

            case Phase.Joining:
                StepJoin();
                break;

            case Phase.Loading when Joined:
                if (Context.IsWorldReady && Game1.activeClickableMenu is not null && Game1.activeClickableMenu is not TitleMenu)
                    Game1.exitActiveMenu();
                if (Context.IsWorldReady && Context.IsPlayerFree && !Game1.fadeToBlack && Game1.client is { readyToPlay: true })
                {
                    phase = Phase.Between;
                    waitUntil = Game1.ticks + plan.JoinWait;
                    Monitor.Log($"Lab: joined as a farmhand (main player: {Context.IsMainPlayer}), standing in {Game1.currentLocation?.NameOrUniqueName}.", LogLevel.Info);
                }
                break;

            case Phase.Loading:
                if (Context.IsWorldReady && Context.IsPlayerFree && !Game1.fadeToBlack && Game1.currentLocation?.NameOrUniqueName == "Junimotone_TestRange")
                {
                    phase = Phase.Between;
                    waitUntil = Game1.ticks + 90;
                    Monitor.Log("Lab: test save ready.", LogLevel.Info);
                }
                break;

            case Phase.Between:
                if (Game1.ticks < waitUntil)
                    break;
                scenarioIndex++;
                if (scenarioIndex >= plan.Scenarios.Count)
                {
                    phase = Phase.Finished;
                    if (plan.Out.Length > 0)
                        File.AppendAllText(plan.Out, "{\"done\":true}\n");
                    Monitor.Log("Lab: all scenarios finished.", LogLevel.Info);
                    Game1.game1.Exit();
                    Environment.Exit(0);
                    break;
                }
                scenario = plan.Scenarios[scenarioIndex];
                // (The game takes these up at its next update.)
                Game1.options.desiredBaseZoomLevel = scenario.Zoom > 0f ? scenario.Zoom : 1f;
                drawEvery = scenario.Drawn ? 1 : Math.Max(1, plan.DrawEvery);
                speed = scenario.Drawn ? 1 : Math.Clamp(plan.Speed, 1, 30);
                Game1.options.desiredUIScale = scenario.UiScale > 0f ? scenario.UiScale : 1f;
                string fresh = $"{scenario.From} {string.Join(' ', scenario.Mail)}";
                bool still = scenario.RouteOnly && loadedFor == fresh;
                loadedFor = scenario.Loaded && scenario.RouteOnly ? fresh : "";
                if (scenario.Loaded && !Joined && !still)
                    BeginLoading();
                else
                    Travel();
                break;

            case Phase.Reloading:
                if (StepLoading())
                    Travel();
                break;

            case Phase.Travelling:
                if (IsFestival)
                    WatchFestivalArrive();
                if (Context.IsPlayerFree && !Game1.fadeToBlack && Game1.ticks >= waitUntil && InPlace())
                    Begin();
                else if (IsHome && !Joined && Context.IsPlayerFree && !Game1.fadeToBlack && Game1.ticks > waitUntil + 1200 && Game1.ticks < waitUntil + TravelLimit && (Game1.ticks - waitUntil) % 1200 == 0)
                {
                    // (The case before can still have been on its way somewhere, or a new day beginning: the request to go is lost then.)
                    int since = waitUntil;
                    Game1.locationRequest = null;
                    Travel();
                    waitUntil = since;
                }
                else if (Game1.ticks > waitUntil + TravelLimit)
                {
                    // (The checks then report a case with no result, and the rest still run.)
                    Monitor.Log($"Lab: never got to where '{scenario.Name}' takes place; still in {Game1.currentLocation?.NameOrUniqueName} at {Game1.timeOfDay}, free {Context.IsPlayerFree}, can move {Context.CanPlayerMove}, menu {Game1.activeClickableMenu?.GetType().Name}, event {Game1.CurrentEvent?.id}, fading {Game1.fadeToBlack}. Leaving it out.", LogLevel.Error);
                    phase = Phase.Between;
                    waitUntil = Game1.ticks + 90;
                }
                break;

            case Phase.Running:
                Run();
                break;
        }
    }

    /*********
    ** Scenario life cycle
    *********/
    private object Config => AccessTools.Property(AccessTools.TypeByName("Junimotone.Assist"), "Config")!.GetValue(null)!;

    private object Range
    {
        get
        {
            // The test area belongs to the Test Save add-on, which the lab needs installed as well.
            object tools = AccessTools.Property(AccessTools.TypeByName("JunimotoneTestSave.TestAddon"), "Tools")!.GetValue(null)!;
            return AccessTools.Property(tools.GetType(), "Range")!.GetValue(tools)!;
        }
    }

    private void Travel()
    {
        ClearField(Game1.currentLocation);
        if (IsDescent)
        {
            TravelToDescent();
        }
        else if (IsWatch)
        {
            TravelToWatch();
        }
        else if (IsFishing)
        {
            TravelToFishing();
        }
        else if (IsFarming)
        {
            TravelToFarming();
        }
        else if (IsHome)
        {
            TravelToHomeCase();
        }
        else if (IsWalk)
        {
            TravelToWalk();
        }
        else if (IsItem || IsForage || IsQuest)
        {
            TravelToItem();
        }
        else if (IsFestival)
        {
            TravelToFestival();
        }
        else if (scenario.MineLevel > 0)
        {
            if (Game1.currentLocation is not StardewValley.Locations.MineShaft shaft || shaft.mineLevel != scenario.MineLevel)
                Game1.enterMine(scenario.MineLevel);
        }
        else
        {
            object range = Range;
            var location = (GameLocation)AccessTools.Method(range.GetType(), "Attach")!.Invoke(range, null)!;
            var centre = (Point)AccessTools.Property(range.GetType(), "ArenaCenter")!.GetValue(range)!;
            if (!ReferenceEquals(Game1.currentLocation, location))
                Game1.warpFarmer(location.NameOrUniqueName, centre.X, centre.Y, 2);
            else
                Game1.player.Position = new Vector2(centre.X * 64f, centre.Y * 64f);
        }
        phase = Phase.Travelling;
        waitUntil = Game1.ticks + 20;
    }

    private bool InPlace()
    {
        if (IsWatch)
            return WatchInPlace();
        if (IsFarming)
            return FarmingInPlace();
        if (IsHome)
            return HomeCaseInPlace();
        if (IsItem || IsForage || IsQuest)
            return ItemInPlace();
        if (IsWalk)
            return WalkInPlace();
        if (IsFestival)
            return FestivalInPlace();
        if (IsDescent)
            return DescentInPlace();
        if (scenario.MineLevel > 0)
            return Game1.currentLocation is StardewValley.Locations.MineShaft shaft && shaft.mineLevel == scenario.MineLevel;
        return Game1.currentLocation?.NameOrUniqueName == "Junimotone_TestRange";
    }

    private void Begin()
    {
        Farmer player = Game1.player;
        arena = Game1.currentLocation;
        if (IsDescent)
        {
            BeginDescent();
            return;
        }
        if (IsPeople)
        {
            BeginPeople();
            return;
        }
        if (IsWatch)
        {
            BeginWatch();
            return;
        }
        if (IsShot)
        {
            BeginShot();
            return;
        }
        if (IsMenu)
        {
            Game1.player.questLog.Clear();
            Game1.player.team.specialOrders.Clear();
            foreach (string line in scenario.Set)
                SetUp(line);
            BeginMenu(scenario.Steps);
            return;
        }
        if (IsFishing)
        {
            BeginFishing();
            return;
        }
        if (IsFarming)
        {
            BeginFarming();
            return;
        }
        if (IsHome)
        {
            BeginHomeCase();
            return;
        }
        if (IsWalk)
        {
            BeginWalk();
            return;
        }
        if (IsItem)
        {
            BeginItem();
            return;
        }
        if (IsForage)
        {
            BeginForage();
            return;
        }
        if (IsQuest)
        {
            BeginQuest();
            return;
        }
        if (IsFestival)
        {
            BeginFestival();
            return;
        }
        ClearField(arena);

        // Settings: the plan's, then the scenario's. The meadow's own monster waves are always off.
        var settings = new Dictionary<string, string>(plan.Config);
        foreach (var pair in scenario.Config)
            settings[pair.Key] = pair.Value;
        settings["Test.StockMeadow"] = "false";
        settings["Test.NoDeath"] = "true";
        foreach (var pair in settings)
            SetConfig(pair.Key, pair.Value);

        // A fresh player: full health, no buffs, no cooldowns, standing still with the weapon out.
        if (player.UsingTool)
            player.completelyStopAnimatingOrDoingAction();
        player.CanMove = true;
        player.health = player.maxHealth;
        player.Stamina = player.MaxStamina;
        player.temporarilyInvincible = false;
        player.temporaryInvincibilityTimer = 0;
        player.ClearBuffs();
        MeleeWeapon.defenseCooldown = 0;
        MeleeWeapon.daggerCooldown = 0;
        MeleeWeapon.clubCooldown = 0;
        MeleeWeapon.attackSwordCooldown = 0;
        player.faceDirection(2);
        HoldWeapon(player, scenario.Weapon);
        if (scenario.MineLevel == 0)
        {
            object range = Range;
            var centre = (Point)AccessTools.Property(range.GetType(), "ArenaCenter")!.GetValue(range)!;
            player.Position = new Vector2(centre.X * 64f, centre.Y * 64f);
        }
        home = player.Position;

        // The same scenario gets the same dice wherever it sits in a plan.
        int salt = 17;
        foreach (char c in scenario.Name)
            salt = unchecked(salt * 31 + c);
        salt &= 0xFFFF;
        random = new Random(scenario.Seed * 7919 + salt);
        Game1.random = new Random(scenario.Seed * 104729 + salt);
        kinds = scenario.Monster.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (string kind in kinds)
        {
            if (!Monsters.Kinds.ContainsKey(kind))
                throw new InvalidOperationException($"Unknown monster kind '{kind}'");
        }

        mover.Reset(scenario.Move, home, scenario.Seed);
        recentred = 0;
        scenarioStart = Game1.ticks;
        Recorder.Begin(plan.Trace.Length > 0 ? plan.TraceHits : 0);
        Checker.Begin();
        Spawn(scenario.Count);
        lastSpawnTick = Game1.ticks;
        phase = Phase.Running;
    }

    /// <summary>
    /// Nothing may stop the fight: loot is swept up before the player can walk over it (a first artifact
    /// or a full backpack opens a message box), and any box that does open is closed.
    /// </summary>
    private static void KeepClear()
    {
        if (!Joined)
            Game1.currentLocation?.debris.Clear();
        // (A farmhand on the way into a festival is held at the game's ready check until the host is there too.)
        if (Game1.activeClickableMenu is not null && !(Joined && Game1.activeClickableMenu is ReadyCheckDialog))
            Game1.exitActiveMenu();
        if (Game1.dialogueUp)
        {
            Game1.dialogueUp = false;
            Game1.player.CanMove = true;
        }
        Farmer player = Game1.player;
        if (player.FarmerSprite.CurrentAnimation is not null && player.mostRecentlyGrabbedItem is not null && !player.UsingTool)
        {
            // Holding a new item up for the camera.
            player.completelyStopAnimatingOrDoingAction();
            player.mostRecentlyGrabbedItem = null;
            player.CanMove = true;
        }
        Game1.messagePause = false;
    }

    private void Run()
    {
        if (IsDescent)
        {
            RunDescent();
            return;
        }
        if (IsPeople)
        {
            RunPeople();
            return;
        }
        if (IsWatch)
        {
            RunWatch();
            return;
        }
        if (IsShot)
        {
            RunShot();
            return;
        }
        if (IsMenu)
        {
            RunMenu();
            return;
        }
        if (IsFishing)
        {
            RunFishing();
            return;
        }
        if (IsFarming)
        {
            RunFarming();
            return;
        }
        if (IsWays)
        {
            RunWays();
            return;
        }
        if (IsHome)
        {
            RunHomeCase();
            return;
        }
        if (IsWalk)
        {
            RunWalk();
            return;
        }
        if (IsItem)
        {
            RunItem();
            return;
        }
        if (IsForage)
        {
            RunForage();
            return;
        }
        if (IsQuest)
        {
            RunQuest();
            return;
        }
        if (IsFestival)
        {
            RunFestival();
            return;
        }
        Farmer player = Game1.player;
        GameLocation location = Game1.currentLocation;
        Game1.gameTimeInterval = 0; // the clock stands still, so a long session never reaches bedtime
        Game1.timeOfDay = 1200;

        Recorder.Tick(location);
        if (plan.CheckForesight)
            Checker.Tick(location);
        // Each hit is measured on its own: back to full health and energy every tick.
        player.health = player.maxHealth;
        player.Stamina = player.MaxStamina;

        if (!ReferenceEquals(location, arena))
        {
            // Knocked out of the arena somehow (a warp tile): end the scenario here.
            Finish("left the arena");
            return;
        }
        if (Vector2.Distance(player.Position, home) > 9 * 64f)
        {
            player.Position = home;
            recentred++;
        }

        int alive = location.characters.Count(n => n is Monster { Health: > 0 });
        if (scenario.Respawn && alive < scenario.Count && Game1.ticks - lastSpawnTick >= 45)
        {
            Spawn(scenario.Count - alive);
            lastSpawnTick = Game1.ticks;
        }

        if (Game1.ticks - scenarioStart >= scenario.Ticks || (!scenario.Respawn && alive == 0 && Game1.ticks - scenarioStart > 120))
            Finish(null);
    }

    private void Finish(string? note)
    {
        Recorder.End();
        if (SimulatorField is not null && ReferenceEquals(SimulatorField.GetValue(null), mover))
            SimulatorField.SetValue(null, null);
        int ticks = Game1.ticks - scenarioStart;

        var hits = Recorder.Hits;
        var result = new Dictionary<string, object?>
        {
            ["name"] = scenario.Name,
            ["monster"] = scenario.Monster,
            ["count"] = scenario.Count,
            ["weapon"] = scenario.Weapon,
            ["move"] = scenario.Move,
            ["mine"] = scenario.MineLevel,
            ["seed"] = scenario.Seed,
            ["ticks"] = ticks,
            ["hits"] = hits.Count,
            ["contactHits"] = hits.Count(h => !h.Source.StartsWith("shot:") && h.Source != "other"),
            ["shotHits"] = hits.Count(h => h.Source.StartsWith("shot:")),
            ["otherHits"] = hits.Count(h => h.Source == "other"),
            ["byState"] = hits.GroupBy(h => h.State).ToDictionary(g => g.Key, g => g.Count()),
            ["damageTaken"] = Recorder.DamageTaken,
            ["blocks"] = Recorder.Blocks,
            ["parries"] = Recorder.Parries,
            ["specials"] = Recorder.Specials,
            ["swings"] = Recorder.Swings,
            ["swingsThatHit"] = Recorder.SwingsThatHit,
            ["frameChecks"] = Recorder.FrameChecks,
            ["frameHits"] = Recorder.FrameHits,
            ["swingLock"] = Recorder.SwingLockMax == 0 ? null : $"{Recorder.SwingLockMin}-{Recorder.SwingLockMax}",
            ["lockSaid"] = Recorder.LockSaid,
            ["blockLock"] = Recorder.BlockLockMax == 0 ? null : $"{Recorder.BlockLockMin}-{Recorder.BlockLockMax}",
            ["shotsSwatted"] = Recorder.ShotsSwatted,
            ["foresight"] = plan.CheckForesight ? Checker.Summary() : null,
            ["foresightNotes"] = plan.CheckForesight && Checker.Notes.Count + Checker.ShotNotes.Count > 0 ? Checker.ShotNotes.Concat(Checker.Notes).ToList() : null,
            ["debuffShots"] = Recorder.DebuffShots,
            ["debuffs"] = Recorder.Debuffs.ToDictionary(p => p.Key, p => p.Value),
            ["kills"] = Recorder.Kills,
            ["spawned"] = Recorder.Spawned,
            ["damageDealt"] = Recorder.DamageDealt,
            ["recentred"] = recentred,
            ["note"] = note,
            ["hitList"] = hits.Take(40).Select(h => $"t{h.Tick} {h.Source} {h.Damage} {h.State} sw{Math.Min(h.SinceSwing, 999)} bl{Math.Min(h.SinceBlock, 999)} cd{h.Cooldown} d({h.Dx},{h.Dy}) v({h.Vx:0.#},{h.Vy:0.#})").ToList(),
        };
        if (plan.Out.Length > 0)
            File.AppendAllText(plan.Out, JsonConvert.SerializeObject(result) + "\n");
        if (plan.Trace.Length > 0 && Recorder.TraceOut.Count > 0)
        {
            File.AppendAllText(plan.Trace, $"===== {scenario.Name} =====\n" + string.Join("\n", Recorder.TraceOut) + "\n");
        }
        Recorder.TraceOut.Clear();
        Monitor.Log($"Lab [{scenarioIndex + 1}/{plan.Scenarios.Count}] {scenario.Name}: {hits.Count} hits ({Recorder.DamageTaken} damage) in {ticks} ticks; blocks {Recorder.Blocks}, parries {Recorder.Parries}, swings {Recorder.Swings} ({Recorder.SwingsThatHit} hit), kills {Recorder.Kills}.", LogLevel.Info);

        ClearField(Game1.currentLocation);
        phase = Phase.Between;
        waitUntil = Game1.ticks + 30;
    }

    /*********
    ** Helpers
    *********/
    private static void ClearField(GameLocation? location)
    {
        // A farmhand doesn't own the world: leave it alone.
        if (location is null || Joined)
            return;
        location.characters.RemoveWhere(npc => npc is Monster);
        location.projectiles.RemoveWhere(_ => true);
        location.debris.RemoveWhere(_ => true);
    }

    private static void HoldWeapon(Farmer player, string id)
    {
        int slot = -1;
        for (int i = 0; i < player.Items.Count; i++)
        {
            if (player.Items[i]?.QualifiedItemId == id)
            {
                slot = i;
                break;
            }
        }
        if (slot < 0)
        {
            Item item = ItemRegistry.Create(id);
            for (int i = 0; i < player.Items.Count; i++)
            {
                if (player.Items[i] is null)
                {
                    player.Items[i] = item;
                    slot = i;
                    break;
                }
            }
            if (slot < 0)
            {
                player.Items[11] = item;
                slot = 11;
            }
        }
        // Only the first row can be held, so swap it into the first slot.
        if (slot != 0)
            (player.Items[0], player.Items[slot]) = (player.Items[slot], player.Items[0]);
        player.CurrentToolIndex = 0;
    }

    private void Spawn(int count)
    {
        GameLocation location = Game1.currentLocation;
        Vector2 centre = Game1.player.Tile;
        int placed = 0;
        for (int attempt = 0; attempt < count * 30 && placed < count; attempt++)
        {
            string kind = kinds[(Recorder.Spawned + placed) % kinds.Length];
            double angle = random.NextDouble() * Math.PI * 2;
            double radius = scenario.MinRadius + random.NextDouble() * Math.Max(0f, scenario.MaxRadius - scenario.MinRadius);
            var tile = new Vector2((int)Math.Round(centre.X + Math.Cos(angle) * radius), (int)Math.Round(centre.Y + Math.Sin(angle) * radius));
            if (!location.isTileOnMap(tile))
                continue;
            bool water = location.isWaterTile((int)tile.X, (int)tile.Y);
            if (kind.Equals("Lava Lurk", StringComparison.OrdinalIgnoreCase) ? !water : (water || !location.CanSpawnCharacterHere(tile)))
                continue;
            Monster monster = Monsters.Kinds[kind](tile * 64f);
            monster.currentLocation = location;
            monster.focusedOnFarmers = true;
            location.characters.Add(monster);
            placed++;
        }
        Recorder.Spawned += placed;
    }

    /// <summary>Set one of the mod's settings by name ("AutoBlock", "Test.Monster"...).</summary>
    private void SetConfig(string path, string value)
    {
        // "Tactics.X" and "Hands.X" switch one of the mod's own tuning flags rather than a setting.
        if (path.StartsWith("Tactics.") || path.StartsWith("Hands."))
        {
            string owner = path.StartsWith("Hands.") ? "Junimotone.Core.HandRules" : "Junimotone.Core.Tactics";
            FieldInfo flag = AccessTools.Field(AccessTools.TypeByName(owner), path.Substring(path.IndexOf('.') + 1)) ?? throw new InvalidOperationException($"No flag '{path}'");
            flag.SetValue(null, flag.FieldType == typeof(bool) ? bool.Parse(value) : Convert.ChangeType(value, flag.FieldType, System.Globalization.CultureInfo.InvariantCulture));
            return;
        }
        // "Test.X" is one of the Test Save add-on's settings; everything else is Junimotone's.
        object target = Config;
        if (path.StartsWith("Test."))
        {
            target = AccessTools.Property(AccessTools.TypeByName("JunimotoneTestSave.TestAddon"), "Settings")?.GetValue(null) ?? throw new InvalidOperationException("The Test Save add-on isn't loaded");
            path = path.Substring(5);
        }
        string[] parts = path.Split('.');
        for (int i = 0; i < parts.Length - 1; i++)
            target = AccessTools.Property(target.GetType(), parts[i])?.GetValue(target) ?? throw new InvalidOperationException($"No setting '{path}'");
        PropertyInfo property = AccessTools.Property(target.GetType(), parts[^1]) ?? throw new InvalidOperationException($"No setting '{path}'");
        Type type = property.PropertyType;
        object parsed = type.IsEnum ? Enum.Parse(type, value, ignoreCase: true)
            : type == typeof(bool) ? bool.Parse(value)
            : type == typeof(int) ? int.Parse(value)
            : type == typeof(float) ? float.Parse(value, System.Globalization.CultureInfo.InvariantCulture)
            : type == typeof(StardewModdingAPI.Utilities.KeybindList) ? StardewModdingAPI.Utilities.KeybindList.Parse(value)
            : value;
        property.SetValue(target, parsed);
    }
}
