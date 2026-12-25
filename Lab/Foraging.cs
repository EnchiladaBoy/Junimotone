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
using StardewValley.Menus;
using StardewValley.Monsters;
using StardewValley.TerrainFeatures;

namespace JunimotoneLab;

/// <summary>
/// Foraging scenarios (<c>"Kind": "forage"</c>): grow what grows wild, or put single things somewhere, have the mod
/// gather it, and write down what it brought and what is still out there. What could have been gathered is worked
/// out beforehand without any of the mod's code: from where the farmer stands, over every tile the game's own
/// collision test lets a farmer onto, and through every way out of a map.
/// <para>What's set up is as in the item scenarios, with the lines in <see cref="SetUpForage"/> besides.</para>
/// </summary>
internal sealed partial class LabEntry
{
    private bool IsForage => scenario.Kind.Equals("forage", StringComparison.OrdinalIgnoreCase);

    private static Type ForageType => AccessTools.TypeByName("Junimotone.Foraging.ForagePilot") ?? throw new InvalidOperationException("Junimotone doesn't forage");
    private static object ForageNow => AccessTools.Property(ForageType, "Instance")!.GetValue(null) ?? throw new InvalidOperationException("Foraging isn't running");
    private static bool ForageActive => (bool)AccessTools.Property(ForageType, "ActiveHere")!.GetValue(null)!;

    private List<WildWorld.Grown> forageGrown = new();

    /// <summary>The throw of the dice the wild things grew by: with "wild 3 517" the same ones grow again.</summary>
    private int forageDice;
    private readonly List<string> forageSaid = new(), forageLines = new(), foragePlaces = new();
    private readonly Dictionary<string, int> forageMoments = new();
    private long forageBegan;
    private int forageStep, forageNext, forageSlot, forageTilled;
    private bool forageAsked, forageListed;
    private List<WildWorld.Grown>? forageLeft;
    private bool forageStarted;

    /*********
    ** Setting up
    *********/
    /// <summary>One line of <c>Set</c> that the item scenarios don't know. False if this doesn't either.</summary>
    private bool SetUpForage(string[] words)
    {
        Farmer player = Game1.player;
        switch (words[0])
        {
            // farm 1234      (another farm: other dice for the day)
            case "farm":
            {
                ulong was = Game1.uniqueIDForThisGame;
                Game1.uniqueIDForThisGame = ulong.Parse(words[1]);
                itemUndo.Add(() => Game1.uniqueIDForThisGame = was);
                return true;
            }

            // wild 3 [517]      (what so many days bring, the way the game brings it; with that throw of the dice)
            case "wild" when Joined:   // (the host's game does it: see BeginForage)
                return true;
            // bury 25     (that many things, where the farmhand is; goes with "wild")
            case "bury" when Joined:
                return true;
            case "wild":
                forageDice = words.Length > 2 ? int.Parse(words[2]) : new Random().Next(10000);
                WildWorld.Grow(words.Length > 1 ? int.Parse(words[1]) : 3, itemUndo, forageDice);
                return true;

            // buried Town<Beach+3,4 [seeds]
            case "buried":
            {
                (GameLocation place, Point tile) = At(words[1]);
                var spot = new Vector2(tile.X, tile.Y);
                place.terrainFeatures.Remove(spot);
                place.objects[spot] = ItemRegistry.Create<StardewValley.Object>(words.Length > 2 ? "(O)SeedSpot" : "(O)590");
                place.objects[spot].TileLocation = spot;
                itemUndo.Add(() =>
                {
                    place.objects.Remove(spot);
                    place.terrainFeatures.Remove(spot);
                });
                return true;
            }

            case "onion":
            {
                (GameLocation place, Point tile) = At(words[1]);
                var spot = new Vector2(tile.X, tile.Y);
                place.objects.Remove(spot);
                place.terrainFeatures[spot] = new HoeDirt(0, new Crop(forageCrop: true, "1", tile.X, tile.Y, place));
                itemUndo.Add(() => place.terrainFeatures.Remove(spot));
                return true;
            }

            // The log in front of the Secret Woods is gone.
            case "woods":
            {
                var forest = Game1.RequireLocation<Forest>("Forest");
                List<ResourceClump> logs = forest.resourceClumps.Where(clump => clump.Tile.X < 5 && clump.Tile.Y < 12).ToList();
                foreach (ResourceClump log in logs)
                    forest.resourceClumps.Remove(log);
                var woods = Game1.RequireLocation<Woods>("Woods");
                // (As every morning: new slimes when someone comes in.)
                woods.characters.RemoveWhere(npc => npc is Monster);
                ((Netcode.NetBool)AccessTools.Field(typeof(Woods), "addedSlimesToday")!.GetValue(woods)!).Value = words.Contains("empty");
                itemUndo.Add(() =>
                {
                    foreach (ResourceClump log in logs)
                        forest.resourceClumps.Add(log);
                    woods.characters.RemoveWhere(npc => npc is Monster);
                });
                return true;
            }

            // The bridge to the tide pools has been mended.
            case "bridge":
            {
                var beach = Game1.RequireLocation<Beach>("Beach");
                beach.bridgeFixed.Value = true;
                Beach.fixBridge(beach);
                return true;
            }

            // (Something is going on: a festival, a cutscene.)
            case "festival":
                Game1.eventUp = true;
                itemUndo.Add(() => Game1.eventUp = false);
                return true;

            // wanted Farm+5,4 (O)18      (lies there for a quest)
            case "wanted":
            {
                SetUp($"lie {words[1]} {words[2]}");
                (GameLocation place, Point tile) = At(words[1]);
                place.objects[new Vector2(tile.X, tile.Y)].questItem.Value = true;
                return true;
            }

            // slime Forest<Farm+5,5 3
            case "slime":
            {
                (GameLocation place, Point tile) = At(words[1]);
                for (int i = 0; i < (words.Length > 2 ? int.Parse(words[2]) : 1); i++)
                {
                    var slime = new GreenSlime(new Vector2((tile.X + i) * 64f, tile.Y * 64f), 0) { focusedOnFarmers = true };
                    place.characters.Add(slime);
                    itemUndo.Add(() => place.characters.Remove(slime));
                }
                return true;
            }

            case "foraging":
            {
                int was = player.foragingLevel.Value;
                player.foragingLevel.Value = int.Parse(words[1]);
                itemUndo.Add(() => player.foragingLevel.Value = was);
                if (words.Contains("botanist"))
                {
                    player.professions.Add(Farmer.botanist);
                    itemUndo.Add(() => player.professions.Remove(Farmer.botanist));
                }
                return true;
            }

            case "health":
                player.health = int.Parse(words[1]);
                return true;

            // leave (O)18 (O)16
            case "leave":
            {
                object settings = AccessTools.Property(ModConfigNow.GetType(), "Foraging")!.GetValue(ModConfigNow)!;
                var alone = (SortedSet<string>)AccessTools.Property(settings.GetType(), "LeaveAlone")!.GetValue(settings)!;
                foreach (string id in words.Skip(1))
                    alone.Add(id);
                itemUndo.Add(alone.Clear);
                return true;
            }

            default:
                return false;
        }
    }

    private static object ModConfigNow => AccessTools.Property(AccessTools.TypeByName("Junimotone.Assist"), "Config")!.GetValue(null)!;

    /*********
    ** Running
    *********/
    private void BeginForage()
    {
        // (The save's own buried spots aren't the case's either.)
        if (!Joined)
        {
            foreach (GameLocation place in Game1.locations)
            {
                foreach (Vector2 tile in place.objects.Pairs.Where(pair => pair.Value.ItemId is "590" or "SeedSpot").Select(pair => pair.Key).ToList())
                    place.objects.Remove(tile);
            }
        }
        PrepareItem();
        if (!Joined)
        {
            // (The mountain's roads are as the game has them on that day: the one the case has just set.)
            var mountain = Game1.RequireLocation<Mountain>("Mountain");
            ((Netcode.NetBool)AccessTools.Field(typeof(Mountain), "railroadAreaBlocked")!.GetValue(mountain)!).Value = Game1.stats.DaysPlayed < 31;
            ((Netcode.NetBool)AccessTools.Field(typeof(Mountain), "landslide")!.GetValue(mountain)!).Value = Game1.stats.DaysPlayed < 5;
        }
        forageSaid.Clear();
        forageLines.Clear();
        foragePlaces.Clear();
        forageMoments.Clear();
        forageStarted = false;
        forageBegan = System.Diagnostics.Stopwatch.GetTimestamp();
        Cost.Report();
        Cost.SlowOnes();
        forageStep = 0;
        forageSlot = Game1.player.CurrentToolIndex;
        forageTilled = Tilled();
        itemClickStep = 0;
        AccessTools.Property(ForageType, "Log")!.SetValue(null, scenario.Verbose ? new Action<string>(line => itemLog.Add($"t{Game1.ticks - scenarioStart} {line}")) : null);
        AccessTools.Method(HomePilotType, "Reset")!.Invoke(HomePilotNow, null);
        Game1.hudMessages.Clear();
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        forageAsked = forageListed = false;
        forageLeft = null;
        if (Joined)
        {
            Farmer player = Game1.player;
            // (A farmhand's game knows of nothing but the farm and where it stands: what there is, the host's grows and tells.)
            string[] wild = scenario.Set.FirstOrDefault(line => line.StartsWith("wild"))?.Split(' ') ?? new[] { "wild", "3" };
            forageDice = wild.Length > 2 ? int.Parse(wild[2]) : new Random().Next(10000);
            AskHost($"grow {wild[1]} {Game1.currentLocation!.NameOrUniqueName} {player.TilePoint.X} {player.TilePoint.Y} {forageDice}{(scenario.Set.FirstOrDefault(line => line.StartsWith("bury ")) is string many ? " " + many.Split(' ')[^1] : "")}");
            forageGrown = new List<WildWorld.Grown>();
            forageAsked = true;
            scenarioStart = Game1.ticks;
            phase = Phase.Running;
            return;
        }
        forageGrown = WildWorld.WhatGrows(Game1.currentLocation, Game1.player.TilePoint);
        itemNotes.Add($"{forageGrown.Count} things grown, {forageGrown.Count(thing => thing.Reach)} in reach, read in {(System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency:0} ms");
        scenarioStart = Game1.ticks;
        phase = Phase.Running;
        if (scenario.Pick.Length > 0)
        {
            forageStep = 1;
            forageNext = Game1.ticks + 20;
        }
        else
            StartForage();
    }

    private static int Tilled() => Game1.locations.Where(place => place.IsOutdoors).Sum(place => place.terrainFeatures.Values.Count(feature => feature is HoeDirt { crop: null }));

    private void AskHost(string what)
    {
        File.Delete(plan.WildFile + ".out");
        // (Whole, or not there at all: the other game may look at any moment.)
        File.WriteAllText(plan.WildFile + ".new", what);
        File.Move(plan.WildFile + ".new", plan.WildFile, overwrite: true);
    }

    /// <summary>What the host's game says is out there, once it has.</summary>
    private List<WildWorld.Grown>? HostSays()
    {
        string path = plan.WildFile + ".out";
        if (!File.Exists(path))
            return null;
        List<WildWorld.Grown> told = JsonConvert.DeserializeObject<List<WildWorld.Grown>>(File.ReadAllText(path))!;
        File.Delete(path);
        return told;
    }

    private void StartForage()
    {
        forageStarted = true;
        if (!(bool)AccessTools.Method(ForageType, "Start")!.Invoke(ForageNow, null)!)
        {
            itemNote = "didn't start";
            itemStopTick = 0;
            itemSettleUntil = Game1.ticks + 20;
        }
    }

    private void RunForage()
    {
        Farmer player = Game1.player;
        foreach (HUDMessage message in Game1.hudMessages)
        {
            if (message.message is { Length: > 0 } text && (forageSaid.Count == 0 || !forageSaid.Contains(text)))
                forageSaid.Add(text);
        }
        if (forageAsked)
        {
            // (What the host's game has done takes a moment to be told to this one.)
            if (forageGrown.Count == 0 && HostSays() is { } told)
            {
                forageGrown = told;
                forageNext = Game1.ticks + 60;
            }
            if (forageGrown.Count == 0 || Game1.ticks < forageNext)
                return;
            forageAsked = false;
            itemNotes.Add($"the host's game: {forageGrown.Count} things grown, {forageGrown.Count(thing => thing.Reach)} in reach");
            scenarioStart = Game1.ticks;
            StartForage();
            return;
        }
        if (itemSettleUntil != 0)
        {
            if (Game1.ticks < itemSettleUntil || player.UsingTool)
                return;
            if (Joined && forageLeft is null)
            {
                if (!forageListed)
                {
                    forageListed = true;
                    AskHost("list");
                }
                if ((forageLeft = HostSays()) is null)
                    return;
            }
            FinishForage(null);
            return;
        }
        if (!scenario.Clock)
        {
            Game1.gameTimeInterval = 0;
            Game1.timeOfDay = scenario.StartTime;
        }
        if (ReferenceEquals(Game1.currentLocation, itemLastPlace))
            itemWalked += Vector2.Distance(player.Position, itemLast) / 64f;
        itemLast = player.Position;
        itemLastPlace = Game1.currentLocation;
        if (Game1.currentLocation is { } here && (foragePlaces.Count == 0 || foragePlaces[^1] != here.NameOrUniqueName))
            foragePlaces.Add(here.NameOrUniqueName);
        if (forageStarted && ForageActive)
        {
            var line = (string)AccessTools.Method(ForageType, "Line", Type.EmptyTypes)!.Invoke(ForageNow, null)!;
            if (forageLines.Count == 0 || forageLines[^1] != line)
                forageLines.Add(line);
        }
        if (walkShotAt != 0 && Game1.ticks >= walkShotAt)
        {
            TakePicture(walkShotName);
            drawEvery = walkShotDraw;
            walkShotAt = 0;
        }
        if (walkKeyUp != 0 && Game1.ticks >= walkKeyUp)
        {
            Tool($"keyup {walkKey}");
            walkKeyUp = 0;
        }
        if (forageStep != 0)
        {
            ClickForage();
            return;
        }

        int tick = Game1.ticks - scenarioStart;
        foreach (string act in scenario.Act.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] parts = act.Split('@', 2), when = parts[1].Split(':', 2);
            string arg = when.Length > 1 ? when[1] : "";
            int length = parts[0] == "steer" && arg.Length > 0 ? int.Parse(arg) : 1;
            // A tick, or a moment: the farmer in a place, or something picked, shaken or dug there.
            if (!int.TryParse(when[0], out int at))
            {
                if (!forageMoments.TryGetValue(act, out at))
                {
                    object tally = AccessTools.Property(ForageType, "Report")!.GetValue(ForageNow)!;
                    int Count(string name) => (int)AccessTools.Field(tally.GetType(), name)!.GetValue(tally)!;
                    bool now = when[0] switch
                    {
                        "picked" => Count("Picked") > 0,
                        "shaken" => Count("Shaken") > 0,
                        "dug" => Count("Dug") > 0,
                        "digging" => player.UsingTool && player.CurrentTool is StardewValley.Tools.Hoe,
                        _ => Game1.currentLocation?.NameOrUniqueName == when[0] && !Game1.globalFade,
                    };
                    if (!now)
                        continue;
                    forageMoments[act] = at = tick + (when[0] == "digging" ? 1 : 40);
                }
            }
            if (tick < at || tick >= at + length)
                continue;
            switch (parts[0])
            {
                case "steer":
                    foreach (object run in new[] { RunOf(ForageType, ForageNow), RunOf(WalkPilotType, WalkPilotNow) })
                    {
                        object input = AccessTools.Field(run.GetType(), "Input")!.GetValue(run)!;
                        AccessTools.Field(input.GetType(), "PlayerSteering")!.SetValue(input, true);
                    }
                    break;
                case "menu":
                    Game1.activeClickableMenu = new GameMenu();
                    break;
                case "hurt":
                    player.health -= 5;
                    break;
                case "esc":
                    typeof(Game1).GetField("inputSimulator", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(null, null);
                    break;
                case "event":
                    Game1.eventUp = true;
                    break;
                case "take":
                    // Somebody else has everything that's left here.
                    foreach (Vector2 tile in Game1.currentLocation!.objects.Pairs.Where(pair => pair.Value.IsSpawnedObject || pair.Value.ItemId == "590").Select(pair => pair.Key).ToList())
                        Game1.currentLocation.objects.Remove(tile);
                    break;
                case "errand":
                    object want = AccessTools.Method(AccessTools.TypeByName("Junimotone.Items.WantList"), "Of")!.Invoke(null, new object[] { arg, 1, player })!;
                    AccessTools.Method(ErrandType, "Start")!.Invoke(ErrandNow, new[] { want, null });
                    break;
                case "set":
                    SetUp(arg);
                    break;
                case "shot":
                    walkShotDraw = drawEvery;
                    drawEvery = 1;
                    walkShotName = arg;
                    walkShotAt = Game1.ticks + 6;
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

        if (ForageActive)
            itemEverActive = true;
        else if (forageStarted)
        {
            itemStopTick = tick;
            itemSettleUntil = Game1.ticks + 20;
            return;
        }
        if (tick >= scenario.Ticks)
        {
            itemNote = "time limit";
            itemStopTick = tick;
            AccessTools.Method(ForageType, "Stop")!.Invoke(ForageNow, new object[] { "Foraging stopped: lab", false });
            itemSettleUntil = Game1.ticks + 20;
        }
    }

    /// <summary>The start by hand: the real key (<c>Pick</c> "key"), or the real pointer on the first page's Start button ("menu").</summary>
    private void ClickForage()
    {
        if (Game1.ticks < forageNext)
            return;
        forageNext = Game1.ticks + 12;
        Type menuType = AccessTools.TypeByName("Junimotone.Menu.AssistMenu");
        object? menu = AccessTools.Property(menuType, "Current")!.GetValue(null);
        string key = scenario.Pick == "key" ? "F2" : "F7";
        switch (forageStep++)
        {
            case 1:
                savedSpeedForGo = speed;
                savedDrawForGo = drawEvery;
                speed = 1;
                drawEvery = 1;
                FocusWindow();
                forageNext = Game1.ticks + 40;
                break;
            case 2:
                Tool($"keydown {key}");
                break;
            case 3:
                Tool($"keyup {key}");
                forageNext = Game1.ticks + 40;
                if (scenario.Pick == "key")
                    forageStep = 7;
                break;
            case 4:
                for (int i = 0; i < 3; i++)
                    (menu as IClickableMenu)?.receiveScrollWheelAction(-1);
                break;
            case 5:
                if (menu is null || RowSpot(menuType, menu, "HelperRow", "EndBounds", "Foraging") is not Point button)
                {
                    TakePicture("forage-lost");
                    itemNote = menu is null ? "the key didn't open the menu" : "no line for it on the first page";
                    itemSettleUntil = Game1.ticks + 1;
                    forageStep = 0;
                    speed = savedSpeedForGo;
                    drawEvery = savedDrawForGo;
                    return;
                }
                MoveToUi(button.X, button.Y);
                break;
            case 6:
                TakePicture("forage-start");
                Tool("mousedown 1");
                forageNext = Game1.ticks + 6;
                break;
            default:
                if (scenario.Pick == "menu")
                    Tool("mouseup 1");
                forageStep = 0;
                speed = savedSpeedForGo;
                drawEvery = savedDrawForGo;
                forageStarted = true;
                scenarioStart = Game1.ticks;
                break;
        }
    }

    /// <summary>What fell and is still on the ground, where a farmer could stand near enough for it to be drawn in.</summary>
    private static List<string> StillFallen()
    {
        Farmer player = Game1.player;
        // (Wherever in its tile the farmer comes to a stop: half a tile off the reach.)
        float pull = player.GetAppliedMagneticRadius() - 36f;
        var still = new List<string>();
        foreach ((string name, HashSet<Point> tiles) in WildWorld.WalkedTo(Game1.currentLocation!, player.TilePoint))
        {
            GameLocation place = Game1.currentLocation!.NameOrUniqueName == name ? Game1.currentLocation : Game1.getLocationFromName(name);
            foreach (Debris debris in place.debris)
            {
                if (debris.Chunks.Count == 0 || (debris.item is null && string.IsNullOrEmpty(debris.itemId.Value)))
                    continue;
                // (An acorn, a maple seed or a pine cone: a squirrel has run up a tree. No bush and no hole gives those.)
                if ((debris.item?.QualifiedItemId ?? debris.itemId.Value) is "(O)309" or "(O)310" or "(O)311" or "309" or "310" or "311")
                    continue;
                Vector2 at = debris.Chunks[0].position.Value + new Vector2(32f, 32f);
                if (tiles.Any(tile => Math.Abs(tile.X * 64f + 32f - at.X) <= pull && Math.Abs(tile.Y * 64f + 32f - at.Y) <= pull))
                    still.Add($"{name}:{at.X / 64f:0.0},{at.Y / 64f:0.0} {debris.item?.QualifiedItemId ?? debris.itemId.Value}"
                        + (player.couldInventoryAcceptThisItem(debris.item ?? ItemRegistry.Create(debris.itemId.Value)) ? "" : " (no room for it)"));
            }
        }
        return still;
    }

    private void FinishForage(string? note)
    {
        Farmer player = Game1.player;
        itemSettleUntil = 0;
        note ??= itemNote;
        if (walkKeyUp != 0)
        {
            Tool($"keyup {walkKey}");
            walkKeyUp = 0;
        }
        AccessTools.Property(ForageType, "Log")!.SetValue(null, null);
        AccessTools.Property(WalkPilotType, "Log")!.SetValue(null, null);
        AccessTools.Property(ErrandType, "Log")!.SetValue(null, null);
        AccessTools.Property(MinePilotType, "Log")!.SetValue(null, null);
        object tally = AccessTools.Property(ForageType, "Report")!.GetValue(ForageNow)!;
        var said = new Dictionary<string, object?>();
        foreach (FieldInfo field in tally.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
            said[field.Name] = field.GetValue(tally);
        var pack = new Dictionary<string, int>();
        foreach (Item? item in player.Items)
        {
            if (item is not null and not StardewValley.Tool and not StardewValley.Objects.Furniture)
                pack[item.QualifiedItemId] = pack.GetValueOrDefault(item.QualifiedItemId) + item.Stack;
        }
        var still = new HashSet<(string, Point)>(forageLeft?.Select(thing => (thing.Place, thing.Tile)) ?? WildWorld.WildThings().Select(thing => (thing.Place.NameOrUniqueName, thing.Tile)));
        List<WildWorld.Grown> left = forageGrown.Where(thing => still.Contains((thing.Place, thing.Tile))).ToList();
        Point at = player.TilePoint;
        var result = new Dictionary<string, object?>
        {
            ["name"] = scenario.Name,
            ["kind"] = "forage",
            ["ticks"] = itemStopTick,
            ["note"] = note,
            ["how"] = said["How"]!.ToString(),
            ["ended"] = said["Ended"],
            ["note2"] = said["Note"],
            ["got"] = said["Got"],
            ["leftWhy"] = said["Left"],
            ["round"] = said["Places"],
            ["picked"] = said["Picked"],
            ["shaken"] = said["Shaken"],
            ["dug"] = said["Dug"],
            ["walks"] = said["Walks"],
            ["rounds"] = said["Rounds"],
            ["slowestMs"] = Math.Round((double)said["SlowestMs"]!, 1),
            ["slowestAt"] = said["SlowestAt"],
            ["dice"] = forageDice,
            ["free"] = player.freeSpotsInInventory(),
            ["grown"] = forageGrown.GroupBy(thing => thing.Kind).ToDictionary(group => group.Key, group => group.Count()),
            ["inReach"] = forageGrown.Count(thing => thing.Reach),
            ["left"] = left.Where(thing => thing.Reach).Select(thing => thing.ToString()).ToList(),
            ["leftFar"] = left.Where(thing => !thing.Reach).Select(thing => thing.ToString()).ToList(),
            ["onGround"] = StillFallen(),
            ["pack"] = pack,
            ["slot"] = player.CurrentToolIndex,
            ["slotBefore"] = forageSlot,
            ["tilled"] = Tilled() - forageTilled,
            ["tools"] = player.Items.Take(12).Select(item => item?.QualifiedItemId ?? "").ToList(),
            ["from"] = $"{walkFromPlace?.NameOrUniqueName}:{walkFromTile.X},{walkFromTile.Y}",
            ["end"] = $"{Game1.currentLocation.NameOrUniqueName}:{at.X},{at.Y}",
            ["endPlace"] = Game1.currentLocation.NameOrUniqueName,
            ["places"] = foragePlaces.ToList(),
            ["lines"] = forageLines.ToList(),
            ["said"] = forageSaid.ToList(),
            ["open"] = Game1.activeClickableMenu?.GetType().Name ?? "",
            ["walked"] = Math.Round(itemWalked, 1),
            ["health"] = player.health,
            ["energy"] = player.Stamina,
            ["time"] = Game1.timeOfDay,
            ["home"] = HomeStage,
            ["errand"] = ErrandActive,
            ["walking"] = (bool)AccessTools.Property(WalkPilotType, "ActiveHere")!.GetValue(null)!,
            ["farming"] = FarmActive,
            ["canMove"] = player.CanMove || HomeStage == "Going",
            ["notes"] = itemNotes.ToList(),
            ["bars"] = Bars.Report(),
            ["cost"] = Cost.Report(),
            ["slow"] = Cost.SlowOnes(),
            ["seconds"] = Math.Round((System.Diagnostics.Stopwatch.GetTimestamp() - forageBegan) / (double)System.Diagnostics.Stopwatch.Frequency, 1),
            ["farmhand"] = !Game1.IsMasterGame,
        };
        if (plan.Out.Length > 0)
            File.AppendAllText(plan.Out, JsonConvert.SerializeObject(result) + "\n");
        if (plan.Trace.Length > 0 && itemLog.Count > 0)
            File.AppendAllText(plan.Trace, $"===== {scenario.Name} =====\n" + string.Join("\n", itemLog) + "\n");
        itemLog.Clear();
        Monitor.Log($"Lab [{scenarioIndex + 1}/{plan.Scenarios.Count}] {scenario.Name}: {result["how"]}: {result["ended"]} ({itemStopTick} ticks, {result["end"]}).", LogLevel.Info);

        AccessTools.Method(ErrandType, "Reset")!.Invoke(ErrandNow, null);
        AccessTools.Method(WalkPilotType, "Reset")!.Invoke(WalkPilotNow, null);
        AccessTools.Method(HomePilotType, "Reset")!.Invoke(HomePilotNow, null);
        AccessTools.Method(FarmPilotType, "Reset")!.Invoke(AccessTools.Property(FarmPilotType, "Instance")!.GetValue(null), null);
        if (Game1.activeClickableMenu is not null)
            Game1.exitActiveMenu();
        Game1.eventUp = false;
        foreach (Action undo in Enumerable.Reverse(itemUndo))
            undo();
        itemUndo.Clear();
        Game1.hudMessages.Clear();
        player.health = player.maxHealth;
        phase = Phase.Between;
        waitUntil = Game1.ticks + 30;
    }
}
