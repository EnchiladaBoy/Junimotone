using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Newtonsoft.Json;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Monsters;

namespace JunimotoneLab;

/// <summary>
/// The "descent" kind of scenario: put the player on a mine floor with a set backpack, start the mod's
/// mine descent, and write down what happens. The lab touches nothing while it runs: no health top-ups,
/// no clearing of loot or message boxes. It only watches, and ends the run when the mod stops, the player
/// would have died, or time runs out.
/// </summary>
internal sealed partial class LabEntry
{
    private bool IsDescent => scenario.Kind.Equals("descent", StringComparison.OrdinalIgnoreCase);

    private int lowestHealth;
    private int deaths;
    private readonly List<int> deathFloors = new();
    private float energyUsed;
    private float lastEnergy;
    private int floorNow;
    private int floorSince;
    private int startTime;
    private int minutesPlayed;
    private int lastClock;
    private readonly List<string> floorTimes = new();
    private readonly List<string> descentLog = new();
    private int itemsAtStart;
    private Dictionary<string, int> packAtStart = new();
    private int fullEnergyAtStart;
    private Item? firstItemAtStart;

    /// <summary>
    /// A descent that's over is given a moment before it's written up: the mod turns the toolbar back to
    /// the row it started on as soon as the game lets it, which isn't always the tick it stops.
    /// </summary>
    private int settleUntil;
    private string? settleNote;
    private int settleTicks;
    private readonly List<Vector2> barrelTiles = new();
    private readonly List<int> barrelTicks = new();
    private int crabFloorTicks;

    private static Type PilotType => AccessTools.TypeByName("Junimotone.Mining.MinePilot");
    private static object Pilot => AccessTools.Property(PilotType, "Instance")!.GetValue(null)!;
    private static bool PilotActive => (bool)AccessTools.Property(PilotType, "ActiveHere")!.GetValue(null)!;

    /// <summary>
    /// A brand-new save plays cutscenes the first time the player walks into the mine entrance and the
    /// desert cave, and onto the farm with the greenhouse mended. A player using the descent (or going round
    /// a whole farm) has long since seen them, so mark them seen.
    /// </summary>
    private static void SkipFirstVisitEvents()
    {
        foreach (string place in new[] { "Mine", "SkullCave", "Mountain", "Desert", "Farm", "FarmHouse" })
        {
            try
            {
                var events = Game1.content.Load<Dictionary<string, string>>("Data\\Events\\" + place);
                foreach (string key in events.Keys)
                    Game1.player.eventsSeen.Add(key.Split('/')[0]);
            }
            catch (Exception)
            {
                // no events there
            }
        }
        if (Game1.eventUp && Game1.CurrentEvent is not null)
        {
            Game1.CurrentEvent.skipEvent();
        }
    }

    /// <summary>The last run ended in the mines: the player is being walked out before the next floor is made.</summary>
    private bool leavingMinesFirst;

    private static int? floorSeed;
    private static bool floorsSeeded;

    private static void BeforeFloorIsMade(MineShaft __instance)
    {
        if (floorSeed is int seed)
            __instance.mineRandom = new Random(seed * 7907 + __instance.mineLevel);
    }

    /// <summary>
    /// Whether the player is on the descent's starting floor. A run that follows one which ended in the
    /// mines goes by way of the mine entrance: thrown-away floors are not kept running by the game, and a
    /// test begun on one has monsters that never move.
    /// </summary>
    private bool DescentInPlace()
    {
        if (leavingMinesFirst)
        {
            if (Game1.currentLocation is MineShaft || Game1.locationRequest is not null || Game1.fadeToBlack)
                return false;
            leavingMinesFirst = false;
            TravelToDescent();
            return false;
        }
        return Game1.currentLocation is MineShaft shaft && shaft.mineLevel == scenario.MineLevel && Game1.locationRequest is null;
    }

    private void TravelToDescent()
    {
        SkipFirstVisitEvents();
        if (scenario.Rewards)
        {
            // (For someone who has been to floor 120, the game swaps a floor's layout now and then: for one with no cart, say.)
            if (!Joined)
                MineShaft.lowestLevelReached = Math.Min(MineShaft.lowestLevelReached, 119);
            Game1.player.chestConsumedMineLevels.Clear();
            Game1.player.hasSkullKey = false;
            Game1.player.mailReceived.Remove("CF_Mines");
            if (!Joined)
                MineShaft.permanentMineChanges.Clear();
        }
        else if (scenario.RewardsTaken)
            Game1.player.chestConsumedMineLevels[scenario.MineLevel] = true;
        if (scenario.RewardsTaken)
            Game1.player.hasSkullKey = true;
        if (!Joined && Game1.currentLocation is MineShaft)
        {
            leavingMinesFirst = true;
            Game1.warpFarmer("Mine", 18, 6, 2);
            return;
        }
        if (!Joined)
        {
            // (And from the save's own number, the day's luck and a throw of the dice: all fixed, for the same floors in another run.)
            floorSeed = scenario.SameFloors ? scenario.Seed : null;
            if (scenario.SameFloors)
            {
                Game1.uniqueIDForThisGame = 424242;
                Game1.player.team.sharedDailyLuck.Value = 0;
                if (!floorsSeeded)
                {
                    floorsSeeded = true;
                    new Harmony("JunimotoneLab.Floors").Patch(AccessTools.Method(typeof(MineShaft), "generateContents"), prefix: new HarmonyMethod(typeof(LabEntry), nameof(BeforeFloorIsMade)));
                }
            }
            // A different seed gets different floors: the game makes them from the day number.
            MineShaft.clearActiveMines();
            Game1.stats.DaysPlayed = (uint)(20 + scenario.Seed);
            if (scenario.MustKill)
            {
                // The game rolls for a monster floor from the day and the floor: find a day that rolls one.
                for (uint day = Game1.stats.DaysPlayed; day < 20000; day++)
                {
                    Game1.stats.DaysPlayed = day;
                    if (Utility.CreateDaySaveRandom(scenario.MineLevel * 100).NextDouble() < 0.044)
                        break;
                }
            }
            Game1.random = new Random(scenario.Seed * 104729 + 5);
        }
        Game1.enterMine(scenario.MineLevel);
    }

    private void BeginDescent()
    {
        if (scenario.ShutIn && Game1.currentLocation is MineShaft shut)
            ShutIn(shut);
        Farmer player = Game1.player;

        // Every descent starts from the mod's own default mining settings.
        object config = Config;
        PropertyInfo mining = AccessTools.Property(config.GetType(), "Mining")!;
        mining.SetValue(config, Activator.CreateInstance(mining.PropertyType));

        var settings = new Dictionary<string, string>(plan.Config);
        foreach (var pair in scenario.Config)
            settings[pair.Key] = pair.Value;
        settings["Test.StockMeadow"] = "false";
        settings["Test.NoDeath"] = "true";
        // (A flag another scenario switched stays switched: start from the way the mod ships.)
        settings.TryAdd("Hands.Arbitrate", "true");
        foreach (var pair in settings)
            SetConfig(pair.Key, pair.Value);

        // The backpack: weapon, pickaxe, and whatever the scenario lists. Nothing else.
        if (player.UsingTool)
            player.completelyStopAnimatingOrDoingAction();
        player.CanMove = true;
        player.MaxItems = scenario.PackSlots > 0 ? scenario.PackSlots : 36;
        while (player.Items.Count < player.MaxItems)
            player.Items.Add(null);
        for (int i = 0; i < player.Items.Count; i++)
            player.Items[i] = null;
        int slot = 0;
        bool spread = scenario.Spread && player.Items.Count >= 36;
        if (scenario.Weapon.Length > 0)
            player.Items[spread ? 12 : slot++] = ItemRegistry.Create(scenario.Weapon);
        if (scenario.Pickaxe.Length > 0)
            player.Items[slot++] = ItemRegistry.Create(scenario.Pickaxe);
        if (spread)
            slot = 24;
        foreach (string entry in scenario.Pack.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] parts = entry.Split('*');
            player.Items[slot++] = ItemRegistry.Create(parts[0], parts.Length > 1 ? int.Parse(parts[1]) : 1);
        }
        if (scenario.PackFull)
        {
            for (int i = 0; i < player.Items.Count; i++)
                player.Items[i] ??= ItemRegistry.Create("(O)388", 999);
        }
        packAtStart = PackCounts(player);
        player.CurrentToolIndex = 0;
        itemsAtStart = player.Items.Count(item => item is not null);
        firstItemAtStart = player.Items[0];

        if (scenario.MaxHealth > 0)
            player.maxHealth = scenario.MaxHealth;
        if (scenario.MaxEnergy > 0)
            player.maxStamina.Value = scenario.MaxEnergy;
        player.health = player.maxHealth;
        player.Stamina = player.MaxStamina;
        fullEnergyAtStart = player.maxStamina.Value;
        player.temporarilyInvincible = false;
        player.temporaryInvincibilityTimer = 0;
        player.ClearBuffs();
        if (!Joined)
        {
            Game1.timeOfDay = scenario.StartTime;
            Game1.gameTimeInterval = 0;
        }

        Game1.hudMessages.Clear();
        settleUntil = 0;
        barrelTiles.Clear();
        barrelTicks.Clear();
        lying.Clear();
        cameBackFor = 0;
        tilesWalked = 0;
        lastStood = player.getStandingPosition() / 64f;
        rocksPlaced = null;
        rocksStanding.Clear();
        descentTold.Clear();
        crabFloorTicks = -1;
        if (Game1.currentLocation is MineShaft startFloor)
        {
            if (scenario.Crabs > 0 && !Joined)
                MineProps.SwapMonstersForCrabs(startFloor, player, scenario.Crabs, scenario.CrabsWait, new Random(scenario.Seed * 7919 + 3));
            if (scenario.Rocks.Length > 0)
                rocksPlaced = MineProps.PlaceRocks(startFloor, player, scenario.Rocks, new Random(scenario.Seed * 7919 + 5));
            if (scenario.NoMonsters && !Joined)
                startFloor.characters.Clear();
            if (scenario.LeaveFrom > 0)
                ladders = MineProps.SetForLeaving(startFloor, player, scenario.LeaveFrom, scenario.LadderAway);
            if (scenario.Barrels > 0)
                barrelTiles.AddRange(MineProps.PlaceBarrels(startFloor, player, scenario.Barrels, new Random(scenario.Seed * 7919 + 4)));
        }

        lowestHealth = player.health;
        deaths = 0;
        deathFloors.Clear();
        energyUsed = 0f;
        lastEnergy = player.Stamina;
        floorNow = (Game1.currentLocation as MineShaft)?.mineLevel ?? 0;
        floorSince = Game1.ticks;
        startTime = Joined ? Game1.timeOfDay : scenario.StartTime;
        lastClock = startTime;
        minutesPlayed = 0;
        floorTimes.Clear();
        descentLog.Clear();

        PropertyInfo? log = AccessTools.Property(PilotType, "Log");
        log?.SetValue(null, scenario.Verbose ? new Action<string>(line => descentLog.Add($"t{Game1.ticks - scenarioStart} {line}")) : null);

        scenarioStart = Game1.ticks;
        Recorder.Begin(scenario.Verbose ? plan.TraceHits : 0);
        Recorder.MissTraceBudget = scenario.Verbose ? 3 : 0;
        bool started = (bool)AccessTools.Method(PilotType, "Start")!.Invoke(Pilot, null)!;
        if (started && scenario.LeaveFrom > 0)
        {
            MethodInfo leave = AccessTools.Method(PilotType, "Leave")!;
            leave.Invoke(Pilot, leave.GetParameters().Select(parameter => parameter.DefaultValue).ToArray());
        }
        deepest = scenario.MineLevel;
        phase = Phase.Running;
        if (!started)
            FinishDescent("didn't start");
    }

    /// <summary>The rocks the lab stood on the first floor, and how many of each kind were still there when the farmer was last on it.</summary>
    private Dictionary<Vector2, string>? rocksPlaced;
    private readonly Dictionary<string, int> rocksStanding = new();

    /// <summary>Everything the player was told on the way, each once.</summary>
    private readonly List<string> descentTold = new();

    /// <summary>How the farmer has gone about each thing lying on the floor: been near it, then gone off from it.</summary>
    private readonly Dictionary<Debris, (bool Near, bool WentOff, float Away, Vector2 At)> lying = new();
    private readonly List<Debris> pickedUp = new();
    private int cameBackFor;

    /// <summary>Leaving: how far the ladder up and the ladder down were at the start, and the deepest floor it went to.</summary>
    private (int Up, int Down) ladders;
    private int deepest;
    private double tilesWalked;
    private Vector2 lastStood;

    /// <summary>Count the things walked past, gone off from and come back for, and the tiles walked.</summary>
    private void WatchDrops(Farmer player, GameLocation? location)
    {
        if (location is MineShaft floor)
            deepest = Math.Max(deepest, floor.mineLevel);
        Vector2 at = player.getStandingPosition() / 64f;
        float step = Vector2.Distance(at, lastStood);
        if (step < 2f)   // (further is a new floor)
            tilesWalked += step;
        lastStood = at;
        if (location is null)
            return;
        foreach (Debris debris in location.debris)
        {
            if (debris.Chunks.Count == 0 || (debris.item is null && string.IsNullOrEmpty(debris.itemId.Value)))
                continue;
            float away = Vector2.Distance(at, (debris.Chunks[0].position.Value + new Vector2(32f, 32f)) / 64f);
            (bool near, bool wentOff, _, _) = lying.GetValueOrDefault(debris);
            near |= away < 4f;
            if (scenario.Verbose && near && !wentOff && away > 7f)
                descentLog.Add($"t{Game1.ticks - scenarioStart} WENT OFF from {debris.item?.Name ?? debris.itemId.Value} at {debris.Chunks[0].position.Value / 64f}, farmer at {at}");
            lying[debris] = (near, wentOff || (near && away > 7f), away, debris.Chunks[0].position.Value / 64f);
        }
        pickedUp.Clear();
        foreach ((Debris debris, (_, bool wentOff, float away, Vector2 lay)) in lying)
        {
            if (location.debris.Contains(debris))
                continue;
            pickedUp.Add(debris);
            if (wentOff && away < 3f)
            {
                cameBackFor++;
                if (scenario.Verbose)
                    descentLog.Add($"t{Game1.ticks - scenarioStart} CAME BACK for {debris.item?.Name ?? debris.itemId.Value} at {lay}, farmer at {at}");
            }
        }
        foreach (Debris debris in pickedUp)
            lying.Remove(debris);
    }

    private void RunDescent()
    {
        Farmer player = Game1.player;
        WatchDrops(player, Game1.currentLocation);
        foreach (HUDMessage message in Game1.hudMessages)
        {
            if (message.message is { } text && !descentTold.Contains(text))
                descentTold.Add(text);
        }
        if (rocksPlaced is not null && Game1.currentLocation is MineShaft rocky && rocky.mineLevel == scenario.MineLevel)
        {
            rocksStanding.Clear();
            foreach ((Vector2 tile, string id) in rocksPlaced)
                rocksStanding[id] = rocksStanding.GetValueOrDefault(id) + (rocky.objects.TryGetValue(tile, out StardewValley.Object? rock) && rock.ItemId == id ? 1 : 0);
        }
        if (settleUntil != 0)
        {
            if (Game1.ticks >= settleUntil || ReferenceEquals(player.Items[0], firstItemAtStart))
                FinishDescent(null);
            return;
        }
        GameLocation location = Game1.currentLocation;
        // (A farmhand's game has no location for a moment while the host sends the next floor.)
        if (location is not null)
            Recorder.Tick(location);

        // The clock runs, but never into the 2 a.m. pass-out.
        if (Game1.timeOfDay != lastClock)
        {
            minutesPlayed += Math.Max(0, Utility.CalculateMinutesBetweenTimes(lastClock, Game1.timeOfDay));
            lastClock = Game1.timeOfDay;
        }
        if (Game1.timeOfDay >= 2540 && !Joined)
        {
            Game1.timeOfDay = 2540;
            lastClock = 2540;
            Game1.gameTimeInterval = 0;
        }

        if (player.Stamina < lastEnergy)
            energyUsed += lastEnergy - player.Stamina;
        lastEnergy = player.Stamina;
        lowestHealth = Math.Min(lowestHealth, player.health);

        int floor = (location as MineShaft)?.mineLevel ?? 0;
        // How long each barrel stood, and how long the crabs' floor took.
        if (location is MineShaft here && floor == scenario.MineLevel)
        {
            for (int i = barrelTiles.Count - 1; i >= 0; i--)
            {
                if (here.objects.ContainsKey(barrelTiles[i]))
                    continue;
                barrelTicks.Add(Game1.ticks - scenarioStart);
                barrelTiles.RemoveAt(i);
            }
        }
        if (scenario.Verbose && scenario.Crabs > 0 && location is MineShaft crabFloor && floor == scenario.MineLevel && (Game1.ticks - scenarioStart) % 30 == 0)
        {
            foreach (NPC npc in crabFloor.characters)
            {
                if (npc is not RockCrab crab)
                    continue;
                Rectangle box = crab.GetBoundingBox();
                descentLog.Add($"t{Game1.ticks - scenarioStart}   crab {crab.Name} hp {crab.Health} at ({box.Center.X},{box.Center.Y}) tile {crab.TilePoint} shell {crab.shellHealth.Value} gone {crab.shellGone.Value} waiter {crab.waiter} frame {crab.Sprite?.currentFrame} moving {crab.isMoving()} inv {crab.invincibleCountdown} threshold {crab.moveTowardPlayerThreshold.Value} within {crab.withinPlayerThreshold()} walking {crab.IsWalkingTowardPlayer} speed {crab.speed} v({crab.xVelocity:0.#},{crab.yVelocity:0.#}) stun {crab.stunTime.Value} aiWait {crab.timeBeforeAIMovementAgain:0} collides {crabFloor.isCollidingPosition(box, Game1.viewport, false, 0, false, crab)}");
            }
        }
        if (floor != floorNow && floorNow == scenario.MineLevel && crabFloorTicks < 0)
            crabFloorTicks = Game1.ticks - scenarioStart;
        if (floor != floorNow)
        {
            floorTimes.Add($"{floorNow}:{Game1.ticks - floorSince}");
            floorNow = floor;
            floorSince = Game1.ticks;
        }

        // The test save's no-death switch holds health at 1 where the game would have had you pass out.
        if (player.health <= 1)
        {
            deaths++;
            deathFloors.Add(floorNow);
            if (!scenario.OnDeath.Equals("revive", StringComparison.OrdinalIgnoreCase))
            {
                FinishDescent("died");
                return;
            }
            player.health = player.maxHealth;
        }

        if (!PilotActive)
        {
            FinishDescent(null);
            return;
        }
        if (Game1.ticks - scenarioStart >= scenario.Ticks)
            FinishDescent("time limit");
    }

    /// <summary>Whether a spot is within eight tiles of a coal cart, full or empty.</summary>
    private static bool ByCart(MineShaft mine, Vector2 at)
    {
        for (int x = (int)(at.X / 64f) - 8; x <= at.X / 64f + 8; x++)
        {
            for (int y = (int)(at.Y / 64f) - 8; y <= at.Y / 64f + 8; y++)
            {
                if (mine.getTileIndexAt(x, y, "Buildings", "mine") is 194 or 195)
                    return true;
            }
        }
        return false;
    }

    /// <summary>Put a big boulder on every open tile next to the floor's reward chests and coal carts.</summary>
    private static void ShutIn(MineShaft mine)
    {
        var things = mine.overlayObjects.Where(pair => pair.Value is StardewValley.Objects.Chest).Select(pair => pair.Key).ToList();
        for (int x = 0; x < mine.map.Layers[0].LayerWidth; x++)
        {
            for (int y = 0; y < mine.map.Layers[0].LayerHeight; y++)
            {
                if (mine.getTileIndexAt(x, y, "Buildings", "mine") == 194)
                    things.Add(new Vector2(x, y));
            }
        }
        foreach (Vector2 thing in things)
        {
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    var tile = new Vector2(thing.X + dx, thing.Y + dy);
                    if (tile == thing || !mine.isTilePassable(tile) || mine.resourceClumps.Any(clump => clump.occupiesTile((int)tile.X, (int)tile.Y)))
                        continue;
                    // (Reaching away from the chest, so as not to stand on it.)
                    var corner = new Vector2(dx < 0 ? tile.X - 1 : tile.X, dy < 0 ? tile.Y - 1 : tile.Y);
                    if (dx == 0 && dy != 0 && corner.X <= thing.X && corner.X + 1 >= thing.X && corner.Y <= thing.Y && corner.Y + 1 >= thing.Y)
                        continue;
                    if (dy == 0)
                        corner.Y = dx < 0 ? tile.Y - 1 : tile.Y;
                    for (int i = 0; i < 4; i++)
                        mine.objects.Remove(new Vector2(corner.X + i % 2, corner.Y + i / 2));
                    mine.resourceClumps.Add(new StardewValley.TerrainFeatures.ResourceClump(752, 2, 2, corner));
                }
            }
        }
    }

    private static int CartsOn(MineShaft? mine)
    {
        if (mine is null)
            return 0;
        int carts = 0;
        for (int x = 0; x < mine.map.Layers[0].LayerWidth; x++)
        {
            for (int y = 0; y < mine.map.Layers[0].LayerHeight; y++)
            {
                if (mine.getTileIndexAt(x, y, "Buildings", "mine") == 194)
                    carts++;
            }
        }
        return carts;
    }

    private void FinishDescent(string? note)
    {
        if (settleUntil == 0)
        {
            Recorder.End();
            if (PilotActive)
                AccessTools.Method(PilotType, "Stop")!.Invoke(Pilot, new object[] { "Mine descent stopped: lab" });
            AccessTools.Property(PilotType, "Log")?.SetValue(null, null);
            settleNote = note;
            settleTicks = Game1.ticks - scenarioStart;
            settleUntil = Game1.ticks + 200;
            return;
        }
        settleUntil = 0;
        note = settleNote;

        Farmer player = Game1.player;
        int ticks = settleTicks;
        floorTimes.Add($"{floorNow}:{scenarioStart + settleTicks - floorSince}");
        object tally = AccessTools.Property(PilotType, "Report")!.GetValue(Pilot)!;
        T Get<T>(string name) => (T)AccessTools.Field(tally.GetType(), name)!.GetValue(tally)!;

        int floors = Get<int>("Floors");
        double hours = minutesPlayed / 60.0;
        var hits = Recorder.Hits;
        var result = new Dictionary<string, object?>
        {
            ["name"] = scenario.Name,
            ["kind"] = "descent",
            ["farmhand"] = Joined,
            ["mainPlayer"] = Context.IsMainPlayer,
            ["seed"] = scenario.Seed,
            ["weapon"] = scenario.Weapon,
            ["pickaxe"] = scenario.Pickaxe,
            ["startFloor"] = scenario.MineLevel,
            ["endFloor"] = (Game1.currentLocation as MineShaft)?.mineLevel ?? 0,
            ["endPlace"] = Game1.currentLocation?.NameOrUniqueName,
            ["floors"] = floors,
            ["ticks"] = ticks,
            ["gameHours"] = Math.Round(hours, 2),
            ["floorsPerHour"] = hours > 0 ? Math.Round(floors / hours, 2) : 0,
            ["clock"] = Game1.timeOfDay,
            ["ended"] = note ?? Get<string>("Ended"),
            ["pilotSaid"] = Get<string>("Ended"),
            ["hits"] = hits.Count,
            ["damageTaken"] = Recorder.DamageTaken,
            ["lowestHealth"] = lowestHealth,
            ["maxHealth"] = player.maxHealth,
            ["endHealth"] = player.health,
            ["deaths"] = deaths,
            ["deathFloors"] = deathFloors.Count > 0 ? deathFloors.ToList() : null,
            ["kills"] = Recorder.Kills,
            ["blocks"] = Recorder.Blocks,
            ["weaponSwings"] = Recorder.Swings,
            ["weaponSwingsThatHit"] = Recorder.SwingsThatHit,
            ["longestMissRun"] = Recorder.LongestMissRun,
            ["pickSwings"] = Get<int>("Swings"),
            ["rocksBroken"] = Get<int>("RocksBroken"),
            ["energyUsed"] = Math.Round(energyUsed, 1),
            ["endEnergy"] = Math.Round(player.Stamina, 1),
            ["foodEaten"] = Get<int>("FoodEaten"),
            ["fights"] = Get<int>("Fights"),
            ["stuck"] = Get<int>("Stuck"),
            ["goalsGivenUp"] = Get<int>("GoalsGivenUp"),
            ["rowTurns"] = Get<int>("RowTurns"),
            // (Whether the toolbar is back on the row it started on. Stopped in the middle of a swing, it can't be turned.)
            ["rowsRestored"] = ReferenceEquals(player.Items[0], firstItemAtStart),
            ["collected"] = Get<int>("Collected"),
            ["leftBehind"] = Get<int>("LeftBehind"),
            ["cameBackFor"] = cameBackFor,
            ["ladderUpAway"] = ladders.Up,
            ["ladderDownAway"] = ladders.Down,
            ["deepest"] = deepest,
            ["place"] = Game1.currentLocation?.NameOrUniqueName,
            ["tilesWalked"] = Math.Round(tilesWalked),
            ["outOfReach"] = Get<int>("OutOfReach"),
            ["told"] = Game1.hudMessages.Select(message => message.message).Where(text => text is not null && text.Contains("ine")).ToList(),
            ["toldAll"] = descentTold.ToList(),
            ["rocksStanding"] = new Dictionary<string, int>(rocksStanding),
            ["chestsOpened"] = Get<int>("ChestsOpened"),
            ["cartsEmptied"] = Get<int>("CartsEmptied"),
            ["chestsLeft"] = Get<int>("ChestsLeft"),
            // What the game has down as taken, and what's still on the last floor.
            ["chestFloorsTaken"] = player.chestConsumedMineLevels.Keys.OrderBy(level => level).ToList(),
            ["chestsShut"] = (Game1.currentLocation as MineShaft)?.overlayObjects.Values.Count(o => o is StardewValley.Objects.Chest { Items.Count: > 0 }) ?? 0,
            ["cartsFull"] = CartsOn(Game1.currentLocation as MineShaft),
            // (Only what lies about a cart: a monster killed on the way there may have dropped some of its own.)
            ["coalLying"] = (Game1.currentLocation as MineShaft)?.debris.Count(d => (d.itemId.Value is "(O)382" or "382" || d.item?.QualifiedItemId == "(O)382") && ByCart((MineShaft)Game1.currentLocation, d.Chunks[0].position.Value + new Vector2(32f, 32f))) ?? 0,
            ["coalAt"] = (Game1.currentLocation as MineShaft)?.debris.Where(d => d.itemId.Value is "(O)382" or "382" || d.item?.QualifiedItemId == "(O)382")
                .Select(d => { Vector2 at = d.Chunks[0].position.Value + new Vector2(32f, 32f); return $"{at.X / 64f:0.0},{at.Y / 64f:0.0} ({(Game1.currentLocation.isTilePassable(new Vector2((int)(at.X / 64f), (int)(at.Y / 64f))) ? "floor" : "wall")}), {Vector2.Distance(at, player.getStandingPosition()) / 64f:0.0} away, bouncing done {d.chunksMoveTowardPlayer} {d.timeSinceDoneBouncing:0}"; }).ToList(),
            ["skullKey"] = player.hasSkullKey,
            ["fullEnergyGained"] = player.maxStamina.Value - fullEnergyAtStart,
            ["gained"] = PackCounts(player).Select(pair => (pair.Key, More: pair.Value - packAtStart.GetValueOrDefault(pair.Key))).Where(pair => pair.More > 0).ToDictionary(pair => pair.Key, pair => pair.More),
            ["ladderRight"] = Get<int>("LadderCallsRight"),
            ["ladderWrong"] = Get<int>("LadderCallsWrong"),
            ["firstFloorTicks"] = crabFloorTicks,
            ["barrelTicks"] = barrelTicks.Count > 0 ? barrelTicks.ToList() : null,
            ["barrelsLeft"] = barrelTiles.Count,
            ["crabsLeft"] = Game1.currentLocation is MineShaft last && last.mineLevel == scenario.MineLevel ? last.characters.Count(c => c is RockCrab { Health: > 0 }) : 0,
            ["itemsGained"] = player.Items.Count(item => item is not null) - itemsAtStart,
            ["pack"] = player.Items.Where(item => item is not null).Select(item => $"{item.Name}*{item.Stack}").ToList(),
            ["floorTicks"] = floorTimes.ToList(),
            ["state"] = $"menu {Game1.activeClickableMenu?.GetType().Name ?? "none"}, fadeToBlack {Game1.fadeToBlack}, globalFade {Game1.globalFade}, request {Game1.locationRequest?.Name ?? "none"}, canMove {player.CanMove}, dialogueUp {Game1.dialogueUp}, messagePause {Game1.messagePause}, eventUp {Game1.eventUp}, tile {player.TilePoint}, freeze {player.freezePause}, usingTool {player.UsingTool}",
            ["hitList"] = hits.Take(60).Select(h => $"t{h.Tick} {h.Source} {h.Damage} {h.State}").ToList(),
        };
        if (plan.Out.Length > 0)
            File.AppendAllText(plan.Out, JsonConvert.SerializeObject(result) + "\n");
        if (plan.Trace.Length > 0 && descentLog.Count + Recorder.TraceOut.Count > 0)
            File.AppendAllText(plan.Trace, $"===== {scenario.Name} =====\n" + string.Join("\n", descentLog) + "\n" + string.Join("\n", Recorder.TraceOut) + "\n");
        descentLog.Clear();
        Recorder.TraceOut.Clear();
        Monitor.Log($"Lab [{scenarioIndex + 1}/{plan.Scenarios.Count}] {scenario.Name}: {floors} floors in {ticks} ticks ({hours:0.0} h), ended '{result["ended"]}', {hits.Count} hits ({Recorder.DamageTaken} damage), lowest health {lowestHealth}, stuck {result["stuck"]}, ladder calls {result["ladderRight"]}/{result["ladderWrong"]}.", LogLevel.Info);

        phase = Phase.Between;
        waitUntil = Game1.ticks + 60;
    }
}
