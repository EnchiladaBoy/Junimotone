using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Junimotone.Core;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Extensions;
using StardewValley.Locations;

namespace Junimotone.Walking;

/// <summary>
/// Fills a <see cref="PlaceGraph"/> from the game: every place's warps (the map edges, cave mouths and
/// stairs that are walked into) and every door (the ones the maps have, and farm buildings' own), each
/// resolved with the game's own lookup of where a door leads.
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
        Utility.ForEachLocation(location =>
        {
            try
            {
                Read(graph, location, player);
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

    private static void AddDoor(PlaceGraph graph, GameLocation location, string from, Point door, Farmer player)
    {
        Warp? warp = location.getWarpFromDoor(door, player);
        if (warp is not null && Name(warp.TargetName) is string to)
            graph.Add(new Way(from, to, WayKind.Door, door.X, door.Y, warp.TargetX, warp.TargetY));
    }

    /// <summary>The name a place goes by here (the one that tells two cabins apart), or null for somewhere that isn't walked to.</summary>
    private static string? Name(string? target)
    {
        if (string.IsNullOrEmpty(target) || Generated(target))
            return null;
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
