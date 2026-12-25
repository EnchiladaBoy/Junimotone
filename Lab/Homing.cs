using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Newtonsoft.Json;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Characters;
using StardewValley.Extensions;
using StardewValley.Locations;
using StardewValley.Menus;
using StardewValley.Monsters;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;
using xTile.Layers;

namespace JunimotoneLab;

/// <summary>
/// Scenarios for the way-home safeguard. <c>"Kind": "ways"</c> walks nowhere: it writes down every place in
/// the game, its warps, and every tile whose map property could take the farmer somewhere, so that no way
/// out is forgotten.
/// <para>
/// <c>"Kind": "home"</c> puts the farmer somewhere in the evening and leaves the rest to the safeguard. The
/// clock runs as it does for anyone; the lab only sets it (to a little before the safeguard will say it's
/// time, or to the time the scenario gives). Nothing tells the safeguard to go: it has to notice by itself,
/// get the farmer home and have them there before 2am. The lab writes down when it set off, when the farmer
/// was home, and what happened in between.
/// </para>
/// <para>Where the farmer starts (<c>From</c>): what the walk scenarios know ("Town&lt;Beach", "Farm"), or
/// "any:Town" (some tile a player could have walked to, picked by the seed), "mine:45", "volcano:5", or
/// "water:Beach" (at the water's edge, facing it).</para>
/// <para>What can happen on the way (<c>Act</c>, as "what@when", with several separated by commas). When is
/// a number of ticks from the start, or from setting off with a + before it, or from the notice with an n:
/// <c>esc@+90</c>, <c>hurt@+90</c>, <c>event@+90:200</c> (a cutscene for so long), <c>menu@+90:200</c>,
/// <c>message@+90</c>, <c>question@+90</c>, <c>steer@+90:60</c>, <c>key@n60:F3</c> (a real key), <c>shot@+90:name</c>,
/// <c>block@+90</c> (boulders in the doorway the farmer is walking to), <c>ring@0</c> (stones all round the
/// house's door), <c>monsters@+60</c> (slimes on the farm, on the way to the house), <c>carry@+90:Town&lt;Beach</c> (the farmer is somewhere else all at once).</para>
/// </summary>
internal sealed partial class LabEntry
{
    private bool IsWays => scenario.Kind.Equals("ways", StringComparison.OrdinalIgnoreCase);

    private void RunWays()
    {
        Utility.ForEachLocation(location =>
        {
            var tiles = new List<string>();
            foreach ((string layer, string property) in new[] { ("Back", "TouchAction"), ("Buildings", "Action") })
            {
                Layer? tileLayer = location.map?.GetLayer(layer);
                if (tileLayer is null)
                    continue;
                for (int y = 0; y < tileLayer.LayerHeight; y++)
                {
                    for (int x = 0; x < tileLayer.LayerWidth; x++)
                    {
                        string? value = location.doesTileHaveProperty(x, y, property, layer);
                        if (value is not null)
                            tiles.Add($"{property} {x},{y} {value}");
                    }
                }
            }
            var line = new Dictionary<string, object?>
            {
                ["place"] = location.NameOrUniqueName,
                ["type"] = location.GetType().Name,
                ["size"] = $"{location.map?.Layers[0].LayerWidth}x{location.map?.Layers[0].LayerHeight}",
                ["outdoors"] = location.IsOutdoors,
                ["warps"] = location.warps.Where(w => !w.npcOnly.Value).Select(w => $"{w.X},{w.Y}>{w.TargetName}:{w.TargetX},{w.TargetY}").ToList(),
                ["doors"] = location.doors.Pairs.Select(p => $"{p.Key.X},{p.Key.Y}>{p.Value}").ToList(),
                ["tiles"] = tiles,
            };
            File.AppendAllText(plan.Out, JsonConvert.SerializeObject(line) + "\n");
            return true;
        });
        Monitor.Log("Lab: every way written down.", LogLevel.Info);
        phase = Phase.Between;
        waitUntil = Game1.ticks + 30;
    }

    /*********
    ** The way home itself
    *********/
    private bool IsHome => scenario.Kind.Equals("home", StringComparison.OrdinalIgnoreCase);

    private static Type HomePilotType => AccessTools.TypeByName("Junimotone.Homing.HomePilot") ?? throw new InvalidOperationException("Junimotone has no way-home safeguard");
    private static object HomePilotNow => AccessTools.Property(HomePilotType, "Instance")!.GetValue(null) ?? throw new InvalidOperationException("The way-home safeguard isn't running");
    private static string HomeStage => AccessTools.Property(HomePilotType, "StageHere")!.GetValue(HomePilotNow)!.ToString()!;

    private enum HomeStep { Settling, Learning, Going, Over }

    private HomeStep homeStep;
    private string homeFrom = "", homeWas = "", homeEndNote = "";
    private Point homeLand;
    private GameLocation? homePlace;
    private int homeGoTick, homeNoticeTick, homeOverAt, homeLearnUntil, homeMoney, homeDay, homeLowest, homeMenuUntil, homeEventUntil, homeShotAt, homeStarts;
    private float homeWalked, homeLeft, homeLeftAtNotice;
    private bool homeAgainDone, homePassedOut;
    private Vector2 homeLast;
    private GameLocation? homeLastPlace;
    private readonly List<string> homeLog = new(), homeNotes = new(), homeSaid = new(), homeTrail = new();
    private readonly List<(GameLocation Place, Vector2 Tile)> homeBlocks = new();
    private Dictionary<string, object?>? homeFirst;

    private void TravelToHomeCase()
    {
        if (!Joined)
        {
            SkipEveryEvent();
            Game1.timeOfDay = 1200;
            if (scenario.Date.Length > 0)
            {
                string[] date = scenario.Date.Split(' ');
                Game1.season = Enum.Parse<Season>(date[0], ignoreCase: true);
                Game1.dayOfMonth = int.Parse(date[1]);
            }
            else
            {
                Game1.season = Season.Spring;
                Game1.dayOfMonth = 5;
            }
            Game1.UpdatePassiveFestivalStates();
            foreach (string mail in new[] { "ccBoilerRoom", "ccCraftsRoom", "landslideDone" })
            {
                if (scenario.Rails)
                    Game1.player.mailReceived.Add(mail);
                else if (mail == "ccBoilerRoom")
                    Game1.player.mailReceived.Remove(mail);
            }
            // (With the rides goes the parrots' bridge at the bottom of the volcano: the short way out of the crater.)
            if (scenario.Rails)
                Game1.player.mailReceived.Add("Island_VolcanoBridge");
            else
                Game1.player.mailReceived.Remove("Island_VolcanoBridge");
            // (The island's roads are open to someone who gets about on it.)
            Game1.player.mailReceived.Add("Island_FirstParrot");
            Game1.player.mailReceived.Add("Island_Turtle");
            if (Game1.getLocationFromName("IslandSouth") is IslandSouth south)
                south.westernTurtleMoved.Value = true;
            // (And so are the valley's: the beach's bridge mended, the log chopped, the railroad and the caves open.)
            if (Game1.getLocationFromName("Beach") is Beach { bridgeFixed.Value: false } beach)
                Beach.fixBridge(beach);
            if (Game1.getLocationFromName("IslandNorth") is IslandNorth north)
                north.caveOpened.Value = north.bridgeFixed.Value = true;
            // (The dig site fills with stones the first time anyone sets foot there. This farmer has been, and came through to the cave.)
            Game1.player.mailReceived.Add("ISLAND_NORTH_DIGSITE_LOAD");
            Game1.player.mailReceived.Add("safariGuyIntro");
            if (Game1.getLocationFromName("IslandNorth") is { } dig)
            {
                foreach (Vector2 stone in dig.objects.Keys.Where(tile => tile.X is >= 4 and < 26 && tile.Y is >= 47 and < 67).ToList())
                    dig.objects.Remove(stone);
            }
            // (A new farm is strewn with rocks and trees. Whoever is in the greenhouse or the cave has cleared a path to it.)
            Farm home = Game1.getFarm();
            Point front = home.GetMainFarmHouseEntry();
            foreach (Building building in home.buildings)
            {
                if (building.GetIndoorsName() != "Greenhouse")
                    continue;
                Point glass = building.getPointForHumanDoor();
                ClearGround(home, glass.X - 1, glass.Y + 1, front.X - glass.X + 2, 3);
                ClearGround(home, front.X - 1, Math.Min(glass.Y, front.Y) + 1, 3, Math.Abs(glass.Y - front.Y) + 3);
            }
            // (And to the road north, by the backwoods.)
            ClearGround(home, 39, 0, 4, front.Y + 3);
            ClearGround(home, 39, front.Y + 1, front.X - 39 + 2, 3);
            if (Game1.getLocationFromName("FarmCave") is { } cave && cave.warps.Count > 0)
                ClearGround(home, cave.warps[0].TargetX - 1, cave.warps[0].TargetY, 3, Math.Max(1, front.Y + 3 - cave.warps[0].TargetY));
            if (Game1.getLocationFromName("Railroad") is Railroad railroad)
                railroad.witchStatueGone.Value = true;
            // (Those who keep others out have stepped aside, as they do for good once the farmer is let past.)
            Game1.getLocationFromName("SandyHouse")?.characters.RemoveWhere(npc => npc.Name == "Bouncer");
            Game1.getLocationFromName("WitchSwamp")?.characters.RemoveWhere(npc => npc.Name == "Henchman");
            Game1.player.mailReceived.Add("henchmanGone");
            Game1.player.mailReceived.Add("witchStatueGone");
            Game1.player.hasClubCard = true;
            // (The game changes a place's map when someone walks in: as it is for a farmer who has been about today.)
            if (!scenario.JustLoaded)
            {
                (Game1.getLocationFromName("IslandWest") as IslandWest)!.farmhouseRestored.Value = scenario.IslandHouse;
                foreach (string changed in new[] { "IslandNorth", "Railroad", "WitchSwamp", "IslandWest" })
                    Game1.getLocationFromName(changed)?.MakeMapModifications();
            }
            Game1.getLocationFromName("Forest")?.resourceClumps.Clear();
            // (And whoever is in the secret woods came by the one gap in the forest's trees that leads to them, which overnight
            // weeds and twigs can close: they cut their way through.)
            if (Game1.getLocationFromName("Forest") is { } forest)
            {
                foreach (Vector2 litter in forest.objects.Keys.Where(tile => tile.X is >= 3 and < 24 && tile.Y is >= 4 and < 17).ToList())
                    forest.objects.Remove(litter);
            }
            Utility.ForEachVillager(npc =>
            {
                if (!Game1.player.friendshipData.ContainsKey(npc.Name))
                    Game1.player.friendshipData.Add(npc.Name, new Friendship());
                Game1.player.friendshipData[npc.Name].Points = scenario.Stranger ? 0 : 750;
                Game1.player.mailReceived.Remove("doorUnlock" + npc.Name);
                return true;
            });
            if (Game1.getLocationFromName("Mountain") is Mountain mountain)
            {
                ((Netcode.NetBool)AccessTools.Field(typeof(Mountain), "landslide").GetValue(mountain)!).Value = !scenario.Rails && scenario.Landslide;
                ((Netcode.NetBool)AccessTools.Field(typeof(Mountain), "railroadAreaBlocked").GetValue(mountain)!).Value = false;
            }
            if (Game1.getLocationFromName("IslandWest") is IslandWest west)
                west.farmhouseRestored.Value = scenario.IslandHouse;
        }
        else
        {
            SkipEveryEvent();
            AskForClock(scenario.StartTime > 0 ? scenario.StartTime : 1800, 0, run: false);
        }
        // The backpack: what the scenario gives and nothing else.
        Farmer player = Game1.player;
        if (player.isRidingHorse())
            player.mount.dismount();
        if (player.UsingTool)
            player.completelyStopAnimatingOrDoingAction();
        for (int i = 0; i < player.Items.Count; i++)
            player.Items[i] = null;
        int slot = 0;
        foreach (string entry in scenario.Give.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] parts = entry.Split('*');
            player.Items[slot++] = ItemRegistry.Create(parts[0], parts.Length > 1 ? int.Parse(parts[1]) : 1);
        }
        for (int i = 0; scenario.State.Contains("bags") && i < player.Items.Count; i++)
            player.Items[i] ??= ItemRegistry.Create("(O)388", 999);
        player.CurrentToolIndex = 0;
        homeOverAt = 0;
        foreach (Action back in homeStrewn)
            back();
        homeStrewn.Clear();
        if (scenario.Open)
            OpenTheFarm();
        if (scenario.State == "south")
        {
            // The farm's way in from the forest, walled off a few tiles in.
            foreach (Warp warp in Game1.RequireLocation("Forest").warps.Where(warp => warp.TargetName == "Farm"))
            {
                for (int x = warp.TargetX - 4; x <= warp.TargetX + 4; x++)
                {
                    for (int y = warp.TargetY - 4; y <= warp.TargetY + 1; y++)
                    {
                        if (y < warp.TargetY - 1)
                            Boulder(Game1.getFarm(), new Vector2(x, y));
                    }
                }
            }
        }
        if (scenario.State.StartsWith("ring"))
            RingTheHouse(scenario.State.EndsWith("island"));

        homeFrom = scenario.From;
        homePlace = null;
        string[] from = homeFrom.Split(':', 2);
        switch (from[0])
        {
            case "mine":
                if (!Joined && Game1.currentLocation is not MineShaft)
                    MineShaft.clearActiveMines();
                Game1.stats.DaysPlayed = (uint)(20 + scenario.Seed);
                Game1.enterMine(int.Parse(from[1]));
                return;
            case "volcano":
                ClimbVolcano(int.Parse(from[1].Split(' ')[0]), shortcut: from[1].EndsWith("shortcut"));
                return;
            case "any":
            case "water":
                if (from[1] == "Caldera")
                    ClimbVolcano(9, shortcut: false, stay: true, cool: !scenario.Rails);
                homePlace = Game1.RequireLocation(from[1]);
                List<Point> landings = Landings(homePlace);
                // (The mine's far end is only come to over the quarry's bridge, and the farm's strewn corners only by clearing them.)
                if (from[1] == "Mine" && !scenario.Rails)
                    landings.RemoveAll(tile => tile.X > 40);
                homeLand = from[1] == "Farm" ? Game1.getFarm().GetMainFarmHouseEntry() : homePlace is FarmHouse rooms ? rooms.getEntryLocation() : landings[new Random(scenario.Seed * 31 + 7).Next(landings.Count)];
                break;
            default:
                (homePlace, homeLand) = Where(homeFrom, null);
                break;
        }
        if (!ReferenceEquals(Game1.currentLocation, homePlace))
            Game1.warpFarmer(homePlace.NameOrUniqueName, homeLand.X, homeLand.Y, 2);
        else
            player.Position = new Vector2(homeLand.X * 64f, homeLand.Y * 64f);
    }

    private bool HomeCaseInPlace()
    {
        if (Game1.CurrentEvent is not null)
        {
            Game1.CurrentEvent.skipEvent();
            return false;
        }
        if (Joined && Game1.timeOfDay != (scenario.StartTime > 0 ? scenario.StartTime : 1800))
            return false;
        string[] from = homeFrom.Split(':', 2);
        return from[0] switch
        {
            "mine" => Game1.currentLocation is MineShaft mine && mine.mineLevel == int.Parse(from[1]),
            "volcano" => Game1.currentLocation is VolcanoDungeon level && level.level.Value == int.Parse(from[1].Split(' ')[0]),
            // (By name: a farmhand's game is sent its own copy of a place on the way in.)
            _ => Game1.currentLocation?.NameOrUniqueName == homePlace?.NameOrUniqueName,
        };
    }

    /// <summary>The volcano as someone leaves it behind them on the way up: the lava they crossed cooled, the gates open. (By the shortcut, only the floor it comes out on.)</summary>
    private static void ClimbVolcano(int to, bool shortcut, bool stay = false, bool cool = true)
    {
        VolcanoDungeon.ClearAllLevels();
        for (int floor = shortcut ? to : 0; floor <= to; floor++)
        {
            VolcanoDungeon level = VolcanoDungeon.GetLevel(VolcanoDungeon.GetLevelName(floor));
            for (int x = 0; x < level.map.Layers[0].LayerWidth; x++)
            {
                for (int y = 0; cool && y < level.map.Layers[0].LayerHeight; y++)
                {
                    if (level.waterTiles is not null && level.waterTiles[x, y])
                        level.OnCoolLavaEvent(new Point(x, y));
                }
            }
            foreach (DwarfGate gate in level.dwarfGates)
                gate.OpenGate();
            // (And the rocks that were in the way broken.)
            level.objects.Clear();
            if (shortcut)
                ((Netcode.NetBool)AccessTools.Field(typeof(VolcanoDungeon), "shortcutOutUnlocked").GetValue(level)!).Value = true;
        }
        if (!stay)
            Game1.warpFarmer(VolcanoDungeon.GetLevelName(to), 0, 1, 2);
    }

    private static void SkipEveryEvent()
    {
        Utility.ForEachLocation(location =>
        {
            try
            {
                if (location.TryGetLocationEvents(out _, out Dictionary<string, string> events))
                {
                    foreach (string key in events.Keys)
                        Game1.player.eventsSeen.Add(key.Split('/')[0]);
                }
            }
            catch (Exception)
            {
                // no events there
            }
            return true;
        });
    }

    /// <summary>Every tile a way into a place lands on, straight from the game's own warps and doors (not from what the mod makes of them).</summary>
    private static List<Point> Landings(GameLocation place)
    {
        var tiles = new List<Point>();
        Utility.ForEachLocation(other =>
        {
            // (Down from the summit is only for a farm that's got everything: until then that ledge is walled off.)
            if (other is Summit)
                return true;
            foreach (Warp warp in other.warps)
            {
                if (!warp.npcOnly.Value && warp.TargetName == place.NameOrUniqueName)
                    tiles.Add(new Point(warp.TargetX, warp.TargetY));
            }
            foreach (KeyValuePair<Point, string> door in other.doors.Pairs)
            {
                if (door.Value == place.NameOrUniqueName && other.getWarpFromDoor(door.Key, Game1.player) is Warp through)
                    tiles.Add(new Point(through.TargetX, through.TargetY));
            }
            return true;
        });
        if (tiles.Count == 0)
        {
            // Beside the door out.
            foreach (Point door in place.doors.Keys)
                tiles.Add(new Point(door.X, door.Y + 1));
        }
        if (tiles.Count == 0)
        {
            // Nothing leads in that the game lists (the desert, by bus; the island, by boat): beside its own ways out, then.
            foreach (Warp warp in place.warps)
            {
                for (int i = 0; i < 9; i++)
                {
                    var tile = new Point(warp.X + i % 3 - 1, warp.Y + i / 3 - 1);
                    if (place.isTileOnMap(tile.X, tile.Y) && place.isTilePassable(new xTile.Dimensions.Location(tile.X, tile.Y), Game1.viewport))
                        tiles.Add(tile);
                }
            }
        }
        if (tiles.Count == 0)
        {
            foreach ((string name, int x, int y) in new[] { ("Desert", 18, 27), ("DesertFestival", 18, 27), ("IslandSouth", 21, 43), ("MovieTheater", 13, 15) })
            {
                if (name == place.NameOrUniqueName)
                    tiles.Add(new Point(x, y));
            }
        }
        if (tiles.Count == 0)
            throw new InvalidOperationException($"The lab knows no way into {place.NameOrUniqueName}");
        return tiles;
    }

    /// <summary>Every tile the farmer can walk to from where they stand, by the game's own collision test (not the mod's idea of what's open).</summary>
    private static List<Point> WalkedTo(GameLocation place, Farmer player)
    {
        Point start = player.TilePoint;
        Rectangle box = player.GetBoundingBox();
        var seen = new HashSet<Point> { start };
        var queue = new Queue<Point>();
        queue.Enqueue(start);
        var tiles = new List<Point>();
        while (queue.Count > 0)
        {
            Point at = queue.Dequeue();
            if (place.isTileOnMap(at.X, at.Y) && !place.warps.Any(w => w.X == at.X && w.Y == at.Y) && place.doesTileHaveProperty(at.X, at.Y, "TouchAction", "Back") is null)
                tiles.Add(at);
            foreach ((int dx, int dy) in new[] { (0, -1), (1, 0), (0, 1), (-1, 0) })
            {
                var next = new Point(at.X + dx, at.Y + dy);
                if (!place.isTileOnMap(next.X, next.Y) || seen.Contains(next))
                    continue;
                seen.Add(next);
                Rectangle there = box;
                there.Offset((next.X - start.X) * 64, (next.Y - start.Y) * 64);
                if (!place.isCollidingPosition(there, Game1.viewport, true, 0, false, player))
                    queue.Enqueue(next);
            }
        }
        return tiles;
    }

    private void BeginHomeCase()
    {
        Farmer player = Game1.player;
        object config = Config;
        foreach (string part in new[] { "Home", "Mining", "Farming" })
        {
            PropertyInfo settingsOf = AccessTools.Property(config.GetType(), part)!;
            settingsOf.SetValue(config, Activator.CreateInstance(settingsOf.PropertyType));
        }
        var settings = new Dictionary<string, string>(plan.Config);
        foreach (var pair in scenario.Config)
            settings[pair.Key] = pair.Value;
        settings["Test.StockMeadow"] = "false";
        // (Nobody is kept alive here: a safeguard that gets the farmer killed isn't one.)
        settings.TryAdd("Test.NoDeath", "false");
        settings.TryAdd("AutoFishing", "true");
        foreach (var pair in settings)
            SetConfig(pair.Key, pair.Value);

        if (Game1.activeClickableMenu is not null)
            Game1.exitActiveMenu();
        player.CanMove = true;
        player.setRunning(true, force: true);
        player.exhausted.Value = false;
        player.health = player.maxHealth;
        player.Stamina = player.MaxStamina;
        player.ClearBuffs();
        Game1.options.autoRun = !scenario.State.Contains("walks");
        Game1.options.gamepadControls = scenario.Pad;

        GameLocation place = Game1.currentLocation;
        homeNotes.Clear();
        string[] from = homeFrom.Split(':', 2);
        if (from[0] is "any" or "water")
        {
            player.Position = new Vector2(homeLand.X * 64f, homeLand.Y * 64f);
            // (A way in that isn't open in this game, like a shortcut nobody has paid for, lands in a corner with no way on: there are others.)
            List<Point> spots = WalkedTo(place, player);
            foreach (Point other in Landings(place).Distinct().Take(12))
            {
                player.Position = new Vector2(other.X * 64f, other.Y * 64f);
                List<Point> more = WalkedTo(place, player);
                // (Or in one that this farm's trees and stones happen to have closed off: nobody can be brought home from there.)
                if ((spots.Count < 30 && more.Count > spots.Count * 2) || more.Count > spots.Count * 10)
                    spots = more;
            }
            var pick = new Random(scenario.Seed * 7919 + 11);
            if (from[0] == "water")
                spots = spots.Where(at => FacingWater(place, at) >= 0).ToList();
            if (spots.Count == 0)
                throw new InvalidOperationException($"Nowhere to stand in {place.NameOrUniqueName} from {homeLand}");
            Point spot = spots[pick.Next(spots.Count)];
            homeNotes.Add($"{spots.Count} tiles to pick from");
            player.Position = new Vector2(spot.X * 64f, spot.Y * 64f);
            player.faceDirection(from[0] == "water" ? FacingWater(place, spot) : pick.Next(4));
        }
        homePlace = place;
        homeLand = player.TilePoint;

        homeLog.Clear();
        homePace.Clear();
        clockStepped = false;
        homeSaid.Clear();
        homeTrail.Clear();
        Game1.hudMessages.Clear();
        AccessTools.Method(HomePilotType, "Reset")!.Invoke(HomePilotNow, null);
        Action<string>? log = scenario.Verbose ? line => homeLog.Add($"{Game1.ticks - scenarioStart,5} {Game1.timeOfDay} {line}") : null;
        AccessTools.Property(HomePilotType, "Log")!.SetValue(null, log);
        AccessTools.Property(WalkPilotType, "Log")!.SetValue(null, log);
        AccessTools.Property(PilotType, "Log")?.SetValue(null, log);

        homeStep = HomeStep.Settling;
        homeWas = "Watch";
        homeEndNote = "";
        homeGoTick = homeNoticeTick = homeMenuUntil = homeEventUntil = homeShotAt = homeStarts = 0;
        homeWalked = homeLeft = homeLeftAtNotice = 0f;
        homeAgainDone = homePassedOut = false;
        homeFirst = null;
        homeMoney = player.Money;
        homeDay = Game1.dayOfMonth;
        homeLowest = player.health;
        homeSlowest = 0f;
        homeHeaviest = default;
        homeMaps.Clear();
        homeTwins = scenario.Maps > 0 ? new() : null;
        homeLast = player.Position;
        homeLastPlace = place;
        walkKeyUp = 0;
        scenarioStart = Game1.ticks;
        phase = Phase.Running;
        SetState(player, place);
    }

    /// <summary>Which way a farmer on a tile has fishing water in front of them, or -1.</summary>
    private static int FacingWater(GameLocation place, Point at)
    {
        for (int i = 0; i < 4; i++)
        {
            (int dx, int dy) = i switch { 0 => (0, -1), 1 => (1, 0), 2 => (0, 1), _ => (-1, 0) };
            if (Enumerable.Range(1, 5).All(n => place.isTileFishable(at.X + dx * n, at.Y + dy * n) || (n == 1 && place.isTileOnMap(at.X + dx, at.Y + dy))) && place.isTileFishable(at.X + dx * 4, at.Y + dy * 4))
                return i;
        }
        return -1;
    }

    private void SetState(Farmer player, GameLocation place)
    {
        foreach (string state in scenario.State.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            switch (state)
            {
                case "tired":
                    player.Stamina = 0f;
                    player.exhausted.Value = true;
                    break;
                case "coffee":
                    player.applyBuff("drink");
                    var coffee = new StardewValley.Buff("lab_coffee", duration: 60000, effects: new StardewValley.Buffs.BuffEffects { Speed = { 1f } });
                    player.applyBuff(coffee);
                    break;
                case "riding":
                    var horse = new Horse(Guid.NewGuid(), player.TilePoint.X, player.TilePoint.Y) { Name = "Lab", displayName = "Lab" };
                    horse.ownerId.Value = player.UniqueMultiplayerID;
                    horse.currentLocation = place;
                    place.characters.Add(horse);
                    horse.checkAction(player, place);
                    break;
                case "sitting":
                    MapSeat? seat = place.mapSeats.OrderBy(s => Vector2.Distance(s.tilePosition.Value, player.Tile)).FirstOrDefault();
                    if (seat is null)
                        homeNotes.Add("no seat here");
                    else
                    {
                        player.Position = seat.tilePosition.Value * 64f + new Vector2(0f, 64f);
                        player.BeginSitting(seat);
                    }
                    break;
                case "fishing":
                    HoldWeapon(player, scenario.Rod);
                    player.BeginUsingTool();
                    break;
                case "bags":
                case "walks":
                case "ring":
                case "ring:island":
                case "south":
                    break;
                default:
                    throw new InvalidOperationException($"The lab doesn't know how to be '{state}'");
            }
        }
        string[] busy = scenario.Busy.Split(':', 2);
        switch (busy[0])
        {
            case "":
                break;
            case "farm":
                AccessTools.Method(PilotOf("Junimotone.Farming.FarmPilot", out object farm), "Toggle")!.Invoke(farm, null);
                homeNotes.Add($"chores {(FarmActive ? "on" : "didn't start")}");
                break;
            case "mine":
                AccessTools.Method(PilotType, "Start")!.Invoke(Pilot, null);
                homeNotes.Add($"descent {(MiningNow ? "on" : "didn't start")}");
                break;
            case "walk":
                AccessTools.Method(WalkPilotType, "Start", new[] { typeof(string), typeof(long), typeof(string) })!.Invoke(WalkPilotNow, new object?[] { busy[1], 0L, busy[1] });
                homeNotes.Add($"walk {(WalkActive ? "on" : "didn't start")}");
                break;
        }
    }

    private static Type PilotOf(string name, out object instance)
    {
        Type type = AccessTools.TypeByName(name);
        instance = AccessTools.Property(type, "Instance")!.GetValue(null)!;
        return type;
    }

    private static bool MiningNow => (bool)AccessTools.Property(PilotType, "ActiveHere")!.GetValue(null)!;

    /// <summary>What the safeguard makes of the way home from here: by what, the ticks at the quickest, and the ticks it allows for.</summary>
    private static (string By, float Quickest, float Allowed, float OnFoot)? HomeEstimate()
    {
        object? trip = AccessTools.Property(HomePilotType, "Estimate")!.GetValue(HomePilotNow);
        return trip is null ? null : TripOf(trip);
    }

    private static (string By, float Quickest, float Allowed, float OnFoot) TripOf(object trip)
    {
        object Get(string name) => AccessTools.Property(trip.GetType(), name)!.GetValue(trip)!;
        return (Get("Way").ToString()!, (float)Get("Quickest"), (float)Get("Allowed"), (float)Get("OnFoot"));
    }

    private const float TicksInTen = 438f;

    /// <summary>
    /// Every tile of every place on the map of the way home that the game would let the farmer onto and the mod
    /// keeps off, with what's on it: each has to have its reason.
    /// </summary>
    private void Audit(Farmer player)
    {
        object run = RunOf(HomePilotType, HomePilotNow);
        object map = AccessTools.Field(run.GetType(), "Now")!.GetValue(run) ?? throw new InvalidOperationException("no map yet");
        var names = ((System.Collections.IEnumerable)AccessTools.Property(AccessTools.Field(map.GetType(), "Ways")!.GetValue(map)!.GetType(), "All")!.GetValue(AccessTools.Field(map.GetType(), "Ways")!.GetValue(map))!).Cast<object>()
            .Select(way => (string)AccessTools.Property(way.GetType(), "From")!.GetValue(way)!).Distinct().ToList();
        AccessTools.Method(AccessTools.Field(run.GetType(), "Grounds")!.FieldType, "Clear")!.Invoke(AccessTools.Field(run.GetType(), "Grounds")!.GetValue(run), null);
        int tiles = 0, places = 0;
        foreach (string name in names)
        {
            GameLocation place = Game1.getLocationFromName(name);
            if (place?.map is null)
                continue;
            // (What the game changes about a place as someone walks in.)
            place.MakeMapModifications();
            object grid = AccessTools.Method(HomePilotType, "Ground")!.Invoke(null, new object[] { run, name, player })!;
            MethodInfo open = AccessTools.Method(grid.GetType(), "IsOpen")!;
            places++;
            var why = new Dictionary<string, List<string>>();
            for (int y = 0; y < place.map.Layers[0].LayerHeight; y++)
            {
                for (int x = 0; x < place.map.Layers[0].LayerWidth; x++)
                {
                    var box = new Rectangle(x * 64 + 1, y * 64 + 1, 62, 62);
                    if (place.isCollidingPosition(box, Game1.viewport, true, 0, false, player, pathfinding: false, skipCollisionEffects: true))
                        continue;
                    tiles++;
                    if ((bool)open.Invoke(grid, new object[] { x, y })!)
                        continue;
                    var tile = new Vector2(x, y);
                    string what = place.isCollidingWithWarpOrDoor(box, player) is not null ? "a way out"
                        : place.doesTileHaveProperty(x, y, "TouchAction", "Back") is string does ? $"touch {does.Split(' ')[0]}"
                        : place.objects.TryGetValue(tile, out StardewValley.Object thing) ? $"object {thing.Name}"
                        : place.terrainFeatures.TryGetValue(tile, out TerrainFeature grown) ? $"growing {grown.GetType().Name}"
                        : place.largeTerrainFeatures.Any(f => f.getBoundingBox().Intersects(box)) ? "a bush"
                        : place.map.RequireLayer("Buildings").Tiles[x, y] is not null ? "a tile on the walls' layer"
                        : "nothing";
                    if (!why.TryGetValue(what, out List<string>? at))
                        why[what] = at = new List<string>();
                    at.Add($"{x},{y}");
                }
            }
            foreach (var pair in why)
                homeLog.Add($"audit {name}: {pair.Value.Count} kept off for {pair.Key}: {string.Join(" ", pair.Value.Take(8))}");
        }
        homeLog.Add($"audit: {tiles} open tiles in {places} places");
    }

    private int clockWas, clockSince;
    private bool clockStepped;

    /// <summary>How many of this game's ticks each ten minutes on the clock took. (In co-op the other copy of the game keeps the clock, so the two have to run equally fast for a case to say anything.)</summary>
    private readonly List<int> homePace = new();

    /// <summary>The longest the mod took over the way home in one tick, in this case.</summary>
    private float homeSlowest;

    /// <summary>The slowest call to work out the way home, as the lab clocks it: how long it lasted, how much of that this thread was really at work, and how often memory was tidied up in it.</summary>
    private static (double Ms, double Busy, int Tidied) homeHeaviest;

    [StructLayout(LayoutKind.Sequential)]
    private struct Moment
    {
        public long Seconds, Nanoseconds;
    }

    [DllImport("libc", EntryPoint = "clock_gettime")]
    private static extern int ReadClock(int clock, out Moment moment);

    /// <summary>This thread's own time on the processor, in ms: it stands still while the computer is busy with something else. (-1 where the lab can't tell.)</summary>
    private static double BusyMs() => OperatingSystem.IsLinux() && ReadClock(3, out Moment moment) == 0 ? moment.Seconds * 1000.0 + moment.Nanoseconds / 1e6 : -1;

    private static void BeforeGrow(out (long Began, double Busy, int Tidied) __state) =>
        __state = (System.Diagnostics.Stopwatch.GetTimestamp(), BusyMs(), GC.CollectionCount(0));

    private static void AfterGrow((long Began, double Busy, int Tidied) __state)
    {
        double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - __state.Began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        if (ms > homeHeaviest.Ms)
            homeHeaviest = (ms, BusyMs() - __state.Busy, GC.CollectionCount(0) - __state.Tidied);
        if (homeTwins is null || ms < 0.05)
            return;
        // Just as long again of doing nothing but read the clock: when that's late too, it's the computer that was held up.
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        double idle, enough = Math.Min(ms, 2);
        do
            idle = (System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        while (idle < enough);
        homeTwins.Add((ms, idle));
    }

    /// <summary>With <see cref="Scenario.Maps"/>: how long each tick's share of the map took, and the idle loop after it.</summary>
    private static List<(double Mod, double Idle)>? homeTwins;

    /// <summary>The slowest tick of each time the map was made.</summary>
    private readonly List<float> homeMaps = new();

    /// <summary>
    /// Whether the map needn't be made again. A frame that took long may be the mod's doing or the computer's, which stops
    /// for a moment now and then with this many games on it. What's slow in the mod is slow every time: so the map is made
    /// afresh, and the best of up to four counts.
    /// </summary>
    private bool MapSettled()
    {
        object run = RunOf(HomePilotType, HomePilotNow);
        object tally = AccessTools.Property(HomePilotType, "Report")!.GetValue(HomePilotNow)!;
        homeMaps.Add(homeSlowest);
        bool again = scenario.Maps > 0 ? homeMaps.Count < scenario.Maps : homeSlowest > 25f && homeMaps.Count < 4;
        AccessTools.Field(tally.GetType(), "SlowestMs")!.SetValue(tally, 0f);
        homeSlowest = again ? 0f : homeMaps.Min();
        if (!again)
            return true;
        AccessTools.Field(run.GetType(), "Now")!.SetValue(run, null);
        AccessTools.Field(run.GetType(), "Next")!.SetValue(run, null);
        AccessTools.Field(run.GetType(), "Known")!.SetValue(run, false);
        ((System.Collections.IDictionary)AccessTools.Field(run.GetType(), "Grounds")!.GetValue(run)!).Clear();
        homeLearnUntil = Game1.ticks + 3000;
        return false;
    }

    /// <summary>What the farm was strewn with, while a case has it cleared.</summary>
    private readonly List<Action> homeStrewn = new();

    /// <summary>Clear the whole farm for one case. The next one gets everything back.</summary>
    private void OpenTheFarm()
    {
        Farm farm = Game1.getFarm();
        foreach (KeyValuePair<Vector2, StardewValley.Object> pair in farm.objects.Pairs.ToList())
            homeStrewn.Add(() => farm.objects.TryAdd(pair.Key, pair.Value));
        foreach (KeyValuePair<Vector2, TerrainFeature> pair in farm.terrainFeatures.Pairs.ToList())
            homeStrewn.Add(() => farm.terrainFeatures.TryAdd(pair.Key, pair.Value));
        foreach (ResourceClump clump in farm.resourceClumps.ToList())
            homeStrewn.Add(() => farm.resourceClumps.Add(clump));
        foreach (LargeTerrainFeature large in farm.largeTerrainFeatures.ToList())
            homeStrewn.Add(() => farm.largeTerrainFeatures.Add(large));
        Layer ground = farm.map.RequireLayer("Back");
        ClearGround(farm, 0, 0, ground.LayerWidth, ground.LayerHeight);
    }

    /// <summary>Whether there's a way from here to the house by the farm's south side (or, with that one blocked, to town), by the game's own collision test and not the mod's.</summary>
    private static bool OtherWay(GameLocation place, Farmer player, string blocked)
    {
        string other = blocked == "Farm" ? "Town" : "Farm";
        HashSet<Point> here = WalkedTo(place, player).ToHashSet();
        List<Warp> out_ = place.warps.Where(warp => !warp.npcOnly.Value && warp.TargetName == other && new[] { (0, 1), (0, -1), (1, 0), (-1, 0) }.Any(by => here.Contains(new Point(warp.X + by.Item1, warp.Y + by.Item2)))).ToList();
        if (other != "Farm" || out_.Count == 0)
            return out_.Count > 0;
        Farm farm = Game1.getFarm();
        Point door = farm.GetMainFarmHouseEntry();
        Vector2 stood = player.Position;
        try
        {
            return out_.Any(warp =>
            {
                player.Position = new Vector2(warp.TargetX * 64f, warp.TargetY * 64f);
                return WalkedTo(farm, player).Contains(new Point(door.X, door.Y + 1));
            });
        }
        finally
        {
            player.Position = stood;
        }
    }

    /// <summary>Ticks until 2am by the game's own clock. (A farmhand's game is only told when ten minutes have gone by: the lab counts from there.)</summary>
    private float TicksUntilTwo()
    {
        int minutes = 26 * 60 - (Game1.timeOfDay / 100 * 60 + Game1.timeOfDay % 100);
        return minutes / 10f * TicksInTen - (Joined ? Math.Min(Game1.ticks - clockSince, TicksInTen) : Game1.gameTimeInterval / 16f);
    }

    private void AskForClock(int time, int into, bool run)
    {
        File.WriteAllText(plan.ClockFile + ".new", $"{time} {into} {(run ? "run" : "hold")}");
        File.Move(plan.ClockFile + ".new", plan.ClockFile, overwrite: true);
    }

    /// <summary>Set the clock to so many ticks before 2am.</summary>
    private void SetClock(float left)
    {
        left = Math.Clamp(left, 1f, 8f * 6f * TicksInTen);
        int tens = (int)Math.Ceiling(left / TicksInTen);
        int minutes = 26 * 60 - tens * 10;
        int time = minutes / 60 * 100 + minutes % 60, into = (int)((tens * TicksInTen - left) * 16f);
        if (Joined)
        {
            // The clock is the host's.
            AskForClock(time, into, run: true);
            return;
        }
        Game1.timeOfDay = time;
        Game1.gameTimeInterval = into;
    }

    private void RunHomeCase()
    {
        Farmer player = Game1.player;
        int tick = Game1.ticks - scenarioStart;
        string stage = HomeStage;
        if (Game1.timeOfDay != clockWas)
        {
            bool step = Utility.ConvertTimeToMinutes(Game1.timeOfDay) - Utility.ConvertTimeToMinutes(clockWas) == 10;
            if (step && clockStepped)
                homePace.Add(Game1.ticks - clockSince);
            clockStepped = step;
            clockWas = Game1.timeOfDay;
            clockSince = Game1.ticks;
        }
        if (player.health < homeLowest)
            homeLowest = player.health;
        // (The mod counts afresh when it sets off: the worst of the whole evening is kept here.)
        object counted = AccessTools.Property(HomePilotType, "Report")!.GetValue(HomePilotNow)!;
        homeSlowest = Math.Max(homeSlowest, (float)AccessTools.Field(counted.GetType(), "SlowestMs")!.GetValue(counted)!);
        foreach (HUDMessage message in Game1.hudMessages)
        {
            if (message.message is { Length: > 0 } text && (homeSaid.Count == 0 || homeSaid[^1] != text) && !homeSaid.Contains(text))
                homeSaid.Add(text);
        }
        if (Game1.currentLocation is { } now)
        {
            if (ReferenceEquals(now, homeLastPlace))
                homeWalked += Vector2.Distance(player.Position, homeLast) / 64f;
            if (homeTrail.Count == 0 || homeTrail[^1] != now.NameOrUniqueName)
                homeTrail.Add(now.NameOrUniqueName);
        }
        homeLast = player.Position;
        homeLastPlace = Game1.currentLocation;

        if (homeStep == HomeStep.Over)
        {
            if (Game1.ticks >= homeOverAt)
                FinishHomeCase();
            return;
        }
        if (stage != homeWas)
        {
            homeLog.Add($"{tick,5} {Game1.timeOfDay} [{homeWas} -> {stage}] {TicksUntilTwo():0} ticks until 2am");
            homeWas = stage;
            if (stage == "Notice")
            {
                homeNoticeTick = Game1.ticks;
                homeLeftAtNotice = TicksUntilTwo();
            }
            if (stage == "Going")
            {
                homeStarts++;
                homeGoTick = Game1.ticks;
                homeLeft = TicksUntilTwo();
            }
            if (stage == "Home")
            {
                if (scenario.OutAgain.Length > 0 && !homeAgainDone)
                {
                    homeAgainDone = true;
                    homeFirst = HomeResult();
                    (GameLocation place, Point tile) = Where(scenario.OutAgain, null);
                    Game1.warpFarmer(place.NameOrUniqueName, tile.X, tile.Y, 2);
                    homeTrail.Clear();
                    return;
                }
                EndHomeCase("");
                return;
            }
        }

        switch (homeStep)
        {
            case HomeStep.Settling:
                if (!Joined)
                {
                    Game1.timeOfDay = scenario.StartTime > 0 ? scenario.StartTime : 1800;
                    Game1.gameTimeInterval = 0;
                }
                if (tick < 10)
                    return;
                homeStep = scenario.StartTime > 0 ? HomeStep.Going : HomeStep.Learning;
                homeLearnUntil = Game1.ticks + 3000;
                return;

            case HomeStep.Learning:
                // At six in the evening, with the clock held, until the safeguard knows how long home is.
                if (!Joined)
                {
                    Game1.timeOfDay = 1800;
                    Game1.gameTimeInterval = 0;
                }
                if (stage is not "Watch")
                {
                    homeStep = HomeStep.Going;   // (so far from home that it's time already)
                    return;
                }
                if (HomeEstimate() is not { } trip)
                {
                    if (Game1.ticks > homeLearnUntil)
                        EndHomeCase("it never worked out the way home");
                    return;
                }
                if (!MapSettled())
                    return;
                if (scenario.Maps > 0)
                {
                    EndHomeCase("maps made");
                    return;
                }
                int spare = (int)AccessTools.Property(AccessTools.Property(Config.GetType(), "Home")!.GetValue(Config)!.GetType(), "SpareMinutes")!.GetValue(AccessTools.Property(Config.GetType(), "Home")!.GetValue(Config))!;
                homeLog.Add($"{tick,5} it knows: {trip}");
                if (trip.By == "Nothing" && scenario.Verbose)
                {
                    // Draw it as the mod sees it: this place, and the ones its ways lead to.
                    foreach (string near in Game1.currentLocation.warps.Select(warp => warp.TargetName).Prepend(Game1.currentLocation.NameOrUniqueName).Distinct().Take(4).ToList())
                    {
                        homeLog.Add($"no way home from here; {near}:");
                        HomeAct(player, $"ground@{Game1.ticks - scenarioStart}:{near}", tick);
                    }
                }
                SetClock(trip.By == "Nothing" ? 5000f : trip.Allowed + spare * TicksInTen / 10f + 300f + scenario.Ahead);
                homeStep = HomeStep.Going;
                homeGoTick = homeNoticeTick = 0;
                return;
        }

        if (homeMenuUntil != 0 && Game1.ticks >= homeMenuUntil)
        {
            homeMenuUntil = 0;
            if (Game1.activeClickableMenu is GameMenu)
                Game1.exitActiveMenu();
            else
                homeNotes.Add("the menu had been closed");
        }
        if (homeEventUntil != 0 && Game1.ticks >= homeEventUntil)
        {
            homeEventUntil = 0;
            Game1.eventUp = false;
        }
        if (homeShotAt != 0 && Game1.ticks >= homeShotAt)
        {
            TakePicture(walkShotName);
            drawEvery = walkShotDraw;
            homeShotAt = 0;
        }
        if (walkKeyUp != 0 && Game1.ticks >= walkKeyUp)
        {
            Tool($"keyup {walkKey}");
            walkKeyUp = 0;
        }
        foreach (string act in scenario.Act.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            HomeAct(player, act, tick);

        // (A message that waits for a click gets one: "You found a Geode!" stops the fishing and the clock until then.)
        if (scenario.State == "fishing" && stage == "Watch" && Game1.activeClickableMenu is DialogueBox { transitioning: false } said && Game1.ticks % 60 == 0)
            said.receiveLeftClick(0, 0);

        // Things that end it.
        if (Game1.newDay || Game1.dayOfMonth != homeDay)
        {
            homePassedOut = player.passedOut || (Game1.timeOfDay >= 2600 && !player.isInBed.Value);
            EndHomeCase("the day ended");
        }
        else if (player.passedOut || (Game1.timeOfDay >= 2550 && TicksUntilTwo() < 32f))
        {
            // (Stopped just short of it: the night would end the run.)
            homePassedOut = true;
            EndHomeCase("2am");
        }
        else if (player.health <= 0)
            EndHomeCase("knocked out");
        else if (stage == "Out" && homeOverAt == 0)
            homeOverAt = Game1.ticks + scenario.Watch;
        else if (stage == "Out" && Game1.ticks >= homeOverAt)
            EndHomeCase("stayed out");
        else if (tick >= scenario.Ticks)
            EndHomeCase("time limit");
    }

    /// <summary>Boulders all the way round the farmhouse's door.</summary>
    private void RingTheHouse(bool onIsland)
    {
        GameLocation farm = onIsland ? Game1.getLocationFromName("IslandWest") : Game1.getFarm();
        Point door = onIsland ? new Point(77, 40) : Game1.getFarm().GetMainFarmHouseEntry();
        ClearGround(farm, door.X - 4, door.Y, 9, 6);
        for (int x = door.X - 3; x <= door.X + 3; x++)
        {
            for (int y = door.Y + 1; y <= door.Y + 4; y++)
            {
                if (Math.Abs(x - door.X) == 3 || y == door.Y + 4)
                    Boulder(farm, new Vector2(x, y));
            }
        }
    }

    private void HomeAct(Farmer player, string act, int tick)
    {
        string[] parts = act.Split('@', 2);
        string[] when = parts[1].Split(':', 2);
        string arg = when.Length > 1 ? when[1] : "";
        int zero = when[0][0] switch { '+' => homeGoTick, 'n' => homeNoticeTick, _ => scenarioStart };
        if (zero == 0)
            return;
        int at = zero + int.Parse(when[0].TrimStart('+', 'n')), length = parts[0] is "steer" ? int.Parse(arg) : parts[0] is "slide" ? 300 : 1;
        if (Game1.ticks < at || Game1.ticks >= at + length)
            return;
        GameLocation place = Game1.currentLocation;
        if (Game1.ticks == at)
            homeLog.Add($"{tick,5} the lab: {act}");
        switch (parts[0])
        {
            case "esc":
                typeof(Game1).GetField("inputSimulator", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(null, null);
                break;
            case "hurt":
                player.health -= 10;
                break;
            case "event":
                Game1.eventUp = true;
                homeEventUntil = Game1.ticks + int.Parse(arg);
                break;
            case "menu":
                Game1.activeClickableMenu = new GameMenu();
                homeMenuUntil = arg.Length > 0 ? Game1.ticks + int.Parse(arg) : 0;
                break;
            case "message":
                Game1.drawObjectDialogue("The lab has something to say.");
                break;
            case "question":
                place.createQuestionDialogue("Does the lab have a question?", place.createYesNoResponses(), (_, answer) => homeNotes.Add($"answered {answer}"));
                break;
            case "steer":
                SetWalkSteering();
                break;
            case "slide":
                // Moved to the right at a run, without the farmer or a key having anything to do with it, until it's time to go.
                if (HomeStage == "Notice")
                    player.Position += new Vector2(5.28f, 0f);
                break;
            case "carry":
                (GameLocation to, Point tile) = Where(arg, null);
                Game1.warpFarmer(to.NameOrUniqueName, tile.X, tile.Y, 2);
                break;
            case "ring":
                RingTheHouse(onIsland: false);
                break;
            case "audit":
                Audit(player);
                break;
            case "ground":
            {
                // How the mod sees a place: # shut, . open, + open with no way home from it.
                if (arg == "walker")
                {
                    // (The same as the walk sees it: # shut, . open, o reached.)
                    object walk = RunOf(WalkPilotType, WalkPilotNow);
                    object ground = AccessTools.Field(walk.GetType(), "Ground")!.GetValue(walk)!, route = AccessTools.Field(walk.GetType(), "Route")!.GetValue(walk)!;
                    object seen = AccessTools.Field(ground.GetType(), "Grid")!.GetValue(ground)!;
                    int across = (int)AccessTools.Property(seen.GetType(), "Width")!.GetValue(seen)!, down = (int)AccessTools.Property(seen.GetType(), "Height")!.GetValue(seen)!;
                    for (int y = 0; y < down; y++)
                    {
                        homeLog.Add($"{y,3} " + string.Concat(Enumerable.Range(0, across).Select(x => !(bool)AccessTools.Method(seen.GetType(), "IsOpen")!.Invoke(seen, new object[] { x, y })! ? '#'
                            : (bool)AccessTools.Method(route.GetType(), "CanReach")!.Invoke(route, new object[] { x, y })! ? 'o' : '.')));
                    }
                    break;
                }
                if (Game1.getLocationFromName(arg) is { } shown)
                {
                    homeLog.Add($"warps {string.Join(" ", shown.warps.Select(w => $"{w.X},{w.Y}>{w.TargetName}:{w.TargetX},{w.TargetY}"))}; doors {string.Join(" ", shown.doors.Pairs.Select(p => $"{p.Key}>{p.Value}"))}");
                    homeLog.Add("standing there: " + string.Join(" ", shown.objects.Pairs.Select(p => $"{p.Key.X},{p.Key.Y}={p.Value.Name}")
                        .Concat(shown.resourceClumps.Select(c => $"{c.Tile.X},{c.Tile.Y}=clump{c.parentSheetIndex.Value}({c.width.Value}x{c.height.Value})"))
                        .Concat(shown.terrainFeatures.Pairs.Select(p => $"{p.Key.X},{p.Key.Y}={p.Value.GetType().Name}"))
                        .Concat(shown.largeTerrainFeatures.Select(f => $"{f.Tile.X},{f.Tile.Y}={f.GetType().Name}"))
                        .Concat(shown.characters.Select(c => $"{c.TilePoint.X},{c.TilePoint.Y}={c.Name}")).Take(400)));
                    for (int y = 0; y < shown.map.Layers[0].LayerHeight; y++)
                    {
                        for (int x = 0; x < shown.map.Layers[0].LayerWidth; x++)
                        {
                            if (shown.doesTileHaveProperty(x, y, "Action", "Buildings") is string does)
                                homeLog.Add($"action {x},{y} {does}");
                        }
                    }
                }
                object run = RunOf(HomePilotType, HomePilotNow);
                if (AccessTools.Field(run.GetType(), "Now")!.GetValue(run) is not { } map)
                {
                    homeLog.Add("no map to show");
                    break;
                }
                object field = AccessTools.Field(map.GetType(), "Field")!.GetValue(map)!;
                object grid = AccessTools.Method(HomePilotType, "Ground")!.Invoke(null, new[] { run, arg, player })!;
                int width = (int)AccessTools.Property(grid.GetType(), "Width")!.GetValue(grid)!, height = (int)AccessTools.Property(grid.GetType(), "Height")!.GetValue(grid)!;
                MethodInfo open = AccessTools.Method(grid.GetType(), "IsOpen")!, ticks = AccessTools.Method(field.GetType(), "Ticks")!;
                for (int y = 0; y < height; y++)
                    homeLog.Add($"{y,3} " + string.Concat(Enumerable.Range(0, width).Select(x => !(bool)open.Invoke(grid, new object[] { x, y })! ? '#' : float.IsFinite((float)ticks.Invoke(field, new object[] { arg, x, y })!) ? '.' : '+')));
                break;
            }
            case "monsters":
            {
                // Slimes on the farm between the road and the house, as on a farm in the wilderness.
                Farm wild = Game1.getFarm();
                Point front = wild.GetMainFarmHouseEntry();
                for (int i = 0; i < 6; i++)
                {
                    Monster slime = Monsters.Kinds["Green Slime"](new Vector2(front.X + 3 + i * 2, front.Y + 1 + i % 3) * 64f);
                    slime.currentLocation = wild;
                    slime.focusedOnFarmers = true;
                    wild.characters.Add(slime);
                }
                break;
            }
            case "block":
            {
                // Right where the farmer is going, all round: a way that was open when it was planned.
                object run = RunOf(WalkPilotType, WalkPilotNow);
                object? going = AccessTools.Field(run.GetType(), "Going")!.GetValue(run);
                if (going is null)
                {
                    homeNotes.Add("nothing to block: it isn't heading anywhere");
                    break;
                }
                var stand = (Point)AccessTools.Field(run.GetType(), "Stand")!.GetValue(run)!;
                homeNotes.Add($"blocked the way to {AccessTools.Property(going.GetType(), "To")!.GetValue(going)} at {stand}");
                for (int x = stand.X - 3; x <= stand.X + 3; x++)
                {
                    for (int y = stand.Y - 3; y <= stand.Y + 3; y++)
                        Boulder(place, new Vector2(x, y));
                }
                homeNotes.Add($"by the game's own test the other way is {(OtherWay(place, player, (string)AccessTools.Property(going.GetType(), "To")!.GetValue(going)!) ? "open" : "shut")}");
                break;
            }
            case "shot":
                walkShotDraw = drawEvery;
                drawEvery = 1;
                walkShotName = arg;
                // (A few real frames, so that what's drawn is from now.)
                homeShotAt = Game1.ticks + 6 * Math.Max(1, speed);
                break;
            case "key":
                FocusWindow();
                Tool($"keyup {arg}");
                Tool($"keydown {arg}");
                walkKey = arg;
                walkKeyUp = Game1.ticks + 6 * Math.Max(1, speed);
                break;
            default:
                throw new InvalidOperationException($"The lab doesn't know how to '{parts[0]}'");
        }
    }

    private static object RunOf(Type type, object pilot)
    {
        object runs = AccessTools.Field(type, "runs")!.GetValue(pilot)!;
        return AccessTools.Property(runs.GetType(), "Value")!.GetValue(runs)!;
    }

    private void Boulder(GameLocation place, Vector2 tile)
    {
        if (!place.isTileOnMap(tile) || place.objects.ContainsKey(tile) || Game1.player.Tile == tile || !place.isTilePassable(new xTile.Dimensions.Location((int)tile.X, (int)tile.Y), Game1.viewport))
            return;
        place.objects.Add(tile, ItemRegistry.Create<StardewValley.Object>("(BC)130"));
        homeBlocks.Add((place, tile));
    }

    private void EndHomeCase(string note)
    {
        homeEndNote = note;
        if (note is "time limit" or "2am")
        {
            Farmer who = Game1.player;
            homeNotes.Add($"menu {Game1.activeClickableMenu?.GetType().Name ?? "none"}{(Game1.activeClickableMenu is DialogueBox box ? $" ({box.getCurrentString()})" : "")}, event {Game1.eventUp}, dialogue {Game1.dialogueUp}, can move {who.CanMove}, using tool {who.UsingTool}, "
                + $"freeze {who.freezePause} {Game1.freezeControls}, tool {who.CurrentTool?.Name}, holding a fish {(who.CurrentTool as StardewValley.Tools.FishingRod)?.fishCaught}, sitting {who.IsSitting()}, clock {Game1.timeOfDay} {Game1.gameTimeInterval}");
        }
        homeStep = HomeStep.Over;
        homeOverAt = Game1.ticks + (note.Length == 0 ? 15 : 0);
        homeFinal = HomeResult();
        if (homeOverAt == Game1.ticks)
            FinishHomeCase();
    }

    private Dictionary<string, object?> homeFinal = new();

    private Dictionary<string, object?> HomeResult()
    {
        Farmer player = Game1.player;
        object tally = AccessTools.Property(HomePilotType, "Report")!.GetValue(HomePilotNow)!;
        T Told<T>(string name) => (T)AccessTools.Field(tally.GetType(), name)!.GetValue(tally)!;
        var promised = TripOf(Told<object>("Promised"));
        GameLocation place = Game1.currentLocation;
        FarmHouse own = Utility.getHomeOfFarmer(player);
        Point? bed = ReferenceEquals(place, own) ? own.GetPlayerBedSpot() : place.furniture.OfType<StardewValley.Objects.BedFurniture>().FirstOrDefault()?.GetBedSpot();
        float left = TicksUntilTwo();
        return new Dictionary<string, object?>
        {
            ["stage"] = HomeStage,
            ["told"] = Told<string>("Ended"),
            ["by"] = promised.By,
            ["quickest"] = Math.Round(promised.Quickest),
            ["allowed"] = Math.Round(promised.Allowed),
            ["onFoot"] = float.IsFinite(promised.OnFoot) ? Math.Round(promised.OnFoot) : -1,
            ["byKey"] = Told<bool>("ByKey"),
            ["late"] = Told<bool>("Late"),
            ["walks"] = Told<int>("Walks"),
            ["noWays"] = Told<int>("NoWays"),
            ["errors"] = Told<int>("Errors"),
            ["circles"] = Told<int>("Circles"),
            ["maps"] = Told<int>("MapsMade"),
            ["mapMs"] = Math.Round(Told<float>("MapMs"), 1),
            ["mapPlaces"] = Told<int>("MapPlaces"),
            ["mapTicks"] = Told<int>("MapTicks"),
            ["slowestMs"] = Math.Round(homeSlowest, 1),
            ["maps"] = homeMaps.Select(ms => Math.Round(ms, 1)).ToList(),
            ["modFrames"] = homeTwins?.Select(twin => Math.Round(twin.Mod, 2)).OrderByDescending(ms => ms).ToList(),
            ["idleFrames"] = homeTwins?.Select(twin => Math.Round(twin.Idle, 2)).OrderByDescending(ms => ms).ToList(),
            ["slowest"] = $"the lab clocked {homeHeaviest.Ms:0.0} ms, {homeHeaviest.Busy:0.0} of them at work, memory tidied {homeHeaviest.Tidied} times",
            // What the lab sees.
            ["took"] = homeGoTick == 0 ? -1 : Game1.ticks - homeGoTick,
            ["noticed"] = homeNoticeTick != 0,
            ["noticeTicks"] = homeNoticeTick != 0 && homeGoTick >= homeNoticeTick ? homeGoTick - homeNoticeTick : -1,
            ["leftAtNotice"] = Math.Round(homeLeftAtNotice),
            ["leftAtStart"] = Math.Round(homeLeft),
            ["left"] = Math.Round(left),
            ["minutesLeft"] = Math.Round(left / TicksInTen * 10f, 1),
            ["time"] = Game1.timeOfDay,
            ["end"] = $"{place?.NameOrUniqueName}:{player.TilePoint.X},{player.TilePoint.Y}",
            ["endPlace"] = place?.NameOrUniqueName ?? "",
            ["ownHouse"] = ReferenceEquals(place, own),
            ["fromBed"] = bed is Point spot ? Math.Max(Math.Abs(spot.X - player.TilePoint.X), Math.Abs(spot.Y - player.TilePoint.Y)) : -1,
            ["trail"] = homeTrail.ToList(),
        };
    }

    private void FinishHomeCase()
    {
        Farmer player = Game1.player;
        if (walkKeyUp != 0)
        {
            Tool($"keyup {walkKey}");
            walkKeyUp = 0;
        }
        AccessTools.Property(HomePilotType, "Log")!.SetValue(null, null);
        AccessTools.Property(WalkPilotType, "Log")!.SetValue(null, null);
        AccessTools.Property(PilotType, "Log")?.SetValue(null, null);
        var result = new Dictionary<string, object?>(homeFinal)
        {
            ["name"] = scenario.Name,
            ["kind"] = "home",
            ["note"] = homeEndNote,
            ["from"] = homeFrom.StartsWith("mine:") || homeFrom.StartsWith("volcano:") ? homeFrom : $"{homePlace?.NameOrUniqueName}:{homeLand.X},{homeLand.Y}",
            ["seed"] = scenario.Seed,
            ["ticks"] = Game1.ticks - scenarioStart,
            ["starts"] = homeStarts,
            ["walked"] = Math.Round(homeWalked, 1),
            ["money"] = player.Money - homeMoney,
            ["passedOut"] = homePassedOut,
            ["health"] = player.health,
            ["lowest"] = homeLowest,
            ["maxHealth"] = player.maxHealth,
            ["said"] = homeSaid.ToList(),
            ["pack"] = string.Join(",", player.Items.Where(i => i is not null).Take(12).Select(i => $"{i.QualifiedItemId}*{i.Stack}")),
            ["fishing"] = player.UsingTool,
            ["riding"] = player.isRidingHorse(),
            ["running"] = $"{(FarmActive ? "farm " : "")}{(MiningNow ? "mine " : "")}{(WalkActive ? "walk" : "")}".Trim(),
            ["notes"] = homeNotes.ToList(),
            ["bars"] = Bars.Report(),
            ["first"] = homeFirst,
            ["farmhand"] = !Game1.IsMasterGame,
            ["pace"] = homePace.ToList(),
        };
        if (plan.Out.Length > 0)
            File.AppendAllText(plan.Out, JsonConvert.SerializeObject(result) + "\n");
        if (plan.Trace.Length > 0 && homeLog.Count > 0)
            File.AppendAllText(plan.Trace, $"===== {scenario.Name} =====\n" + string.Join("\n", homeLog) + "\n");
        homeLog.Clear();
        Monitor.Log($"Lab [{scenarioIndex + 1}/{plan.Scenarios.Count}] {scenario.Name}: {result["from"]} to {result["end"]} in {result["took"]} ticks ({result["quickest"]} at the quickest, {result["allowed"]} allowed), {result["minutesLeft"]} min left. {homeEndNote}", LogLevel.Info);

        foreach ((GameLocation place, Vector2 tile) in homeBlocks)
            place.objects.Remove(tile);
        homeBlocks.Clear();
        AccessTools.Method(HomePilotType, "CallOff", Type.EmptyTypes)!.Invoke(HomePilotNow, null);
        AccessTools.Method(HomePilotType, "Reset")!.Invoke(HomePilotNow, null);
        if (MiningNow)
            AccessTools.Method(PilotType, "Stop")!.Invoke(Pilot, new object[] { "Lab: over" });
        if (WalkActive)
            AccessTools.Method(WalkPilotType, "Stop")!.Invoke(WalkPilotNow, new object?[] { "Lab: over", true });
        Game1.eventUp = false;
        if (Game1.activeClickableMenu is not null)
            Game1.exitActiveMenu();
        if (player.isRidingHorse())
            player.mount.dismount();
        player.health = player.maxHealth;
        player.Stamina = player.MaxStamina;
        player.exhausted.Value = false;
        Game1.options.autoRun = true;
        Game1.options.gamepadControls = false;
        if (!Joined)
        {
            Game1.timeOfDay = 1200;
            Game1.gameTimeInterval = 0;
        }
        Game1.hudMessages.Clear();
        phase = Phase.Between;
        waitUntil = Game1.ticks + 40;
    }
}
