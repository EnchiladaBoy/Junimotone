using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Junimotone.Core;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Extensions;
using StardewValley.GameData;
using StardewValley.GameData.Minecarts;
using StardewValley.Locations;

namespace Junimotone.Walking;

/// <summary>
/// Fills a <see cref="PlaceGraph"/> from the game: every place's warps (the map edges, cave mouths and
/// stairs that are walked into), every door (the ones the maps have, and farm buildings' own), each
/// resolved with the game's own lookup of where a door leads, and the minecarts once they run.
/// <para>
/// The game keeps a table of routes for villagers (<c>WarpPathfindingCache</c>), but it leaves out the
/// farm, the backwoods and cellars, which villagers never cross and the player usually starts from.
/// </para>
/// </summary>
internal static class PlaceMap
{
    /// <summary>Read every way between places as the game has them now.</summary>
    public static PlaceGraph Build(Farmer player)
    {
        var graph = new PlaceGraph();
        HashSet<string> stations = Stations();
        Utility.ForEachLocation(location =>
        {
            try
            {
                Read(graph, location, player);
                AddCarts(graph, location, stations);
            }
            catch (Exception)
            {
                // A place whose map can't be read is one that can't be walked through: leave it out.
            }
            return true;
        });
        return graph;
    }

    private static void Read(PlaceGraph graph, GameLocation location, Farmer player)
    {
        string from = location.NameOrUniqueName;
        if (Generated(from))
            return;

        foreach (Warp warp in location.warps)
        {
            if (warp.npcOnly.Value)
                continue;
            if (Name(warp.TargetName) is string to)
                graph.Add(new Way(from, to, WayKind.Step, warp.X, warp.Y, warp.TargetX, warp.TargetY));
        }
        foreach (Warp warp in StairsDown(location))
        {
            if (Name(warp.TargetName) is string to)
                graph.Add(new Way(from, to, WayKind.Step, warp.X, warp.Y, warp.TargetX, warp.TargetY));
        }
        foreach (Point door in location.doors.Keys)
            AddDoor(graph, location, from, door, player);
        foreach (Building building in location.buildings)
        {
            if (building.HasIndoors())
                AddDoor(graph, location, from, building.getPointForHumanDoor(), player);
        }
    }

    /// <summary>
    /// The stairs from a farmhouse or a cabin to the cellar under it. They aren't among the place's warps: the
    /// map has it happen on the tile ("Warp Cellar 3 2"), for whoever steps there.
    /// </summary>
    public static IEnumerable<Warp> StairsDown(GameLocation location)
    {
        if (location is not FarmHouse { upgradeLevel: >= 3 })
            yield break;
        xTile.Layers.Layer back = location.map.RequireLayer("Back");
        for (int y = 0; y < back.LayerHeight; y++)
        {
            for (int x = 0; x < back.LayerWidth; x++)
            {
                string[] action = location.GetTilePropertySplitBySpaces("TouchAction", "Back", x, y);
                if (action.Length >= 4 && action[0] == "Warp" && action[1].StartsWith("Cellar") && int.TryParse(action[2], out int toX) && int.TryParse(action[3], out int toY))
                    yield return new Warp(x, y, action[1], toX, toY, flipFarmer: false);
            }
        }
    }

    /*********
    ** The ways home
    *********/
    /// <summary>
    /// Every way that can lead home at night: the maps' warps and unlocked doors as for any walk, and the
    /// ways back that the game asks about or that a map does on a tile (the bus out of the desert, the boat
    /// from the island, the minecarts, the cinema's exit, the volcano's floors). Doors that lock at night are
    /// left out, since nothing beyond them is on the way home; of the farm's buildings only the farmer's own house is in it.
    /// </summary>
    public static PlaceGraph BuildHome(Farmer player, GameLocation house)
    {
        var graph = new PlaceGraph();
        HashSet<string> stations = Stations();
        void Add(GameLocation location)
        {
            try
            {
                ReadHome(graph, location, player, house, stations);
            }
            catch (Exception)
            {
                // (As above.)
            }
        }
        Utility.ForEachLocation(location =>
        {
            Add(location);
            return true;
        });
        foreach (VolcanoDungeon level in VolcanoDungeon.activeLevels)
            Add(level);
        return graph;
    }

    private static void ReadHome(PlaceGraph graph, GameLocation location, Farmer player, GameLocation house, HashSet<string> stations)
    {
        string from = location.NameOrUniqueName;
        if (location is VolcanoDungeon level)
        {
            ReadVolcano(graph, level);
            return;
        }
        if (MineShaft.IsGeneratedLevel(from))
            return;

        foreach (Warp warp in location.warps)
        {
            if (location is Caldera && VolcanoDungeon.IsGeneratedLevel(warp.TargetName, out int floor))
            {
                // From the crater: down to the last floor, or by a way of its own to the first one. That
                // comes out beyond the lava there, which the parrots' bridge is over, or what the farmer cooled today.
                VolcanoDungeon? inside = VolcanoDungeon.activeLevels.Find(other => other.level.Value == floor);
                Point? lands = floor == 0 ? new Point(44, 50) : inside?.endPosition;
                if (inside is not null && lands is Point tile)
                    graph.Add(new Way(from, inside.NameOrUniqueName, WayKind.Step, warp.X, warp.Y, tile.X, tile.Y));
                if (floor == 0 ? Game1.MasterPlayer.hasOrWillReceiveMail("Island_VolcanoBridge") : inside is not null)
                    graph.Add(new Way(from, OutsideVolcano, WayKind.Step, warp.X, warp.Y, 40, 24));
            }
            else if (!warp.npcOnly.Value && Name(warp.TargetName, now: true) is string to)
                graph.Add(new Way(from, to, WayKind.Step, warp.X, warp.Y, warp.TargetX, warp.TargetY));
        }
        foreach (KeyValuePair<Point, string> door in location.doors.Pairs)
        {
            string[] action = location.GetTilePropertySplitBySpaces("Action", "Buildings", door.Key.X, door.Key.Y);
            if (action.Length > 0 && action[0] == "Warp")
                AddDoor(graph, location, from, door.Key, player);
        }
        // (The island's farmhouse gets its door when it's mended, which the game's own list of doors misses.)
        if (location is IslandWest { farmhouseRestored.Value: true } && Game1.getLocationFromName("IslandFarmHouse") is { } mended)
            graph.Add(new Way(from, mended.NameOrUniqueName, WayKind.Door, 77, 39, 14, 17));
        foreach (Building building in location.buildings)
        {
            if (building.HasIndoors() && location.getWarpFromDoor(building.getPointForHumanDoor(), player) is Warp door && Name(door.TargetName) == house.NameOrUniqueName)
                AddDoor(graph, location, from, building.getPointForHumanDoor(), player);
        }

        foreach ((Point at, string[] action) in Circles(location))
        {
            if (int.TryParse(action[2], out int x) && int.TryParse(action[3], out int y) && (action.Length < 5 || player.mailReceived.Contains(action[4])))
                AddRide(graph, from, at, action[1], x, y);
        }
        if (location is Desert or IslandSouth or MovieTheater)
        {
            foreach ((Point at, string[] action) in Actions(location, "Back", "TouchAction"))
            {
                switch (action[0])
                {
                    case "DesertBus":
                        AddRide(graph, from, at, "BusStop", 22, 10);
                        break;
                    case "LeaveIsland":
                        AddRide(graph, from, at, "BoatTunnel", 6, 9);
                        break;
                    case "Theater_Exit" when action.Length >= 3 && int.TryParse(action[1], out int x) && int.TryParse(action[2], out int y):
                        AddRide(graph, from, at, "Town", x, y);
                        break;
                }
            }
        }
        AddCarts(graph, location, stations);
    }

    /// <summary>The minecart in a place, to every stop it goes to right now.</summary>
    private static void AddCarts(PlaceGraph graph, GameLocation location, HashSet<string> stations)
    {
        string from = location.NameOrUniqueName;
        if (!stations.Contains(from))
            return;
        foreach (Point cart in Carts(location))
        {
            foreach (MinecartDestinationData stop in Stops(location, cart))
            {
                if (Name(stop.TargetLocation, now: true) is string to && to != from)
                    graph.Add(new Way(from, to, WayKind.Cart, cart.X, cart.Y, stop.TargetTile.X, stop.TargetTile.Y));
            }
        }
    }

    private const string OutsideVolcano = "IslandNorth";

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<xTile.Map, List<Point>> InsideDoors = new();

    /// <summary>
    /// The doors inside a house, from its map. (The game's own list of them is only made when someone goes
    /// in, so it's empty for a house nobody has been in today.)
    /// </summary>
    public static IReadOnlyList<Point> DoorsInside(GameLocation location)
    {
        if (location.map is null || location.IsOutdoors)
            return Array.Empty<Point>();
        if (!InsideDoors.TryGetValue(location.map, out List<Point>? doors))
        {
            doors = Actions(location, "Buildings", "Action").Where(action => action.Words[0] == "Door").Select(action => action.At).ToList();
            InsideDoors.AddOrUpdate(location.map, doors);
        }
        return doors;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<xTile.Map, List<(Point At, string[] Words)>> PressedTiles = new();

    /// <summary>Every tile of a place that does something when the action button is pressed on it, by its map: the counters, the boxes, the locked doors.</summary>
    public static IReadOnlyList<(Point At, string[] Words)> Pressed(GameLocation location)
    {
        if (location.map is null)
            return Array.Empty<(Point, string[])>();
        if (!PressedTiles.TryGetValue(location.map, out List<(Point At, string[] Words)>? tiles))
        {
            tiles = Actions(location, "Buildings", "Action").Where(action => action.Words.Length > 0).ToList();
            PressedTiles.AddOrUpdate(location.map, tiles);
        }
        return tiles;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<xTile.Map, List<(Point At, string[] Words)>> MagicCircles = new();

    private static readonly HashSet<string> WithCircles = new() { "WizardHouseBasement", "WitchHut", "WitchSwamp", "WitchWarpCave" };

    /// <summary>The magic circles in a place, that carry off whoever steps on them (between the wizard's cellar, the witch's hut, her swamp and the cave).</summary>
    public static IReadOnlyList<(Point At, string[] Words)> Circles(GameLocation location)
    {
        if (location.map is null || !WithCircles.Contains(location.Name))
            return Array.Empty<(Point, string[])>();
        if (!MagicCircles.TryGetValue(location.map, out List<(Point At, string[] Words)>? circles))
        {
            circles = Actions(location, "Back", "TouchAction").Where(action => action.Words[0] == "MagicWarp" && action.Words.Length >= 4).ToList();
            MagicCircles.AddOrUpdate(location.map, circles);
        }
        return circles;
    }

    /// <summary>
    /// Tiles that are open though the map still has them shut: the game only clears them when someone comes
    /// in, and past the witch's hut there are places that can be on the way home before that.
    /// </summary>
    public static IEnumerable<Point> Cleared(GameLocation location)
    {
        bool Has(string mail) => Game1.MasterPlayer.mailReceived.Contains(mail);
        if (location is Railroad railroad && (railroad.witchStatueGone.Value || Has("witchStatueGone")))
            yield return new Point(54, 35);
        if (location.Name == "WitchSwamp" && Has("henchmanGone"))
            yield return new Point(20, 29);
        if (location is Mountain && Utility.doesMasterPlayerHaveMailReceivedButNotMailForTomorrow("ccCraftsRoom"))
        {
            foreach (Point plank in Bridge())
                yield return plank;
        }
    }

    private static List<Point>? bridge;

    /// <summary>The tiles that can be walked on of the bridge to the quarry, once it's mended: the game only lays it when someone comes to the mountains.</summary>
    private static List<Point> Bridge()
    {
        if (bridge is not null)
            return bridge;
        bridge = new List<Point>();
        try
        {
            using LocalizedContentManager content = Game1.content.CreateTemporary();
            xTile.Map mended = content.Load<xTile.Map>("Maps\\Mountain-BridgeFixed");
            xTile.Layers.Layer back = mended.RequireLayer("Back"), walls = mended.RequireLayer("Buildings");
            for (int x = 0; x < back.LayerWidth; x++)
            {
                for (int y = 0; y < back.LayerHeight; y++)
                {
                    if (back.Tiles[x, y] is { } ground && walls.Tiles[x, y] is null && !ground.TileIndexProperties.ContainsKey("Water") && !ground.TileIndexProperties.ContainsKey("Passable"))
                        bridge.Add(new Point(BridgeAt.X + x, BridgeAt.Y + y));
                }
            }
        }
        catch (Exception)
        {
            // Without it the quarry counts as cut off until the farmer has been to the mountains.
        }
        return bridge;
    }

    /// <summary>Where on the mountain's map the game puts the mended bridge.</summary>
    private static readonly Point BridgeAt = new(92, 24);

    /// <summary>
    /// Whether a door inside a house would open for the farmer: a bedroom's does for someone who knows
    /// one of those it belongs to well enough (the game's own rule), any other for anyone.
    /// </summary>
    public static bool Opens(GameLocation location, Point door, Farmer player)
    {
        string[] action = location.GetTilePropertySplitBySpaces("Action", "Buildings", door.X, door.Y);
        if (action.Length < 2 || action[0] != "Door")
            return true;
        for (int i = 1; i < action.Length; i++)
        {
            if (player.getFriendshipHeartLevelForNPC(action[i]) >= 2 || player.mailReceived.Contains("doorUnlock" + action[i]))
                return true;
        }
        return false;
    }

    /// <summary>How many of the volcano's floors have to be walked through when a way is taken as one long way out of it.</summary>
    public static int VolcanoFloors(Way way)
    {
        if (way.To != OutsideVolcano || way.Kind != WayKind.Step)
            return 0;
        if (VolcanoDungeon.IsGeneratedLevel(way.From, out int level))
            return level;
        // From the crater one way goes to the last floor, the other to the first.
        foreach (Warp warp in Game1.getLocationFromName(way.From) is Caldera crater ? crater.warps : Enumerable.Empty<Warp>())
        {
            if (warp.X == way.X && warp.Y == way.Y && VolcanoDungeon.IsGeneratedLevel(warp.TargetName, out int first))
                return first + 1;
        }
        return 0;
    }

    /// <summary>The tile the volcano's shortcut is drawn with once it's open (and by which the game knows it).</summary>
    private const int VolcanoHatch = 367;

    /// <summary>
    /// A floor of the volcano: its way down to the floor below, and at the bottom the way out. The floors
    /// between are also taken as one long way out: whoever is up here came through them, over lava cooled
    /// and gates opened as they went, and that can only be seen for sure once they're there again.
    /// </summary>
    private static void ReadVolcano(PlaceGraph graph, VolcanoDungeon level)
    {
        string from = level.NameOrUniqueName;
        foreach (Warp warp in level.warps)
        {
            if (!VolcanoDungeon.IsGeneratedLevel(warp.TargetName, out int to))
            {
                if (warp.TargetName != "Caldera" && Name(warp.TargetName) is string outside)
                    graph.Add(new Way(from, outside, WayKind.Step, warp.X, warp.Y, warp.TargetX, warp.TargetY));
            }
            else if (to < level.level.Value)
            {
                // Coming down, the farmer lands where the floor below ends.
                VolcanoDungeon? below = VolcanoDungeon.activeLevels.Find(other => other.level.Value == to);
                if (below?.endPosition is Point lands)
                    graph.Add(new Way(from, warp.TargetName, WayKind.Step, warp.X, warp.Y, lands.X, lands.Y));
                if (below is not null)
                    graph.Add(new Way(from, OutsideVolcano, WayKind.Step, warp.X, warp.Y, 40, 24));
            }
        }
        // The shortcut halfway up, for those who have opened it.
        xTile.Layers.Layer walls = level.map.RequireLayer("Buildings");
        for (int y = 0; y < walls.LayerHeight; y++)
        {
            for (int x = 0; x < walls.LayerWidth; x++)
            {
                if (level.getTileIndexAt(x, y, "Buildings", "dungeon") == VolcanoHatch)
                    graph.Add(new Way(from, OutsideVolcano, WayKind.Cart, x, y, 56, 17));
            }
        }
    }

    private static void AddRide(PlaceGraph graph, string from, Point at, string to, int x, int y)
    {
        if (Name(to, now: true) is string place)
            graph.Add(new Way(from, place, WayKind.Ride, at.X, at.Y, x, y));
    }

    /// <summary>Every tile of a layer with a property on it, and the property's words.</summary>
    private static IEnumerable<(Point At, string[] Words)> Actions(GameLocation location, string layerName, string property)
    {
        xTile.Layers.Layer layer = location.map.RequireLayer(layerName);
        for (int y = 0; y < layer.LayerHeight; y++)
        {
            for (int x = 0; x < layer.LayerWidth; x++)
            {
                if (layer.Tiles[x, y] is null || location.doesTileHaveProperty(x, y, property, layerName) is null)
                    continue;
                string[] words = location.GetTilePropertySplitBySpaces(property, layerName, x, y);
                if (words.Length > 0)
                    yield return (new Point(x, y), words);
            }
        }
    }

    /*********
    ** Minecarts
    *********/
    /// <summary>The places the minecarts stop at.</summary>
    private static HashSet<string> Stations()
    {
        var places = new HashSet<string>();
        foreach (MinecartNetworkData network in DataLoader.Minecarts(Game1.content).Values)
        {
            foreach (MinecartDestinationData stop in network.Destinations ?? new List<MinecartDestinationData>())
            {
                if (!string.IsNullOrEmpty(stop?.TargetLocation))
                    places.Add(stop.TargetLocation);
            }
        }
        return places;
    }

    /// <summary>The tiles of a place's minecart that can be pressed: the map says so, or (at the bus stop, the quarry and in town) it's a tile the game knows.</summary>
    private static IEnumerable<Point> Carts(GameLocation location)
    {
        xTile.Layers.Layer layer = location.map.RequireLayer("Buildings");
        for (int y = 0; y < layer.LayerHeight; y++)
        {
            for (int x = 0; x < layer.LayerWidth; x++)
            {
                if (layer.Tiles[x, y] is null)
                    continue;
                if (IsCart(location, x, y) || location.doesTileHaveProperty(x, y, "Action", "Buildings")?.StartsWith("MinecartTransport", StringComparison.Ordinal) == true)
                    yield return new Point(x, y);
            }
        }
    }

    private static bool IsCart(GameLocation location, int x, int y) =>
        location is BusStop or Mountain or Town && location.getTileIndexAt(x, y, "Buildings", location is Town ? "Landscape" : "outdoors") is 958 or 1080 or 1081;

    /// <summary>Where a minecart goes from here right now: the network running, the stop open, and free.</summary>
    private static List<MinecartDestinationData> Stops(GameLocation location, Point cart)
    {
        var open = new List<MinecartDestinationData>();
        string[] action = location.GetTilePropertySplitBySpaces("Action", "Buildings", cart.X, cart.Y);
        string name = action.Length > 1 && action[0] == "MinecartTransport" ? action[1] : "Default";
        if (!DataLoader.Minecarts(Game1.content).TryGetValue(name, out MinecartNetworkData? network) || !GameStateQuery.CheckConditions(network.UnlockCondition, location))
            return open;
        foreach (MinecartDestinationData stop in network.Destinations ?? new List<MinecartDestinationData>())
        {
            if (!string.IsNullOrEmpty(stop?.TargetLocation) && stop.Price <= 0 && GameStateQuery.CheckConditions(stop.Condition, location))
                open.Add(stop);
        }
        return open;
    }

    /// <summary>The name the minecart's menu has for the stop a way goes to, or null. (The volcano's shortcut only asks yes or no.)</summary>
    public static string? StopFor(GameLocation location, Way way) =>
        location is VolcanoDungeon ? "Yes" : Stops(location, new Point(way.X, way.Y)).Find(stop => Name(stop.TargetLocation, now: true) == way.To && stop.TargetTile.X == way.ArriveX && stop.TargetTile.Y == way.ArriveY)?.Id;

    private static void AddDoor(PlaceGraph graph, GameLocation location, string from, Point door, Farmer player)
    {
        Warp? warp = location.getWarpFromDoor(door, player);
        if (warp is not null && Name(warp.TargetName) is string to)
            graph.Add(new Way(from, to, WayKind.Door, door.X, door.Y, warp.TargetX, warp.TargetY));
    }

    /// <summary>The name a place goes by here (the one that tells two cabins apart), or null for somewhere that isn't walked to.</summary>
    /// <param name="now">Name the place the game puts in its stead these days: the beach is the night market's for three days in winter.</param>
    private static string? Name(string? target, bool now = false)
    {
        if (string.IsNullOrEmpty(target) || Generated(target))
            return null;
        if (now)
        {
            foreach (string festival in Game1.netWorldState.Value.ActivePassiveFestivals)
            {
                if (Utility.TryGetPassiveFestivalData(festival, out PassiveFestivalData data) && data.MapReplacements is not null
                    && Game1.dayOfMonth >= data.StartDay && Game1.dayOfMonth <= data.EndDay && data.Season == Game1.season
                    && data.MapReplacements.TryGetValue(target, out string? instead))
                {
                    target = instead;
                }
            }
        }
        try
        {
            return Game1.getLocationFromName(target)?.NameOrUniqueName;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>The mines' and the volcano's floors: made as they're entered, and no place to walk someone to.</summary>
    private static bool Generated(string name) =>
        MineShaft.IsGeneratedLevel(name) || VolcanoDungeon.IsGeneratedLevel(name) || name == "VolcanoEntrance";
}
