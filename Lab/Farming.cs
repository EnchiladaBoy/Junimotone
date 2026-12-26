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
using StardewValley.Extensions;
using StardewValley.Menus;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;
using StardewValley.Tools;

namespace JunimotoneLab;

/// <summary>
/// Farming scenarios (<c>"Kind": "farming"</c>): build a patch of ground from a little map, hand over tools
/// and seeds, mark the fields, start the farm chores the way the farming key does, and then write down
/// what the ground looks like, looked at afresh. Nothing here trusts the mod's own counts: the map
/// afterwards, what's in the backpack and how often each tool was really used are the lab's own readings.
/// <para>The map's letters, one per tile:</para>
/// <list type="bullet">
/// <item><c>.</c> bare ground; <c>e</c> empty tilled soil; <c>u</c> a growing crop that needs water; <c>w</c> one that's been watered;</item>
/// <item><c>R</c> a ripe crop picked by hand (parsnip); <c>G</c> a ripe one that grows back (blueberry); <c>S</c> a ripe one that needs a scythe (wheat); <c>F</c> a ripe flower (tulip); <c>D</c> a dead crop; <c>T</c> a growing trellis crop (hops);</item>
/// <item><c>x</c> weeds; <c>s</c> a stone; <c>t</c> a twig; <c>g</c> grass; <c>p</c> a sapling; <c>Y</c> a tree; <c>M</c> a large stump; <c>L</c> a large log; <c>B</c> a boulder (the last three cover this tile and the three right of and below it);</item>
/// <item><c>v</c> a growing crop that has sprouted (cauliflower, watered); <c>a</c> a keg with something finished in it, <c>m</c> one that's still working; <c>z</c> a tapper that's full; <c>E</c> a fruit tree with three apricots, <c>b</c> a tea bush to pick (from day 22 of the month), <c>&amp;</c> one in a garden pot; <c>o</c> wild horseradish lying about; <c>d</c> an artifact spot; <c>#</c> soil with quality fertilizer in it;</item>
/// <item><c>C</c> a chest; <c>f</c> a fence, <c>|</c> a gate that's shut, <c>/</c> one that's open; <c>P</c> a path; <c>K</c> a sprinkler, <c>Q</c> a quality sprinkler; <c>W</c> an egg on the floor; <c>%</c> a crab pot with a crab in it; <c>A</c> a scarecrow; <c>U</c> a fruit tree; <c>Z</c> a tree with a tapper on it; <c>O</c> a garden pot with a thirsty crop.</item>
/// </list>
/// The map written afterwards uses the same letters, with <c>c</c> for any growing crop, <c>y</c> for a tree's stump and <c>?</c> for anything else.
/// </summary>
internal sealed partial class LabEntry
{
    private bool IsFarming => scenario.Kind.Equals("farming", StringComparison.OrdinalIgnoreCase);

    /// <summary>Bare ground left clear all round the plot, in tiles.</summary>
    private int FarmMargin => Math.Max(2, scenario.Margin);

    private GameLocation? farmPlace;
    private Point farmOrigin;
    private int farmWidth, farmHeight;
    private List<string> farmBefore = new();
    private Dictionary<string, int> farmPackBefore = new();
    private readonly List<string> farmLog = new();
    private float farmEnergyUsed, farmLastEnergy, farmWalked;
    private Vector2 farmLastPosition;
    private int farmStopTick, farmSettleUntil;
    private string? farmNote;
    private Item? farmFirstItem;
    private Vector2 farmSteerFrom;
    private float farmSteerMoved;
    private int farmSteerUses;
    private readonly Dictionary<string, bool[,]> farmGround = new();
    private bool farmMarking, farmStillMarking, farmStartedByMouse, farmRan;
    private readonly List<string> farmBarSeen = new();
    private int farmMarkUntil;
    private string farmMarksSaved = "";
    private List<string> farmMarksRead = new();

    private static Type FarmPilotType => AccessTools.TypeByName("Junimotone.Farming.FarmPilot") ?? throw new InvalidOperationException("Junimotone has no farm pilot");
    private static object FarmPilotNow => AccessTools.Property(FarmPilotType, "Instance")!.GetValue(null) ?? throw new InvalidOperationException("The farm pilot isn't running");
    private static bool FarmActive => (bool)AccessTools.Property(FarmPilotType, "ActiveHere")!.GetValue(null)!;

    /*********
    ** Getting there
    *********/
    private void TravelToFarming()
    {
        BuildElsewhere();
        GameLocation place = InAnimalHouse ? HouseFor(scenario.House) : Game1.getLocationFromName(scenario.Place) ?? throw new InvalidOperationException($"No place called '{scenario.Place}'");
        farmPlace = place;
        farmHeight = scenario.Plot.Count;
        farmWidth = scenario.Plot.Count == 0 ? 0 : scenario.Plot.Max(row => row.Length);
        if (farmWidth == 0)
            throw new InvalidOperationException("A farming scenario needs a Plot");
        if (InAnimalHouse)
        {
            int[] corner = scenario.HouseTile.Split(',').Select(int.Parse).ToArray();
            farmOrigin = new Point(corner[0], corner[1]);
        }
        else
        {
            farmOrigin = FindGround(place, farmWidth + FarmMargin * 2, farmHeight + FarmMargin * 2, !scenario.Undiggable);
            farmOrigin = new Point(farmOrigin.X + FarmMargin, farmOrigin.Y + FarmMargin);
        }
        // The farmer starts in the margin, at the plot's top-left corner.
        Point start = new(farmOrigin.X - 1, farmOrigin.Y - 1);
        if (!InAnimalHouse)
            ClearGround(place, farmOrigin.X - FarmMargin, farmOrigin.Y - FarmMargin, farmWidth + FarmMargin * 2, farmHeight + FarmMargin * 2);
        if (scenario.StartIn.Length > 0)
            (place, start) = StartingPoint();
        farmStart = (place, start);
        if (!ReferenceEquals(Game1.currentLocation, place))
            Game1.warpFarmer(place.NameOrUniqueName, start.X, start.Y, 2);
        else
            Game1.player.Position = new Vector2(start.X * 64f, start.Y * 64f);
    }

    private bool FarmingInPlace()
    {
        if (Game1.currentLocation is not { } here || here.NameOrUniqueName != farmStart.Place.NameOrUniqueName)
            return false;
        // (A farmhand's copy of a place comes from the host on arriving: it isn't the one there was before.)
        if (here.NameOrUniqueName == farmPlace?.NameOrUniqueName)
            farmPlace = here;
        return true;
    }

    /// <summary>
    /// The top-left tile of a block of open ground this big with nothing built on it (the same one every
    /// time): ground that can be dug, or, to test that it's left alone, ground that can't.
    /// </summary>
    private Point FindGround(GameLocation place, int width, int height, bool diggable, bool last = false)
    {
        xTile.Layers.Layer back = place.map.RequireLayer("Back");
        int mapWidth = back.LayerWidth, mapHeight = back.LayerHeight;
        string key = $"{place.NameOrUniqueName}/{diggable}";
        if (!farmGround.TryGetValue(key, out bool[,]? good))
        {
            good = new bool[mapWidth, mapHeight];
            xTile.Layers.Layer buildings = place.map.RequireLayer("Buildings");
            for (int y = 0; y < mapHeight; y++)
            {
                for (int x = 0; x < mapWidth; x++)
                {
                    good[x, y] = back.Tiles[x, y] is not null && (place.doesTileHaveProperty(x, y, "Diggable", "Back") is not null) == diggable && buildings.Tiles[x, y] is null
                        && !place.isWaterTile(x, y) && place.getBuildingAt(new Vector2(x, y)) is null
                        && place.isTilePassable(new xTile.Dimensions.Location(x, y), Game1.viewport);
                }
            }
            farmGround[key] = good;
        }
        Point? found = null;
        for (int y = 2; y + height < mapHeight - 2; y++)
        {
            for (int x = 2; x + width < mapWidth - 2; x++)
            {
                bool fits = true;
                for (int dy = 0; dy < height && fits; dy++)
                {
                    for (int dx = 0; dx < width && fits; dx++)
                        fits = good[x + dx, y + dy];
                }
                if (fits && !last)
                    return new Point(x, y);
                if (fits)
                    found = new Point(x, y);
            }
        }
        if (found is Point end)
            return end;
        throw new InvalidOperationException($"No {width} by {height} block of {(diggable ? "diggable" : "undiggable")} ground in {place.NameOrUniqueName}");
    }

    private static void ClearGround(GameLocation place, int left, int top, int width, int height)
    {
        var area = new Rectangle(left, top, width, height);
        foreach (Vector2 tile in place.objects.Keys.Where(tile => area.Contains((int)tile.X, (int)tile.Y)).ToList())
            place.objects.Remove(tile);
        foreach (Vector2 tile in place.terrainFeatures.Keys.Where(tile => area.Contains((int)tile.X, (int)tile.Y)).ToList())
            place.terrainFeatures.Remove(tile);
        place.resourceClumps.RemoveWhere(clump => new Rectangle((int)clump.Tile.X, (int)clump.Tile.Y, clump.width.Value, clump.height.Value).Intersects(area));
        var pixels = new Rectangle(left * 64, top * 64, width * 64, height * 64);
        place.largeTerrainFeatures.RemoveWhere(feature => feature.getBoundingBox().Intersects(pixels));
        place.debris.RemoveWhere(_ => true);
    }

    /*********
    ** Setting up
    *********/
    private void BeginFarming()
    {
        Farmer player = Game1.player;
        GameLocation place = farmPlace!;

        // Every scenario starts from the mod's own default farming settings.
        object config = Config;
        PropertyInfo farming = AccessTools.Property(config.GetType(), "Farming")!;
        farming.SetValue(config, Activator.CreateInstance(farming.PropertyType));
        var settings = new Dictionary<string, string>(plan.Config);
        foreach (var pair in scenario.Config)
            settings[pair.Key] = pair.Value;
        settings["Test.StockMeadow"] = "false";
        settings.TryAdd("Hands.Arbitrate", "true");
        foreach (var pair in settings)
            SetConfig(pair.Key, pair.Value);

        // The ground.
        if (!InAnimalHouse)
            ClearGround(place, farmOrigin.X - FarmMargin, farmOrigin.Y - FarmMargin, farmWidth + FarmMargin * 2, farmHeight + FarmMargin * 2);
        // What the game has strewn about the rest of the place would be collected too: only what's in the plot counts.
        foreach (Vector2 at in place.objects.Keys.Where(at => place.objects[at].isSpawnedObject.Value || place.objects[at].QualifiedItemId is "(O)590" or "(O)SeedSpot").ToList())
            place.objects.Remove(at);
        farmAnimals.Clear();
        StockAnimals(place, scenario.Animals);
        for (int y = 0; y < farmHeight; y++)
        {
            string row = scenario.Plot[y];
            for (int x = 0; x < row.Length; x++)
                Build(place, row[x], new Vector2(farmOrigin.X + x, farmOrigin.Y + y));
        }
        if (scenario.Fence)
        {
            // A ring one tile outside the margin's inner edge: the farmer and the plot inside, everything else out.
            int left = farmOrigin.X - FarmMargin, top = farmOrigin.Y - FarmMargin, right = farmOrigin.X + farmWidth + FarmMargin - 1, bottom = farmOrigin.Y + farmHeight + FarmMargin - 1;
            for (int x = left; x <= right; x++)
            {
                PlaceFence(place, new Vector2(x, top));
                PlaceFence(place, new Vector2(x, bottom));
            }
            for (int y = top + 1; y < bottom; y++)
            {
                PlaceFence(place, new Vector2(left, y));
                PlaceFence(place, new Vector2(right, y));
            }
        }

        StockChests(place);
        SetUpElsewhere();

        // The fields.
        object marker = AccessTools.Property(AccessTools.TypeByName("Junimotone.Farming.FieldMarker"), "Instance")!.GetValue(null)!;
        object marks = AccessTools.Property(marker.GetType(), "Marks")!.GetValue(marker)!;
        string placeName = place.NameOrUniqueName;
        AccessTools.Method(marks.GetType(), "Clear")!.Invoke(marks, new object[] { placeName });
        Type rect = AccessTools.TypeByName("Junimotone.Core.TileRect");
        foreach (string field in scenario.Fields)
        {
            int[] n = field.Split(',').Select(int.Parse).ToArray();
            object mark = Activator.CreateInstance(rect, farmOrigin.X + n[0], farmOrigin.Y + n[1], n[2], n[3])!;
            AccessTools.Method(marks.GetType(), "Add")!.Invoke(marks, new[] { placeName, mark });
        }
        AccessTools.Method(marker.GetType(), "Save")!.Invoke(marker, null);

        // Or marked the way the player marks them: marking mode on, the tool button down on one tile and up on another.
        // The backpack.
        if (player.UsingTool)
            player.completelyStopAnimatingOrDoingAction();
        player.CanMove = true;
        player.MaxItems = 36;
        while (player.Items.Count < player.MaxItems)
            player.Items.Add(null);
        for (int i = 0; i < player.Items.Count; i++)
            player.Items[i] = null;
        // (Spread out: tools on the first row, seeds and fertilizer on the second, food on the third.)
        int toolSlot = 0, giveSlot = scenario.Spread ? 12 : -1, foodSlot = scenario.Spread ? 24 : -1;
        foreach (string name in scenario.Tools.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            Item tool = MakeTool(name);
            if (tool is WateringCan can && scenario.CanWater >= 0)
                can.WaterLeft = scenario.CanWater;
            player.Items[toolSlot++] = tool;
        }
        foreach (string entry in scenario.Give.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] parts = entry.Split('*');
            Item item = ItemRegistry.Create(parts[0], parts.Length > 1 ? int.Parse(parts[1]) : 1);
            bool food = item is StardewValley.Object { Edibility: > 0 };
            int slot = !scenario.Spread ? toolSlot++ : food ? foodSlot++ : giveSlot++;
            player.Items[slot] = item;
        }
        if (scenario.FullPack)
        {
            for (int i = 0; i < player.Items.Count; i++)
                player.Items[i] ??= ItemRegistry.Create("(O)388", 999);
        }
        player.CurrentToolIndex = 0;
        farmFirstItem = player.Items[0];

        // The farmer and the clock.
        if (scenario.MaxEnergy > 0)
            player.maxStamina.Value = scenario.MaxEnergy;
        player.health = player.maxHealth;
        player.Stamina = scenario.Energy > 0 ? scenario.Energy : player.MaxStamina;
        player.temporarilyInvincible = false;
        player.ClearBuffs();
        player.professions.Remove(Farmer.agriculturist);
        if (scenario.Agriculturist)
            player.professions.Add(Farmer.agriculturist);
        player.Position = new Vector2(farmStart.Tile.X * 64f, farmStart.Tile.Y * 64f);
        player.faceDirection(2);
        // (Waking up in bed: the game counts the bed as stepped on already.)
        if (scenario.StartIn == "bed")
            Game1.currentLocation.lastTouchActionLocation = farmStart.Tile.ToVector2();
        Game1.timeOfDay = scenario.StartTime;
        Game1.gameTimeInterval = 0;

        farmRan = farmStartedByMouse = farmStillMarking = false;
        farmBefore = Snap(place, out _, out _);
        farmPackBefore = PackCounts(player);
        farmLog.Clear();
        farmEnergyUsed = 0f;
        farmLastEnergy = player.Stamina;
        farmWalked = 0f;
        farmLastPosition = player.Position;
        farmStopTick = 0;
        farmSettleUntil = 0;
        farmNote = null;
        farmSteerMoved = 0f;
        farmSteerUses = 0;
        FarmWatch.Reset();
        tourSeen.Clear();
        tourFirst.Clear();
        tourWalkSince = -1;

        foreach (Type pilot in new[] { FarmPilotType, WalkPilotType })
            AccessTools.Property(pilot, "Log")?.SetValue(null, scenario.Verbose ? new Action<string>(line => farmLog.Add($"t{Game1.ticks - scenarioStart} {line}")) : null);
        // The marking comes last, with everything else in place: it can start the work by itself.
        scenarioStart = Game1.ticks;
        string begin = scenario.ClearMode ? "BeginClearing" : "Begin";
        farmBarSeen.Clear();
        if (scenario.Mark.Count > 0)
        {
            farmMarking = (bool)AccessTools.Method(marker.GetType(), begin, Type.EmptyTypes)!.Invoke(marker, null)!;
            Point At(string[] n, int i) => new(farmOrigin.X + int.Parse(n[i]), farmOrigin.Y + int.Parse(n[i + 1]));
            foreach (string step in scenario.Mark)
            {
                string[] parts = step.Split(':', 2);
                string[] n = parts.Length > 1 ? parts[1].Split(',') : Array.Empty<string>();
                switch (parts[0])
                {
                    case "drag":
                        AccessTools.Method(marker.GetType(), "HoldStart")!.Invoke(marker, new object[] { At(n, 0) });
                        AccessTools.Method(marker.GetType(), "HoldEnd")!.Invoke(marker, new object[] { At(n, 2), true });
                        break;
                    case "click":
                        AccessTools.Method(marker.GetType(), "Click")!.Invoke(marker, new object[] { At(n, 0) });
                        break;
                    case "remove":
                        AccessTools.Method(marker.GetType(), "RemoveAt")!.Invoke(marker, new object[] { At(n, 0) });
                        break;
                    case "bar":
                        if (!(bool)AccessTools.Method(marker.GetType(), "PressBar")!.Invoke(marker, new object[] { parts[1] })!)
                            farmBarSeen.Add($"no button '{parts[1]}'");
                        break;
                    case "cancel":
                        AccessTools.Method(marker.GetType(), "Cancel")!.Invoke(marker, null);
                        break;
                    case "key":
                        AccessTools.Method(marker.GetType(), "FinishAndStart")!.Invoke(marker, null);
                        break;
                    case "buttons":
                        // Write down which of these buttons the bar has just now.
                        foreach (string label in parts[1].Split('|'))
                            farmBarSeen.Add($"{label}: {(AccessTools.Method(marker.GetType(), "ButtonCentre")!.Invoke(marker, new object[] { label }) is null ? "no" : "yes")}");
                        break;
                    default:
                        throw new InvalidOperationException($"The lab doesn't know how to '{parts[0]}' a field");
                }
            }
        }

        // Or with a real mouse: marking mode on, and the pointer's steps queued for the ticks to come.
        if (scenario.Mouse.Count > 0)
        {
            farmMarking = (bool)AccessTools.Method(marker.GetType(), begin, Type.EmptyTypes)!.Invoke(marker, null)!;
            BeginMouse(scenario.Mouse);
        }

        if (scenario.Mark.Count == 0 && scenario.Mouse.Count == 0)
            ReadMarksBack(marker);

        phase = Phase.Running;
        if (scenario.Mark.Count > 0 || scenario.Mouse.Count > 0)
        {
            // Stay in marking mode for a few drawn frames (the overlay is part of what's being tried), then press the key.
            farmMarkUntil = Game1.ticks + 150;
            return;
        }
        StartFarming();
    }

    /// <summary>Read the marks back the way a loaded save is read: forget what's in memory, and ask again.</summary>
    private void ReadMarksBack(object marker)
    {
        Type rect = AccessTools.TypeByName("Junimotone.Core.TileRect");
        AccessTools.Method(marker.GetType(), "Forget")!.Invoke(marker, null);
        farmMarksSaved = Game1.player.modData.TryGetValue("EnchiladaBoy.Junimotone/Fields", out string? saved) ? saved : "";
        farmMarksRead = new List<string>();
        foreach (object mark in (System.Collections.IEnumerable)AccessTools.Property(marker.GetType(), "Here")!.GetValue(marker)!)
        {
            int Part(string name) => (int)AccessTools.Property(rect, name)!.GetValue(mark)!;
            farmMarksRead.Add($"{Part("X") - farmOrigin.X},{Part("Y") - farmOrigin.Y},{Part("Width")},{Part("Height")}");
        }
    }

    private void StartFarming()
    {
        farmMarkUntil = 0;
        scenarioStart = Game1.ticks;
        farmRan = true;
        // (Marking may have started it already: the bar's Start farming, the farming key, an area to clear.)
        if (FarmActive)
            return;
        bool started;
        foreach ((string name, Character animal) in farmAnimals)
        {
            // (On the farmer's own tile, near its lower edge: there a tool the game swings straight ahead goes right past it.)
            if (name.Split(':').Contains("here"))
                animal.Position += new Vector2(Game1.player.TilePoint.X * 64 + 32, Game1.player.TilePoint.Y * 64 + 56) - animal.GetBoundingBox().Center.ToVector2();
        }
        if (scenario.Clear.Length > 0)
        {
            int[] n = scenario.Clear.Split(',').Select(int.Parse).ToArray();
            object area = Activator.CreateInstance(AccessTools.TypeByName("Junimotone.Core.TileRect"), farmOrigin.X + n[0], farmOrigin.Y + n[1], n[2], n[3])!;
            started = (bool)AccessTools.Method(FarmPilotType, "StartClearing")!.Invoke(FarmPilotNow, new[] { area })!;
        }
        else
            started = (bool)AccessTools.Method(FarmPilotType, "Start", Type.EmptyTypes)!.Invoke(FarmPilotNow, null)!;
        if (!started)
            FinishFarming("didn't start");
    }

    /// <summary>The fields marked where the farmer is, as the mod has them now, counted from the plot's top-left tile.</summary>
    private List<string> MarksNow()
    {
        object marker = AccessTools.Property(AccessTools.TypeByName("Junimotone.Farming.FieldMarker"), "Instance")!.GetValue(null)!;
        Type rect = AccessTools.TypeByName("Junimotone.Core.TileRect");
        var marks = new List<string>();
        foreach (object mark in (System.Collections.IEnumerable)AccessTools.Property(marker.GetType(), "Here")!.GetValue(marker)!)
        {
            int Part(string name) => (int)AccessTools.Property(rect, name)!.GetValue(mark)!;
            marks.Add($"{Part("X") - farmOrigin.X},{Part("Y") - farmOrigin.Y},{Part("Width")},{Part("Height")}");
        }
        return marks;
    }

    private static Item MakeTool(string name)
    {
        int level = 0;
        if (name.Length > 0 && char.IsDigit(name[^1]))
        {
            level = name[^1] - '0';
            name = name.Substring(0, name.Length - 1);
        }
        string metal = level switch { 1 => "Copper", 2 => "Steel", 3 => "Gold", 4 => "Iridium", _ => "" };
        return name switch
        {
            "can" => ItemRegistry.Create($"(T){metal}WateringCan"),
            "hoe" => ItemRegistry.Create($"(T){metal}Hoe"),
            "pickaxe" => ItemRegistry.Create($"(T){metal}Pickaxe"),
            "axe" => ItemRegistry.Create($"(T){metal}Axe"),
            "scythe" => ItemRegistry.Create("(W)47"),
            "pail" => ItemRegistry.Create("(T)MilkPail"),
            "shears" => ItemRegistry.Create("(T)Shears"),
            _ => throw new InvalidOperationException($"No tool called '{name}'"),
        };
    }

    private static void PlaceFence(GameLocation place, Vector2 tile)
    {
        place.objects.Remove(tile);
        place.terrainFeatures.Remove(tile);
        place.objects.Add(tile, new Fence(tile, "322", isGate: false));
    }

    /// <summary>Put what a letter of the map stands for on a tile.</summary>
    private static void Build(GameLocation place, char what, Vector2 tile)
    {
        HoeDirt Soil(bool watered = false)
        {
            var dirt = new HoeDirt(watered ? HoeDirt.watered : HoeDirt.dry, place);
            place.terrainFeatures[tile] = dirt;
            return dirt;
        }
        Crop Plant(HoeDirt dirt, string seed, bool ripe)
        {
            var crop = new Crop(seed, (int)tile.X, (int)tile.Y, place);
            if (ripe)
                crop.growCompletely();
            dirt.crop = crop;
            return crop;
        }
        void Put(string id)
        {
            var obj = ItemRegistry.Create<StardewValley.Object>(id);
            obj.TileLocation = tile;
            place.objects[tile] = obj;
        }

        switch (what)
        {
            case '.':
            case ' ':
                break;
            case 'e':
                Soil();
                break;
            case 'u':
                Plant(Soil(), "472", ripe: false);
                break;
            case 'w':
                Plant(Soil(watered: true), "472", ripe: false);
                break;
            case 'R':
                Plant(Soil(watered: true), "472", ripe: true);
                break;
            case 'G':
                Plant(Soil(watered: true), "481", ripe: true);
                break;
            case 'S':
                Plant(Soil(watered: true), "483", ripe: true);
                break;
            case 'F':
                Plant(Soil(watered: true), "427", ripe: true);
                break;
            case 'D':
                Plant(Soil(), "472", ripe: false).Kill();
                break;
            case 'T':
                Plant(Soil(), "302", ripe: false);
                break;
            case 'v':
                Plant(Soil(watered: true), "474", ripe: false).currentPhase.Value = 2;
                break;
            case '#':
                Soil().fertilizer.Value = "(O)369";
                break;
            case 'a':
            case 'm':
                Put("(BC)12");
                place.objects[tile].heldObject.Value = ItemRegistry.Create<StardewValley.Object>("(O)348");
                place.objects[tile].readyForHarvest.Value = what == 'a';
                place.objects[tile].MinutesUntilReady = what == 'a' ? 0 : 5000;
                break;
            case '7':
            case '8':
                // A cask: with wine as good as it gets, and with some that's still ageing (it could be taken out, and shouldn't be).
                place.objects[tile] = new Cask(tile) { heldObject = { Value = ItemRegistry.Create<StardewValley.Object>("(O)348", 1, what == '7' ? 4 : 1) }, readyForHarvest = { Value = what == '7' }, MinutesUntilReady = what == '7' ? 0 : 999999 };
                break;
            case 'z':
                place.terrainFeatures[tile] = new Tree("1", Tree.treeStage);
                ((Tree)place.terrainFeatures[tile]).tapped.Value = true;
                Put("(BC)105");
                place.objects[tile].heldObject.Value = ItemRegistry.Create<StardewValley.Object>("(O)725");
                place.objects[tile].readyForHarvest.Value = true;
                break;
            case 'E':
                var bearing = new FruitTree("629", FruitTree.treeStage);
                for (int i = 0; i < 3; i++)
                    bearing.fruit.Add(ItemRegistry.Create("(O)634"));
                place.terrainFeatures[tile] = bearing;
                break;
            case 'b':
                var tea = new Bush(tile, Bush.greenTeaBush, place);
                tea.datePlanted.Value = -100;
                tea.tileSheetOffset.Value = 1;
                place.terrainFeatures[tile] = tea;
                break;
            case '&':
                var teaPot = new IndoorPot(tile);
                teaPot.hoeDirt.Value.crop = null;
                teaPot.bush.Value = new Bush(tile, Bush.greenTeaBush, place) { inPot = { Value = true } };
                teaPot.bush.Value.datePlanted.Value = -100;
                teaPot.bush.Value.tileSheetOffset.Value = 1;
                place.objects[tile] = teaPot;
                break;
            case 'o':
                Put("(O)16");
                place.objects[tile].IsSpawnedObject = true;
                break;
            case 'd':
                Put("(O)590");
                break;
            case 'x':
                Put("(O)784");
                break;
            case 's':
                Put("(O)343");
                break;
            case 't':
                Put("(O)294");
                break;
            case 'g':
                place.terrainFeatures[tile] = new Grass(Grass.springGrass, 4);
                break;
            case 'p':
                place.terrainFeatures[tile] = new Tree("1", 1);
                break;
            case 'Y':
                place.terrainFeatures[tile] = new Tree("1", Tree.treeStage);
                break;
            case 'M':
                place.resourceClumps.Add(new ResourceClump(ResourceClump.stumpIndex, 2, 2, tile));
                break;
            case 'L':
                place.resourceClumps.Add(new ResourceClump(ResourceClump.hollowLogIndex, 2, 2, tile));
                break;
            case 'B':
                place.resourceClumps.Add(new ResourceClump(ResourceClump.boulderIndex, 2, 2, tile));
                break;
            case 'C':
                place.objects[tile] = new Chest(playerChest: true, tile);
                break;
            case 'f':
                place.objects[tile] = new Fence(tile, "322", isGate: false);
                break;
            case '|':
            case '/':
                place.objects[tile] = new Fence(tile, "325", isGate: true);
                ((Fence)place.objects[tile]).gatePosition.Value = what == '/' ? 88 : 0;
                break;
            case 'P':
                place.terrainFeatures[tile] = new Flooring("0");
                break;
            case 'K':
                Put("(O)599");
                break;
            case 'Q':
                Put("(O)621");
                break;
            case 'W':
                Put("(O)176");
                place.objects[tile].IsSpawnedObject = true;
                break;
            case '%':
                place.objects[tile] = new CrabPot { TileLocation = tile, Location = place, tileIndexToShow = 714 };
                place.objects[tile].heldObject.Value = ItemRegistry.Create<StardewValley.Object>("(O)717");
                place.objects[tile].readyForHarvest.Value = true;
                break;
            case 'A':
                Put("(BC)8");
                break;
            case 'U':
                place.terrainFeatures[tile] = new FruitTree("628", 0);
                break;
            case 'Z':
                var tapped = new Tree("1", Tree.treeStage);
                tapped.tapped.Value = true;
                place.terrainFeatures[tile] = tapped;
                Put("(BC)105");
                break;
            case 'O':
                var pot = new IndoorPot(tile);
                pot.hoeDirt.Value.crop = new Crop("472", (int)tile.X, (int)tile.Y, place);
                place.objects[tile] = pot;
                break;
            default:
                throw new InvalidOperationException($"The plot has a letter the lab doesn't know: '{what}'");
        }
    }

    /*********
    ** Reading the ground
    *********/
    /// <summary>The plot as it is now, in the map's letters; which of its tiles are wet; and what's planted where.</summary>
    private List<string> Snap(GameLocation place, out List<string> wet, out Dictionary<string, string> crops)
    {
        var rows = new List<string>();
        wet = new List<string>();
        crops = new Dictionary<string, string>();
        for (int y = 0; y < farmHeight; y++)
        {
            var row = new char[farmWidth];
            var wetRow = new char[farmWidth];
            for (int x = 0; x < farmWidth; x++)
            {
                var tile = new Vector2(farmOrigin.X + x, farmOrigin.Y + y);
                HoeDirt? dirt = null;
                char what = '.';
                if (place.objects.TryGetValue(tile, out StardewValley.Object? obj))
                {
                    what = obj is CrabPot ? (obj.readyForHarvest.Value ? '%' : '_') : obj is IndoorPot { bush.Value: { } potted } ? (potted.readyForHarvest() ? '&' : '+') : obj is IndoorPot ? 'O' : obj is Chest ? 'C' : obj is Fence { isGate.Value: true } gate ? (gate.isPassable() ? '/' : '|') : obj is Fence ? 'f' : obj.IsSprinkler() ? 'K' : obj.IsScarecrow() ? 'A'
                        : obj.IsWeeds() ? 'x' : obj.IsTwig() ? 't' : obj.IsBreakableStone() ? 's'
                        : obj is Cask cask ? (cask.heldObject.Value is null ? '9' : cask.readyForHarvest.Value ? '7' : '8')
                        : obj.QualifiedItemId == "(BC)12" ? (obj.readyForHarvest.Value ? 'a' : 'm') : obj.QualifiedItemId == "(O)590" ? 'd' : obj.isSpawnedObject.Value ? 'o'
                        : obj.QualifiedItemId == "(BC)105" && obj.readyForHarvest.Value ? 'z'
                        : obj.QualifiedItemId == "(BC)105" && place.terrainFeatures.TryGetValue(tile, out TerrainFeature? under) && under is Tree { tapped.Value: true, stump.Value: false } ? 'Z' : '?';
                    if (obj is IndoorPot pot)
                        dirt = pot.hoeDirt.Value;
                }
                else if (place.terrainFeatures.TryGetValue(tile, out TerrainFeature? feature))
                {
                    switch (feature)
                    {
                        case HoeDirt soil:
                            dirt = soil;
                            what = 'e';
                            break;
                        case Grass:
                            what = 'g';
                            break;
                        case Tree tree:
                            what = tree.stump.Value ? 'y' : tree.growthStage.Value < Tree.treeStage ? 'p' : 'Y';
                            break;
                        case FruitTree fruitTree:
                            what = fruitTree.fruit.Count > 0 ? 'E' : 'U';
                            break;
                        case Bush bush:
                            what = bush.readyForHarvest() ? 'b' : 'q';
                            break;
                        case Flooring:
                            what = 'P';
                            break;
                        default:
                            what = '?';
                            break;
                    }
                }
                foreach (ResourceClump clump in place.resourceClumps)
                {
                    if (!clump.occupiesTile((int)tile.X, (int)tile.Y))
                        continue;
                    int index = clump.parentSheetIndex.Value;
                    what = index == ResourceClump.stumpIndex ? 'M' : index == ResourceClump.hollowLogIndex ? 'L' : index == ResourceClump.boulderIndex ? 'B' : '?';
                }
                if (dirt is not null && what != 'O')
                {
                    Crop? crop = dirt.crop;
                    if (crop is not null)
                    {
                        what = crop.dead.Value ? 'D' : dirt.readyForHarvest() ? 'R' : crop.raisedSeeds.Value ? 'T' : 'c';
                        crops[$"{x},{y}"] = crop.netSeedIndex.Value ?? "";
                    }
                }
                row[x] = what;
                wetRow[x] = dirt is null ? '-' : dirt.isWatered() ? '1' : '0';
            }
            rows.Add(new string(row));
            wet.Add(new string(wetRow));
        }
        return rows;
    }

    private static Dictionary<string, int> PackCounts(Farmer player)
    {
        var counts = new Dictionary<string, int>();
        foreach (Item? item in player.Items)
        {
            if (item is not null)
                counts[item.QualifiedItemId] = counts.GetValueOrDefault(item.QualifiedItemId) + item.Stack;
        }
        return counts;
    }

    /*********
    ** Running
    *********/
    private void RunFarming()
    {
        Farmer player = Game1.player;
        if (farmSettleUntil != 0)
        {
            if (Game1.ticks >= farmSettleUntil || ReferenceEquals(player.Items[0], farmFirstItem))
                FinishFarming(null);
            return;
        }
        WatchChests();
        WatchTour();
        // The clock stands still: the day's length isn't what's being tested.
        Game1.gameTimeInterval = 0;
        Game1.timeOfDay = scenario.StartTime;
        if (farmMarkUntil != 0)
        {
            // (Marking can start the work by itself, and short work can be over before the marking steps are.)
            if (FarmActive)
                farmStartedByMouse = farmRan = true;
            if (StepMouse() || Game1.ticks < farmMarkUntil)
                return;
            // Done marking: the same thing Esc does in marking mode (if a step hasn't ended it already).
            object marker = AccessTools.Property(AccessTools.TypeByName("Junimotone.Farming.FieldMarker"), "Instance")!.GetValue(null)!;
            farmStillMarking = (bool)AccessTools.Property(marker.GetType(), "Marking")!.GetValue(marker)!;
            AccessTools.Method(marker.GetType(), "End")!.Invoke(marker, new object[] { false });
            ReadMarksBack(marker);
            if (scenario.NoStart && !FarmActive)
            {
                farmMarkUntil = 0;
                scenarioStart = Game1.ticks;
                FinishFarming(null);
                return;
            }
            StartFarming();
            return;
        }

        if (player.Stamina < farmLastEnergy)
            farmEnergyUsed += farmLastEnergy - player.Stamina;
        farmLastEnergy = player.Stamina;
        farmWalked += Vector2.Distance(player.Position, farmLastPosition) / 64f;
        farmLastPosition = player.Position;

        int tick = Game1.ticks - scenarioStart;
        foreach (string act in scenario.Act.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] parts = act.Split('@');
            string[] when = parts[1].Split(':');
            if (TickOf(when[0]) is not int at)
                continue;
            int length = when.Length > 1 ? int.Parse(when[1]) : 1;
            if (tick < at || tick >= at + length)
                continue;
            switch (parts[0])
            {
                case "steer":
                    // The player's hand on a movement key, as the pilot's own input slot reports it.
                    if (tick == at)
                    {
                        farmSteerFrom = player.Position;
                        farmSteerUses = -FarmWatch.Uses;
                    }
                    SetSteering();
                    if (tick == at + length - 1)
                    {
                        farmSteerMoved = Vector2.Distance(player.Position, farmSteerFrom);
                        farmSteerUses += FarmWatch.Uses;
                    }
                    break;
                case "menu":
                    Game1.activeClickableMenu = new GameMenu();
                    break;
                case "stop":
                    AccessTools.Method(FarmPilotType, "Toggle")!.Invoke(FarmPilotNow, null);
                    break;
                case "comein":
                    ComeIn("Big Barn");
                    break;
                case "hurt":
                    player.health -= 5;
                    break;
                case "message":
                    // What the game does when the farmer picks up a first geode or a lost book.
                    Game1.drawObjectDialogue("You found something.");
                    break;
                case "question":
                    Game1.currentLocation.createQuestionDialogue("Well?", Game1.currentLocation.createYesNoResponses(), "labQuestion");
                    break;
                case "esc":
                    // While Esc is down the game drops whatever is holding keys for the player.
                    typeof(Game1).GetField("inputSimulator", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(null, null);
                    break;
                default:
                    throw new InvalidOperationException($"The lab doesn't know how to '{parts[0]}'");
            }
        }

        if (!FarmActive)
        {
            if (!StartAgain())
                FinishFarming(null);
            return;
        }
        if (tick >= scenario.Ticks)
            FinishFarming("time limit");
    }

    private static void SetSteering()
    {
        if (TourWalking)
        {
            SetWalkSteering();
            return;
        }
        object pilot = FarmPilotNow;
        object runs = AccessTools.Field(FarmPilotType, "runs")!.GetValue(pilot)!;
        object run = AccessTools.Property(runs.GetType(), "Value")!.GetValue(runs)!;
        object input = AccessTools.Field(run.GetType(), "Input")!.GetValue(run)!;
        AccessTools.Field(input.GetType(), "PlayerSteering")!.SetValue(input, true);
    }

    private void FinishFarming(string? note)
    {
        Farmer player = Game1.player;
        if (farmSettleUntil == 0)
        {
            // Stop it, then give it a moment: the toolbar is turned back as soon as the game lets it be.
            farmStopTick = Game1.ticks - scenarioStart;
            farmNote = note;
            if (FarmActive)
                AccessTools.Method(FarmPilotType, "Stop")!.Invoke(FarmPilotNow, new object[] { "Farming stopped: lab" });
            AccessTools.Property(FarmPilotType, "Log")?.SetValue(null, null);
            AccessTools.Property(WalkPilotType, "Log")?.SetValue(null, null);
            if (Game1.activeClickableMenu is not null)
                Game1.exitActiveMenu();
            farmSettleUntil = Game1.ticks + 200;
            return;
        }
        farmSettleUntil = 0;
        note = farmNote;
        GameLocation place = farmPlace!;

        // (What the mod said about a run it never made in this scenario is the last scenario's: leave it out.)
        object tally = AccessTools.Property(FarmPilotType, "Report")!.GetValue(FarmPilotNow)!;
        var said = new Dictionary<string, object?>();
        foreach (FieldInfo field in tally.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
            said[field.Name] = farmRan ? field.GetValue(tally) : field.FieldType == typeof(string) ? "" : field.FieldType == typeof(int) ? 0 : new List<string>();

        List<string> after = Snap(place, out List<string> wet, out Dictionary<string, string> crops);
        Dictionary<string, int> pack = PackCounts(player);
        var gained = new Dictionary<string, int>();
        foreach (string id in pack.Keys.Union(farmPackBefore.Keys))
        {
            int change = pack.GetValueOrDefault(id) - farmPackBefore.GetValueOrDefault(id);
            if (change != 0)
                gained[id] = change;
        }
        int fertilized = 0;
        var fertilizers = new Dictionary<string, string>();
        var placed = new Dictionary<string, string>();
        for (int y = 0; y < farmHeight; y++)
        {
            for (int x = 0; x < farmWidth; x++)
            {
                var tile = new Vector2(farmOrigin.X + x, farmOrigin.Y + y);
                if (place.terrainFeatures.TryGetValue(tile, out TerrainFeature? ground) && ground is HoeDirt fed && fed.HasFertilizer())
                    fertilizers[$"{x},{y}"] = ItemRegistry.QualifyItemId(fed.fertilizer.Value) ?? "";
                if (place.objects.TryGetValue(tile, out StardewValley.Object? put) && (put.IsSprinkler() || put.IsScarecrow()))
                    placed[$"{x},{y}"] = put.QualifiedItemId;
            }
        }
        foreach (TerrainFeature feature in place.terrainFeatures.Values)
        {
            if (feature is HoeDirt dirt && dirt.HasFertilizer() && dirt.Tile.X >= farmOrigin.X && dirt.Tile.X < farmOrigin.X + farmWidth && dirt.Tile.Y >= farmOrigin.Y && dirt.Tile.Y < farmOrigin.Y + farmHeight)
                fertilized++;
        }
        WateringCan? can = player.Items.OfType<WateringCan>().FirstOrDefault();

        var result = new Dictionary<string, object?>
        {
            ["name"] = scenario.Name,
            ["kind"] = "farming",
            ["place"] = place.NameOrUniqueName,
            ["ticks"] = farmStopTick,
            ["note"] = note,
            ["ended"] = said.GetValueOrDefault("Ended"),
            ["notes"] = said.GetValueOrDefault("Notes"),
            ["bars"] = Bars.Report(),
            // What the mod says it did.
            ["said"] = said.Where(pair => pair.Value is int).ToDictionary(pair => pair.Key, pair => pair.Value),
            // What the lab sees.
            ["before"] = farmBefore,
            ["after"] = after,
            ["wet"] = wet,
            ["crops"] = crops,
            ["fertilized"] = fertilized,
            ["fertilizers"] = fertilizers,
            ["placed"] = placed,
            ["growDays"] = place.terrainFeatures.Pairs.Where(pair => pair.Value is HoeDirt { crop: not null }).ToDictionary(pair => $"{(int)pair.Key.X - farmOrigin.X},{(int)pair.Key.Y - farmOrigin.Y}", pair => ((HoeDirt)pair.Value).crop.phaseDays.Where(days => days < 9999).Sum()),
            ["animals"] = AnimalsAfter(),
            ["hayOut"] = place is AnimalHouse barn ? barn.numberOfObjectsWithName("Hay") : 0,
            ["silo"] = Game1.getFarm().piecesOfHay.Value,
            ["indoors"] = InAnimalHouse ? place.objects.Pairs.Select(pair => $"{pair.Value.Name}@{(int)pair.Key.X},{(int)pair.Key.Y}").ToList() : new List<string>(),
            ["root"] = InAnimalHouse ? $"{place.GetRootLocation()?.NameOrUniqueName}: {place.GetRootLocation()?.piecesOfHay.Value}, free {Game1.player.freeSpotsInInventory()}" : "",
            ["lying"] = place.objects.Values.Count(o => o.isSpawnedObject.Value),
            ["pack"] = gained,
            ["waterings"] = FarmWatch.Waterings,
            ["wasted"] = FarmWatch.Wasted,
            ["refills"] = FarmWatch.Refills,
            ["hoeUses"] = FarmWatch.Hoes,
            ["axeUses"] = FarmWatch.Axes,
            ["pickUses"] = FarmWatch.Picks,
            ["canLeft"] = can?.WaterLeft,
            ["energyUsed"] = Math.Round(farmEnergyUsed, 1),
            ["endEnergy"] = Math.Round(player.Stamina, 1),
            ["walked"] = Math.Round(farmWalked, 1),
            ["onTheGround"] = place.debris.Count(d => d.item is not null || !string.IsNullOrEmpty(d.itemId.Value)),
            ["rowsRestored"] = ReferenceEquals(player.Items[0], farmFirstItem),
            ["health"] = player.health,
            ["steerMoved"] = Math.Round(farmSteerMoved, 1),
            ["steerUses"] = farmSteerUses,
            ["farmerTile"] = new[] { player.TilePoint.X - farmOrigin.X, player.TilePoint.Y - farmOrigin.Y },
            ["chests"] = ChestsAfter(),
            ["asked"] = chestQuestions,
            ["questions"] = chestsAsked,
            ["chestsOpened"] = chestsOpened,
            ["runs"] = runsMade,
            ["marksSaved"] = farmMarksSaved,
            ["markingBegan"] = farmMarking,
            ["stillMarking"] = farmStillMarking,
            ["startedByMouse"] = farmStartedByMouse,
            ["mouse"] = mouseSeen.ToList(),
            ["bar"] = farmBarSeen.ToList(),
            ["marksAfter"] = MarksNow(),
            ["marksRead"] = farmMarksRead,
            ["origin"] = new[] { farmOrigin.X, farmOrigin.Y },
            ["went"] = tourSeen.ToList(),
            ["endedIn"] = LabelOf(Game1.currentLocation),
            ["elsewhere"] = ElsewhereAfter(),
        };
        if (plan.Out.Length > 0)
            File.AppendAllText(plan.Out, JsonConvert.SerializeObject(result) + "\n");
        if (plan.Trace.Length > 0 && farmLog.Count > 0)
            File.AppendAllText(plan.Trace, $"===== {scenario.Name} =====\n" + string.Join("\n", farmLog) + "\n");
        farmLog.Clear();
        Monitor.Log($"Lab [{scenarioIndex + 1}/{plan.Scenarios.Count}] {scenario.Name}: {said.GetValueOrDefault("Ended")} ({farmStopTick} ticks, {FarmWatch.Waterings} waterings, {FarmWatch.Refills} refills, {FarmWatch.Hoes} hoe swings).", LogLevel.Info);

        // Leave things as they were found: marking mode off, and the ground.
        object marking = AccessTools.Property(AccessTools.TypeByName("Junimotone.Farming.FieldMarker"), "Instance")!.GetValue(null)!;
        AccessTools.Method(marking.GetType(), "Forget")!.Invoke(marking, null);
        RemoveAnimals();
        ClearElsewhere();
        player.professions.Remove(Farmer.agriculturist);
        if (!InAnimalHouse)
            ClearGround(place, farmOrigin.X - FarmMargin, farmOrigin.Y - FarmMargin, farmWidth + FarmMargin * 2, farmHeight + FarmMargin * 2);
        player.health = player.maxHealth;
        phase = Phase.Between;
        waitUntil = Game1.ticks + 30;
    }
}

/// <summary>Counts how often each farm tool is really used, by listening at the tools themselves.</summary>
internal static class FarmWatch
{
    /// <summary>Uses of the can on a tile; how many of those were on a tile that didn't need it; and how often it was filled.</summary>
    public static int Waterings, Wasted, Refills;
    public static int Hoes, Axes, Picks;

    public static int Uses => Waterings + Refills + Hoes + Axes + Picks;

    public static void Reset() => Waterings = Wasted = Refills = Hoes = Axes = Picks = 0;

    public static void Apply(Harmony harmony)
    {
        var args = new[] { typeof(GameLocation), typeof(int), typeof(int), typeof(int), typeof(Farmer) };
        harmony.Patch(AccessTools.Method(typeof(WateringCan), nameof(WateringCan.DoFunction), args),
            prefix: new HarmonyMethod(typeof(FarmWatch), nameof(BeforeCan)), postfix: new HarmonyMethod(typeof(FarmWatch), nameof(AfterCan)));
        harmony.Patch(AccessTools.Method(typeof(Hoe), nameof(Hoe.DoFunction), args), postfix: new HarmonyMethod(typeof(FarmWatch), nameof(AfterHoe)));
        harmony.Patch(AccessTools.Method(typeof(Axe), nameof(Axe.DoFunction), args), postfix: new HarmonyMethod(typeof(FarmWatch), nameof(AfterAxe)));
        harmony.Patch(AccessTools.Method(typeof(Pickaxe), nameof(Pickaxe.DoFunction), args), postfix: new HarmonyMethod(typeof(FarmWatch), nameof(AfterPick)));
    }

    private static void BeforeCan(WateringCan __instance, GameLocation location, int x, int y, out (int Water, bool Needed) __state)
    {
        var tile = new Vector2(x / 64, y / 64);
        HoeDirt? dirt = location.terrainFeatures.TryGetValue(tile, out TerrainFeature? feature) ? feature as HoeDirt
            : location.objects.TryGetValue(tile, out StardewValley.Object? obj) && obj is IndoorPot pot ? pot.hoeDirt.Value : null;
        __state = (__instance.WaterLeft, dirt is not null && !dirt.isWatered());
    }

    private static void AfterCan(WateringCan __instance, (int Water, bool Needed) __state)
    {
        if (__instance.WaterLeft > __state.Water)
        {
            Refills++;
            return;
        }
        Waterings++;
        if (!__state.Needed)
            Wasted++;
    }

    private static void AfterHoe() => Hoes++;

    private static void AfterAxe() => Axes++;

    private static void AfterPick() => Picks++;
}
