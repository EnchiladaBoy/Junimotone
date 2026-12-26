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
using StardewValley.Buildings;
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

    /// <summary>
    /// A file the farmhand's lab writes when it wants another time on the clock: "2310 2400 run" (the time,
    /// how far into its ten minutes, and "run" or "hold"). Only the host's game can change it.
    /// </summary>
    public string ClockFile { get; set; } = "";

    /// <summary>
    /// A file the farmhand's lab writes when it wants wild things to grow, or to know what's left of them:
    /// "grow 3 Town 10 20 517" (what so many days bring by that throw of the dice; what can be reached is told as seen from there) or "list".
    /// The answer goes into the file of that name with ".out" after it.
    /// </summary>
    public string WildFile { get; set; } = "";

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
    /// A festival to go to ("spring13"): once a farmhand has joined and the clock has reached its opening
    /// hour, the host walks in (the game then holds everyone at a ready check until all are there), and
    /// starts its contest when the farmhand's lab says it's in place. Set <see cref="Season"/>,
    /// <see cref="Day"/> and <see cref="ClockStop"/> to match.
    /// </summary>
    public string Festival { get; set; } = "";

    /// <summary>The time of day the farm starts at (0 = six in the morning, as any day does): for a festival that opens at night.</summary>
    public int Time { get; set; }

    /// <summary>A file the farmhand's lab makes once it's standing in the festival: the signal to start the contest.</summary>
    public string Go { get; set; } = "";

    /// <summary>
    /// The egg hunt: every this many ticks, go to the egg nearest the host and pick it up, as a rival
    /// player would (0 = stand still). The egg goes the way any picked-up egg goes, and counts for the host.
    /// </summary>
    public int Take { get; set; }

    /// <summary>
    /// What to do with what a new farm is strewn with (it's strewn differently every time, and now and then
    /// so that a cabin's door is walled in): "clear" takes the weeds, stones, twigs, grass, trees, stumps and
    /// boulders away, so the ways across the farm are open; "box" does that and then rings every cabin
    /// with stones, so there's no way out of one on foot. Empty leaves the farm as the game made it.
    /// </summary>
    public string Farm { get; set; } = "";

    /// <summary>Buildings to have on the farm from the start ("Big Barn", "Big Coop"): only the host's game can make the inside of one.</summary>
    public List<string> Houses { get; set; } = new();
}

/// <summary>Hosts a bare co-op farm with one cabin. It has no Junimotone: that's the point.</summary>
internal sealed class HostEntry : Mod
{
    private HostPlan plan = new();
    private bool creating;
    private bool ready;
    private int lastTime = -1;
    private int waitedUntil;
    private bool clockRuns;
    private readonly HashSet<MineShaft> crabbed = new();

    private static int speed = 1;
    private static int drawEvery = 1;
    private static long frame;
    private static FieldInfo? accumulatedField;
    private static bool steady;
    private static readonly System.Diagnostics.Stopwatch sinceFrame = System.Diagnostics.Stopwatch.StartNew();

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
        steady = plan.ClockFile.Length > 0;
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
            // (Flat out, unless two copies of the game share a clock: then so many times real time, so that both keep the same pace.)
            TimeSpan more = steady ? sinceFrame.Elapsed * (speed - 1) : TimeSpan.FromTicks(__instance.TargetElapsedTime.Ticks * (speed - 1));
            sinceFrame.Restart();
            accumulatedField.SetValue(__instance, accumulated + more);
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
                if (plan.Farm.Equals("carts", StringComparison.OrdinalIgnoreCase))
                    Game1.player.mailReceived.Add("ccBoilerRoom");   // (the minecarts run)
            if (plan.ClockFile.Length > 0)
                OpenRoads();
            foreach (string house in plan.Houses)
                Build(house);
            if (plan.Time > 0)
                Game1.timeOfDay = plan.Time;
            ready = true;
            if (plan.Ready.Length > 0)
                File.WriteAllText(plan.Ready, "ready");
            Monitor.Log($"Host: farm is up on {plan.Season} {plan.Day}, cabins {Game1.getFarm().buildings.Count}, taking connections.", LogLevel.Info);
        }

        // The host just stands in the farmhouse and stays well (or goes to the festival it's been told to).
        player.health = player.maxHealth;
        player.Stamina = player.MaxStamina;
        if (plan.Festival.Length > 0)
            HoldFestival();
        else if (Game1.activeClickableMenu is not null && Game1.activeClickableMenu is not TitleMenu)
            Game1.exitActiveMenu();
        // The day waits for the farmhand, and never ends.
        if (Game1.otherFarmers.Count == 0)
            waitedUntil = Game1.ticks + 120;
        if (plan.ClockFile.Length > 0 && File.Exists(plan.ClockFile))
        {
            string[] asked = File.ReadAllText(plan.ClockFile).Split(' ');
            File.Delete(plan.ClockFile);
            Game1.timeOfDay = int.Parse(asked[0]);
            Game1.gameTimeInterval = int.Parse(asked[1]);
            clockRuns = asked[2] == "run";
            // (The game itself tells the farmhands the time only as ten minutes go by.)
            Game1.netWorldState.Value.UpdateFromGame1();
            Monitor.Log($"Host: the clock is at {asked[0]} ({asked[2]}).", LogLevel.Info);
        }
        if (plan.WildFile.Length > 0 && File.Exists(plan.WildFile))
            TellOfWild(File.ReadAllText(plan.WildFile).Split(' '));
        if (clockRuns && Game1.timeOfDay < 2550)
        {
        }
        else if (Game1.ticks < waitedUntil || (plan.ClockStop > 0 && Game1.timeOfDay >= plan.ClockStop) || Game1.timeOfDay >= 2500)
            Game1.gameTimeInterval = 0;

        if (Game1.timeOfDay != lastTime)
        {
            lastTime = Game1.timeOfDay;
            Record();
        }
        if (plan.Crabs > 0)
            PlaceCrabs();
    }

    private readonly List<Action> wildUndo = new();

    private void TellOfWild(string[] asked)
    {
        File.Delete(plan.WildFile);
        List<JunimotoneLab.WildWorld.Grown> told;
        if (asked[0] == "grow")
        {
            foreach (Action undo in wildUndo)
                undo();
            wildUndo.Clear();
            // (Nothing but what this brings.)
            foreach ((GameLocation place, Point tile, _, string kind, _) in JunimotoneLab.WildWorld.WildThings())
            {
                var spot = new Vector2(tile.X, tile.Y);
                if (kind is "lying" or "buried")
                    place.objects.Remove(spot);
                else if (kind == "onion")
                    place.terrainFeatures.Remove(spot);
            }
            foreach (GameLocation place in Game1.locations)
            {
                foreach (StardewValley.TerrainFeatures.LargeTerrainFeature large in place.largeTerrainFeatures)
                {
                    if (large is StardewValley.TerrainFeatures.Bush bush)
                        bush.tileSheetOffset.Value = 0;
                }
            }
            JunimotoneLab.WildWorld.Grow(int.Parse(asked[1]), wildUndo, int.Parse(asked[5]));
            // ("... 517 25": and that many things buried where the farmhand is)
            if (asked.Length > 6)
                JunimotoneLab.WildWorld.Bury(Game1.getLocationFromName(asked[2]), new Point(int.Parse(asked[3]), int.Parse(asked[4])), int.Parse(asked[6]), wildUndo, int.Parse(asked[5]));
            told = JunimotoneLab.WildWorld.WhatGrows(Game1.getLocationFromName(asked[2]), new Point(int.Parse(asked[3]), int.Parse(asked[4])));
        }
        else
            told = JunimotoneLab.WildWorld.WildThings().ConvertAll(thing => new JunimotoneLab.WildWorld.Grown(thing.Place.NameOrUniqueName, thing.Tile, thing.Kind, thing.Id, true));
        File.WriteAllText(plan.WildFile + ".tmp", JsonConvert.SerializeObject(told));
        File.Move(plan.WildFile + ".tmp", plan.WildFile + ".out", overwrite: true);
        Monitor.Log($"Host: {asked[0]}: {told.Count} wild things.", LogLevel.Info);
    }

    /// <summary>The state of the world is the host's: the roads open, as they are for a farm that's past its first week and has been to the island.</summary>
    private static void OpenRoads()
    {
        foreach (string mail in new[] { "landslideDone", "Island_FirstParrot", "Island_Turtle", "willyBoatFixed" })
            Game1.player.mailReceived.Add(mail);
        if (Game1.getLocationFromName("Mountain") is Mountain mountain)
        {
            ((Netcode.NetBool)AccessTools.Field(typeof(Mountain), "landslide").GetValue(mountain)!).Value = false;
            ((Netcode.NetBool)AccessTools.Field(typeof(Mountain), "railroadAreaBlocked").GetValue(mountain)!).Value = false;
        }
        if (Game1.getLocationFromName("IslandSouth") is IslandSouth south)
            south.westernTurtleMoved.Value = true;
    }

    /// <summary>Put up a building on the last block of open ground there is (the farmhand's lab uses the first ones).</summary>
    private void Build(string type)
    {
        Farm farm = Game1.getFarm();
        xTile.Layers.Layer back = farm.map.GetLayer("Back"), walls = farm.map.GetLayer("Buildings");
        const int width = 9, height = 8;
        for (int y = back.LayerHeight - height - 3; y > 2; y--)
        {
            for (int x = back.LayerWidth - width - 3; x > 2; x--)
            {
                bool fits = true;
                for (int i = 0; i < width * height && fits; i++)
                {
                    int tx = x + i % width, ty = y + i / width;
                    fits = farm.doesTileHaveProperty(tx, ty, "Diggable", "Back") is not null && walls.Tiles[tx, ty] is null && farm.getBuildingAt(new Vector2(tx, ty)) is null;
                }
                if (!fits)
                    continue;
                var area = new Rectangle(x, y, width, height);
                foreach (Vector2 tile in new List<Vector2>(farm.objects.Keys))
                {
                    if (area.Contains((int)tile.X, (int)tile.Y))
                        farm.objects.Remove(tile);
                }
                foreach (Vector2 tile in new List<Vector2>(farm.terrainFeatures.Keys))
                {
                    if (area.Contains((int)tile.X, (int)tile.Y))
                        farm.terrainFeatures.Remove(tile);
                }
                bool built = farm.buildStructure(type, new Vector2(x + 1, y + 2), Game1.player, out Building house, magicalConstruction: true, skipSafetyChecks: true);
                // The game loads a new building the first time it's updated, which makes its inside anew and empty: have
                // that done now, as it is for every building of a saved farm, and not when a farmhand has moved things in.
                house?.load();
                Monitor.Log($"Host: a {type} at {x + 1},{y + 2}: {(built ? "built" : "couldn't be built")}.", LogLevel.Info);
                return;
            }
        }
        throw new InvalidOperationException($"No room on the farm for a {type}");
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

    private bool festivalEntered, festivalStarted;
    private int festivalGoSeen, festivalLastTake, festivalTaken;

    /// <summary>Go to the festival with the farmhand, start its contest, click through what's said, and (in an egg hunt) take eggs as a rival would.</summary>
    private void HoldFestival()
    {
        Event? fest = Game1.CurrentEvent is { isFestival: true } ev ? ev : null;
        if (fest is null)
        {
            if (festivalEntered || Game1.activeClickableMenu is ReadyCheckDialog)
                return;
            if (!Event.tryToLoadFestivalData(plan.Festival, out _, out _, out string place, out int start, out _))
                throw new InvalidOperationException($"The game has no festival '{plan.Festival}'");
            if (Game1.timeOfDay < start || Game1.getOnlineFarmers().Count < 2 || !Context.IsPlayerFree || Game1.fadeToBlack)
                return;
            festivalEntered = true;
            Game1.weatherIcon = 1;
            Game1.whereIsTodaysFest = place;
            Monitor.Log($"Host: going to the festival in {place}.", LogLevel.Info);
            Game1.warpFarmer(place, 20, 20, 2);
            return;
        }

        // What's said is clicked through, as a player would.
        if (Game1.activeClickableMenu is DialogueBox box && Game1.ticks % 20 == 0 && !box.transitioning)
            box.receiveLeftClick(0, 0);

        // The contest starts when the farmhand's lab says it's standing in the festival too.
        if (!festivalStarted && fest.playerControlSequence && plan.Go.Length > 0 && File.Exists(plan.Go))
        {
            if (festivalGoSeen == 0)
                festivalGoSeen = Game1.ticks;
            if (Game1.ticks - festivalGoSeen > 180 && Game1.activeClickableMenu is null)
            {
                festivalStarted = true;
                var host = AccessTools.Field(typeof(Event), "festivalHost")?.GetValue(fest) as NPC;
                Monitor.Log("Host: starting the contest.", LogLevel.Info);
                fest.answerDialogueQuestion(host, "yes");
            }
        }

        // A rival in the egg hunt: the egg nearest the farmhand, every so often.
        if (plan.Take > 0 && fest.playerControlSequence && fest.playerControlSequenceID == "eggHunt" && fest.festivalTimer > 0
            && fest.festivalProps.Count > 0 && Game1.ticks - festivalLastTake >= plan.Take)
        {
            festivalLastTake = Game1.ticks;
            // (The egg nearest the host itself, which then stands beside it: a player going from egg to egg.)
            FieldInfo bounds = AccessTools.Field(typeof(Prop), "boundingRect");
            Prop? nearest = null;
            float best = float.PositiveInfinity;
            foreach (Prop prop in fest.festivalProps)
            {
                float far = Vector2.Distance(((Rectangle)bounds.GetValue(prop)!).Center.ToVector2(), Game1.player.getStandingPosition());
                if (far < best)
                {
                    best = far;
                    nearest = prop;
                }
            }
            if (nearest is null)
                return;
            // (What the game does when a player presses the action button on an egg.)
            var box2 = (Rectangle)bounds.GetValue(nearest)!;
            Game1.player.Position = new Vector2(box2.X, box2.Y + 64);
            Game1.player.festivalScore++;
            fest.festivalProps.Remove(nearest);
            Game1.player.team.FestivalPropsRemoved(box2);
            festivalTaken++;
            Monitor.Log($"Host: took the egg at {box2.X / 64},{box2.Y / 64} ({festivalTaken} so far).", LogLevel.Info);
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
