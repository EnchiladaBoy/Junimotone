using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Newtonsoft.Json;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Monsters;
using StardewValley.Menus;
using StardewValley.Pathfinding;

namespace JunimotoneLabHost;

/// <summary>What the host should do. Read from the file named by ASSIST_HOST_PLAN.</summary>
internal sealed class HostPlan
{
    /// <summary>Where to write a line each time the clock moves: where every villager really is.</summary>
    public string Out { get; set; } = "";

    /// <summary>A file to create once the farm is up and taking connections.</summary>
    public string Ready { get; set; } = "";

    public int Speed { get; set; } = 1;
    public int DrawEvery { get; set; } = 30;
    public string Season { get; set; } = "spring";
    public int Day { get; set; } = 2;

    /// <summary>Hold the clock once it gets here (0 = never). The day is never allowed to end.</summary>
    public int ClockStop { get; set; }

    /// <summary>The level of every skill the farmhand is given on joining (the host owns nothing else of theirs).</summary>
    public bool Rain { get; set; }

    /// <summary>
    /// A mine floor to turn into a test of rock crabs: the day is picked so the floor only opens when every
    /// monster on it is dead, and when a farmhand arrives its monsters are swapped for <see cref="Crabs"/> crabs.
    /// </summary>
    public int CrabFloor { get; set; }
    public int Crabs { get; set; }

    /// <summary>Whether those crabs sit as rocks until a pickaxe hits them.</summary>
    public bool CrabsWait { get; set; } = true;

    /// <summary>
    /// What to do with what a new farm is strewn with (it's strewn differently every time, and now and then
    /// so that a cabin's door is walled in): "clear" takes the weeds, stones, twigs, grass, trees, stumps and
    /// boulders away, so the ways across the farm are open; "box" does that and then rings every cabin
    /// with stones, so there's no way out of one on foot. Empty leaves the farm as the game made it.
    /// </summary>
    public string Farm { get; set; } = "";
}

/// <summary>Hosts a bare co-op farm with one cabin. It has no Junimotone: that's the point.</summary>
internal sealed class HostEntry : Mod
{
    private HostPlan plan = new();
    private bool creating;
    private bool ready;
    private int lastTime = -1;
    private int waitedUntil;
    private readonly HashSet<MineShaft> crabbed = new();

    private static int speed = 1;
    private static int drawEvery = 1;
    private static long frame;
    private static FieldInfo? accumulatedField;

    public override void Entry(IModHelper helper)
    {
        string? path = Environment.GetEnvironmentVariable("ASSIST_HOST_PLAN");
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            return;
        plan = JsonConvert.DeserializeObject<HostPlan>(File.ReadAllText(path)) ?? new HostPlan();
        if (plan.Out.Length > 0)
            File.WriteAllText(plan.Out, "");
        if (plan.Ready.Length > 0 && File.Exists(plan.Ready))
            File.Delete(plan.Ready);

        speed = Math.Clamp(plan.Speed, 1, 30);
        drawEvery = Math.Max(1, plan.DrawEvery);
        accumulatedField = AccessTools.Field(typeof(Game), "_accumulatedElapsedTime");
        MethodInfo? tick = AccessTools.Method(typeof(Game), nameof(Game.Tick));
        if (accumulatedField is not null && tick is not null)
            new Harmony(ModManifest.UniqueID).Patch(tick, prefix: new HarmonyMethod(typeof(HostEntry), nameof(BeforeFrame)));

        helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
        helper.Events.Multiplayer.PeerConnected += (_, e) => Monitor.Log($"Host: a farmhand joined ({e.Peer.PlayerID}); has SMAPI {e.Peer.HasSmapi}, mods {string.Join(",", System.Linq.Enumerable.Select(e.Peer.Mods, m => m.ID))}.", LogLevel.Info);
        helper.Events.Multiplayer.PeerDisconnected += (_, e) => Monitor.Log($"Host: a farmhand left ({e.Peer.PlayerID}).", LogLevel.Info);
        Monitor.Log($"Host: speed x{speed}.", LogLevel.Info);
    }

    private static void BeforeFrame(Game __instance)
    {
        frame++;
        if (speed > 1 && accumulatedField is not null)
        {
            var accumulated = (TimeSpan)accumulatedField.GetValue(__instance)!;
            accumulatedField.SetValue(__instance, accumulated + TimeSpan.FromTicks(__instance.TargetElapsedTime.Ticks * (speed - 1)));
        }
        if (frame % drawEvery != 0)
            __instance.SuppressDraw();
    }

    private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        try
        {
            Step();
        }
        catch (Exception ex)
        {
            Monitor.Log($"Host error: {ex}", LogLevel.Error);
        }
    }

    private void Step()
    {
        if (Game1.options is not null)
            Game1.options.pauseWhenOutOfFocus = false;

        if (!creating)
        {
            if (Game1.activeClickableMenu is TitleMenu title && Game1.ticks > 240 && !Game1.fadeToBlack)
            {
                title.skipToTitleButtons();
                Create(title);
                creating = true;
                Monitor.Log("Host: creating the co-op farm.", LogLevel.Info);
            }
            return;
        }
        if (!Context.IsWorldReady)
            return;

        Farmer player = Game1.player;
        if (!ready)
        {
            if (!Context.IsPlayerFree || Game1.fadeToBlack)
                return;
            Game1.options!.enableServer = true;
            Game1.options.ipConnectionsEnabled = true;
            Game1.options.enableFarmhandCreation = true;
            if (Game1.server is null)
                return; // the game starts it on its next update

            // The morning of the day asked for: everyone at home with that day's schedule.
            Game1.season = Enum.Parse<Season>(plan.Season, ignoreCase: true);
            Game1.dayOfMonth = plan.Day;
            Game1.isRaining = plan.Rain;
            Game1.isLightning = false;
            Game1.isSnowing = false;
            Game1.isGreenRain = false;
            Game1.timeOfDay = 600;
            Game1.gameTimeInterval = 0;
            if (Game1.stats.DaysPlayed < 5)
                Game1.stats.DaysPlayed = 5;
            if (plan.CrabFloor > 0)
            {
                // The game rolls for a monster floor from the day and the floor: find a day that rolls one.
                for (uint day = Game1.stats.DaysPlayed; day < 20000; day++)
                {
                    Game1.stats.DaysPlayed = day;
                    if (Utility.CreateDaySaveRandom(plan.CrabFloor * 100).NextDouble() < 0.044)
                        break;
                }
                Monitor.Log($"Host: day {Game1.stats.DaysPlayed} makes floor {plan.CrabFloor} a monster floor.", LogLevel.Info);
            }
            var villagers = new List<NPC>();
            Utility.ForEachVillager(npc =>
            {
                villagers.Add(npc);
                return true;
            });
            foreach (NPC npc in villagers)
            {
                npc.islandScheduleName.Value = null;
                npc.currentScheduleDelay = 0f;
                // (Willy is away on the first day of a new farm, and no real night has passed here to bring him back.)
                npc.daysUntilNotInvisible = 0;
                npc.IsInvisible = false;
                npc.dayUpdate(Game1.dayOfMonth);
            }
            if (plan.Farm.Length > 0)
                PrepareFarm(plan.Farm.Equals("box", StringComparison.OrdinalIgnoreCase));
            ready = true;
            if (plan.Ready.Length > 0)
                File.WriteAllText(plan.Ready, "ready");
            Monitor.Log($"Host: farm is up on {plan.Season} {plan.Day}, cabins {Game1.getFarm().buildings.Count}, taking connections.", LogLevel.Info);
        }

        // The host just stands in the farmhouse and stays well.
        player.health = player.maxHealth;
        player.Stamina = player.MaxStamina;
        if (Game1.activeClickableMenu is not null && Game1.activeClickableMenu is not TitleMenu)
            Game1.exitActiveMenu();
        // The day waits for the farmhand, and never ends.
        if (Game1.otherFarmers.Count == 0)
            waitedUntil = Game1.ticks + 120;
        if (Game1.ticks < waitedUntil || (plan.ClockStop > 0 && Game1.timeOfDay >= plan.ClockStop) || Game1.timeOfDay >= 2500)
            Game1.gameTimeInterval = 0;

        if (Game1.timeOfDay != lastTime)
        {
            lastTime = Game1.timeOfDay;
            Record();
        }
        if (plan.Crabs > 0)
            PlaceCrabs();
    }

    /// <summary>When a farmhand arrives on the crab floor: every monster off it, and crabs of the floor's kind on.</summary>
    private void PlaceCrabs()
    {
        foreach (MineShaft mine in MineShaft.activeMines)
        {
            if (mine.mineLevel != plan.CrabFloor || crabbed.Contains(mine))
                continue;
            Farmer? visitor = null;
            foreach (Farmer farmer in mine.farmers)
                visitor = farmer;
            if (visitor is null)
                continue;
            crabbed.Add(mine);

            for (int i = mine.characters.Count - 1; i >= 0; i--)
            {
                if (mine.characters[i] is Monster)
                    mine.characters.RemoveAt(i);
            }
            string name = mine.mineLevel > 120 ? "Iridium Crab" : mine.mineLevel >= 80 ? "Lava Crab" : "Rock Crab";
            var random = new Random(plan.CrabFloor * 7919 + crabbed.Count);
            Point at = visitor.TilePoint;
            var tiles = new List<Vector2>();
            for (int x = at.X - 11; x <= at.X + 11; x++)
            {
                for (int y = at.Y - 11; y <= at.Y + 11; y++)
                {
                    int far = Math.Max(Math.Abs(x - at.X), Math.Abs(y - at.Y));
                    var tile = new Vector2(x, y);
                    if (far >= 5 && mine.isTileOnMap(tile) && mine.isTileClearForMineObjects(tile))
                        tiles.Add(tile);
                }
            }
            int placed = 0;
            while (placed < plan.Crabs && tiles.Count > 0)
            {
                int pick = random.Next(tiles.Count);
                var crab = new RockCrab(tiles[pick] * 64f, name) { waiter = plan.CrabsWait };
                if (!plan.CrabsWait)
                    crab.moveTowardPlayerThreshold.Value = 3;
                mine.characters.Add(crab);
                tiles.RemoveAt(pick);
                placed++;
            }
            Monitor.Log($"Host: floor {mine.mineLevel} (must kill: {mine.mustKillAllMonstersToAdvance()}) now has {placed} {name}s, waiting: {plan.CrabsWait}; the farmhand is at {at}.", LogLevel.Info);
        }
    }

    /// <summary>Take away what a new farm is strewn with, and (to box the cabins in) ring each cabin with stones.</summary>
    private void PrepareFarm(bool box)
    {
        Farm farm = Game1.getFarm();
        int cleared = 0;
        foreach (Vector2 tile in new List<Vector2>(farm.objects.Keys))
        {
            StardewValley.Object thing = farm.objects[tile];
            if (thing.IsWeeds() || thing.IsTwig() || thing.IsBreakableStone())
            {
                farm.objects.Remove(tile);
                cleared++;
            }
        }
        foreach (Vector2 tile in new List<Vector2>(farm.terrainFeatures.Keys))
        {
            if (farm.terrainFeatures[tile] is StardewValley.TerrainFeatures.Tree or StardewValley.TerrainFeatures.Grass)
            {
                farm.terrainFeatures.Remove(tile);
                cleared++;
            }
        }
        cleared += farm.resourceClumps.Count;
        farm.resourceClumps.Clear();

        int stones = 0;
        var placed = new List<string>();
        if (box)
        {
            foreach (StardewValley.Buildings.Building building in farm.buildings)
            {
                if (building.GetIndoors() is not Cabin cabin || cabin.warps.Count == 0)
                    continue;
                // A ring of stones one tile out from the cabin all the way round. (Its porch is part of the
                // cabin and can be walked along, so stones round the doorstep alone leave a way off at each end.)
                var step = new Point(cabin.warps[0].TargetX, cabin.warps[0].TargetY);
                int left = building.tileX.Value - 1, top = building.tileY.Value - 1;
                int right = building.tileX.Value + building.tilesWide.Value, bottom = building.tileY.Value + building.tilesHigh.Value;
                for (int y = top; y <= bottom; y++)
                {
                    for (int x = left; x <= right; x++)
                    {
                        var tile = new Vector2(x, y);
                        if ((x != left && x != right && y != top && y != bottom) || farm.objects.ContainsKey(tile) || farm.getBuildingAt(tile) is not null)
                            continue;
                        farm.terrainFeatures.Remove(tile);
                        var stone = ItemRegistry.Create<StardewValley.Object>("(O)343");
                        stone.TileLocation = tile;
                        farm.objects[tile] = stone;
                        stones++;
                    }
                }
                placed.Add($"cabin at {building.tileX.Value},{building.tileY.Value}, {building.tilesWide.Value} by {building.tilesHigh.Value}, doorstep {step.X},{step.Y}");
            }
        }
        Monitor.Log($"Host: took {cleared} things off the farm{(box ? $", and put {stones} stones round the cabins ({string.Join("; ", placed)})" : "")}.", LogLevel.Info);
    }

    /// <summary>The game's own new-game path with "skip intro", with one cabin and the server on.</summary>
    private static void Create(TitleMenu title)
    {
        TitleMenu.subMenu = null;
        Game1.resetPlayer();
        Farmer player = Game1.player;
        player.Name = "Host";
        player.displayName = player.Name;
        player.farmName.Value = "Lab Coop";
        player.favoriteThing.Value = "Hosting";
        player.isCustomized.Value = true;
        player.ConvertClothingOverrideToClothesItems();
        player.difficultyModifier = 1f;
        player.team.useSeparateWallets.Value = false;
        Game1.startingCabins = 1;
        Game1.cabinsSeparate = false;
        Game1.whichFarm = 0;
        Game1.whichModFarm = null;
        Game1.spawnMonstersAtNight = false;
        Game1.multiplayerMode = 2;
        player.mailReceived.Add("button_tut_1");
        player.mailReceived.Add("button_tut_2");
        title.createdNewCharacter(skipIntro: true);
    }

    /// <summary>Write down where every villager really is right now.</summary>
    private void Record()
    {
        if (plan.Out.Length == 0)
            return;
        var people = new Dictionary<string, object?[]>();
        Utility.ForEachVillager(npc =>
        {
            GameLocation? place = npc.currentLocation;
            string? heading = null;
            if (npc.controller is not null && npc.Schedule is not null && place is not null)
            {
                SchedulePathDescription? latest = null;
                int latestTime = -1;
                foreach (KeyValuePair<int, SchedulePathDescription> entry in npc.Schedule)
                {
                    if (entry.Key <= Game1.timeOfDay && entry.Key > latestTime)
                    {
                        latestTime = entry.Key;
                        latest = entry.Value;
                    }
                }
                if (latest?.targetLocationName is not null && latest.targetLocationName != place.Name)
                    heading = latest.targetLocationName;
            }
            people[npc.Name] = new object?[] { place?.NameOrUniqueName, heading, npc.IsInvisible, npc.CanSocialize, npc.dayScheduleName.Value };
            return true;
        });
        var farmers = new Dictionary<string, string?>();
        foreach (Farmer farmer in Game1.getOnlineFarmers())
            farmers[farmer.Name] = farmer.currentLocation?.NameOrUniqueName;
        File.AppendAllText(plan.Out, JsonConvert.SerializeObject(new { time = Game1.timeOfDay, tick = Game1.ticks, people, farmers }) + "\n");
    }
}
