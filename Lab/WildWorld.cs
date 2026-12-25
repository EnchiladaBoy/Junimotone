using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Extensions;
using StardewValley.Locations;
using StardewValley.TerrainFeatures;

namespace JunimotoneLab;

/// <summary>
/// What grows wild, without any of the mod's code: growing it, listing it, and working out what of it a farmer
/// could walk up to. (The co-op host's mod is built with this file too: only its game knows the whole valley.)
/// </summary>
internal static class WildWorld
{
    /// <summary>Something wild, as the lab sees it.</summary>
    public sealed record Grown(string Place, Point Tile, string Kind, string Id, bool Reach)
    {
        public override string ToString() => $"{Place}:{Tile.X},{Tile.Y} {Kind} {Id}";
    }

    /// <summary>What a number of days bring, by the game's own hand: everything it spawns, the spring onions, and the berries.</summary>
    /// <param name="throwOf">Which throw of the dice: the game strews its weeds and stones with loose ones, and they decide where the rest finds room.</param>
    public static void Grow(int days, List<Action> undo, int throwOf)
    {
        Random loose = Game1.random;
        Game1.random = new Random(throwOf);
        try
        {
            Grow(days, undo);
        }
        finally
        {
            Game1.random = loose;
        }
    }

    /// <summary>Bury a number of things in a place, here and there, where they can be walked up to: more than the game would.</summary>
    public static void Bury(GameLocation place, Point at, int count, List<Action> undo, int throwOf)
    {
        var dice = new Random(throwOf);
        List<Point> tiles = WalkedTo(place, at)[place.NameOrUniqueName].OrderBy(tile => tile.Y * 1000 + tile.X)
            .Where(tile => tile != at && place.doesTileHaveProperty(tile.X, tile.Y, "Diggable", "Back") is not null && !place.objects.ContainsKey(new Vector2(tile.X, tile.Y)) && !place.terrainFeatures.ContainsKey(new Vector2(tile.X, tile.Y)))
            .ToList();
        for (int i = 0; i < count && tiles.Count > 0; i++)
        {
            Point tile = tiles[dice.Next(tiles.Count)];
            tiles.RemoveAll(other => Math.Abs(other.X - tile.X) + Math.Abs(other.Y - tile.Y) < 3);
            var spot = new Vector2(tile.X, tile.Y);
            place.objects[spot] = ItemRegistry.Create<StardewValley.Object>("(O)590");
            place.objects[spot].TileLocation = spot;
            undo.Add(() => { place.objects.Remove(spot); place.terrainFeatures.Remove(spot); });
        }
    }

    private static void Grow(int days, List<Action> undo)
    {
        var dice = Utility.CreateDaySaveRandom(77);
        foreach (GameLocation place in Game1.locations.ToList())
        {
            if (!place.IsOutdoors || place.map is null)
                continue;
            var stood = new HashSet<Vector2>(place.objects.Keys);
            var grew = new HashSet<Vector2>(place.terrainFeatures.Keys);
            uint day = Game1.stats.DaysPlayed;
            place.numberOfSpawnedObjectsOnMap = 0;
            for (int i = 0; i < days; i++)
            {
                place.spawnObjects();
                Game1.stats.DaysPlayed++;   // (other dice, the same date)
            }
            Game1.stats.DaysPlayed = day;
            if (place is Forest && place.IsSpringHere())
            {
                // (As in Forest.DayUpdate.)
                for (int i = 0; i < 7; i++)
                {
                    var middle = new Vector2(dice.Next(70, place.map.Layers[0].LayerWidth - 10), dice.Next(68, place.map.Layers[0].LayerHeight - 15));
                    foreach (Vector2 tile in Utility.recursiveFindOpenTiles(place, middle, 16))
                    {
                        if (!place.terrainFeatures.ContainsKey(tile) && place.doesTileHaveProperty((int)tile.X, (int)tile.Y, "Diggable", "Back") is not null && dice.NextDouble() < 1f - Vector2.Distance(middle, tile) * 0.15f)
                            place.terrainFeatures.Add(tile, new HoeDirt(0, new Crop(forageCrop: true, "1", (int)tile.X, (int)tile.Y, place)));
                    }
                }
            }
            foreach (LargeTerrainFeature large in place.largeTerrainFeatures)
            {
                if (large is Bush { size.Value: Bush.mediumBush, townBush.Value: false } bush && bush.inBloom() && dice.NextBool(0.35))
                {
                    bush.tileSheetOffset.Value = 1;
                    bush.setUpSourceRect();
                }
            }
            undo.Add(() =>
            {
                foreach (Vector2 tile in place.objects.Keys.Where(tile => !stood.Contains(tile)).ToList())
                    place.objects.Remove(tile);
                foreach (Vector2 tile in place.terrainFeatures.Keys.Where(tile => !grew.Contains(tile)).ToList())
                    place.terrainFeatures.Remove(tile);
            });
        }
    }

    /*********
    ** What there is, and what of it can be got to
    *********/
    private static bool InBerrySeason => (Game1.season == Season.Spring && Game1.dayOfMonth is > 14 and < 19) || (Game1.season == Season.Fall && Game1.dayOfMonth is > 7 and < 12);

    /// <summary>Everything wild out of doors, by the lab's own reading.</summary>
    public static List<(GameLocation Place, Point Tile, int Width, string Kind, string Id)> WildThings()
    {
        var found = new List<(GameLocation, Point, int, string, string)>();
        foreach (GameLocation listed in Game1.locations)
        {
            GameLocation place = Game1.currentLocation?.NameOrUniqueName == listed.NameOrUniqueName ? Game1.currentLocation : listed;
            if (!place.IsOutdoors)
                continue;
            foreach ((Vector2 at, StardewValley.Object thing) in place.objects.Pairs)
            {
                var tile = new Point((int)at.X, (int)at.Y);
                if (thing.ItemId is "590" or "SeedSpot")
                    found.Add((place, tile, 1, "buried", thing.QualifiedItemId));
                else if (thing.IsSpawnedObject && !thing.questItem.Value && !thing.bigCraftable.Value && !(place is Farm && (thing.QualifiedItemId == "(O)430" || !thing.isForage())))
                    found.Add((place, tile, 1, "lying", thing.QualifiedItemId));
            }
            foreach ((Vector2 at, TerrainFeature feature) in place.terrainFeatures.Pairs)
            {
                if (feature is HoeDirt { crop: { } crop } && crop.forageCrop.Value && crop.whichForageCrop.Value == "1")
                    found.Add((place, new Point((int)at.X, (int)at.Y), 1, "onion", "(O)399"));
            }
            foreach (LargeTerrainFeature large in place.largeTerrainFeatures)
            {
                if (large is Bush { townBush.Value: false } bush && bush.size.Value < 3 && bush.tileSheetOffset.Value == 1 && InBerrySeason)
                    found.Add((place, new Point((int)bush.Tile.X, (int)bush.Tile.Y), Math.Max(1, bush.getBoundingBox().Width / 64), "berries", Game1.season == Season.Spring ? "(O)296" : "(O)410"));
            }
        }
        return found;
    }

    /// <summary>
    /// Every tile a farmer can walk to from here, place by place: the game's collision test for each, steps to
    /// the eight neighbours without cutting corners, and on through the maps' warps to places out of doors.
    /// </summary>
    public static Dictionary<string, HashSet<Point>> WalkedTo(GameLocation from, Point at)
    {
        Farmer player = Game1.player;
        var reached = new Dictionary<string, HashSet<Point>>();
        var open = new Dictionary<(string, int, int), bool>();
        var queue = new Queue<(GameLocation Place, Point Tile)>();
        void Enter(GameLocation place, Point tile)
        {
            if (!reached.TryGetValue(place.NameOrUniqueName, out HashSet<Point>? tiles))
                reached[place.NameOrUniqueName] = tiles = new HashSet<Point>();
            if (tiles.Add(tile))
                queue.Enqueue((place, tile));
        }
        bool Open(GameLocation place, int x, int y)
        {
            if (x < 0 || y < 0 || x >= place.map.Layers[0].LayerWidth || y >= place.map.Layers[0].LayerHeight)
                return false;
            if (!open.TryGetValue((place.NameOrUniqueName, x, y), out bool free))
            {
                var body = new Rectangle(x * 64 + 8, y * 64 + 16, 48, 32);
                free = !place.isCollidingPosition(body, Game1.viewport, isFarmer: true, 0, glider: false, player, pathfinding: true, projectile: false, ignoreCharacterRequirement: true, skipCollisionEffects: true);
                // (The rocks on the mountain's roads are in a test of its own, which that one doesn't come by.)
                if (free && place is Mountain)
                    free = !place.isCollidingPosition(body, Game1.viewport, true, 0, false, player);
                open[(place.NameOrUniqueName, x, y)] = free;
            }
            return free;
        }
        if (from.IsOutdoors)
            Enter(from, at);
        else
        {
            Point door = Game1.getFarm().GetMainFarmHouseEntry();
            Enter(Game1.getFarm(), new Point(door.X, door.Y + 1));
        }
        var ways = new Dictionary<string, List<Warp>>();
        while (queue.TryDequeue(out var now))
        {
            (GameLocation place, Point tile) = now;
            if (!ways.TryGetValue(place.NameOrUniqueName, out List<Warp>? warps))
                ways[place.NameOrUniqueName] = warps = place.warps.Where(warp => !warp.npcOnly.Value).ToList();
            foreach (Warp warp in warps)
            {
                if (Math.Abs(warp.X - tile.X) + Math.Abs(warp.Y - tile.Y) <= 1 && Game1.getLocationFromName(warp.TargetName) is { map: not null } next && (next.IsOutdoors || next.Name == "Tunnel"))
                    Enter(next, new Point(warp.TargetX, warp.TargetY));
            }
            for (int i = 0; i < 9; i++)
            {
                int dx = i % 3 - 1, dy = i / 3 - 1;
                if (i == 4 || !Open(place, tile.X + dx, tile.Y + dy) || (dx != 0 && dy != 0 && (!Open(place, tile.X + dx, tile.Y) || !Open(place, tile.X, tile.Y + dy))))
                    continue;
                Enter(place, new Point(tile.X + dx, tile.Y + dy));
            }
        }
        return reached;
    }

    public static List<Grown> WhatGrows(GameLocation from, Point at)
    {
        Dictionary<string, HashSet<Point>> walked = WalkedTo(from, at);
        return WildThings().ConvertAll(thing =>
        {
            bool reach = false;
            if (walked.TryGetValue(thing.Place.NameOrUniqueName, out HashSet<Point>? tiles))
            {
                for (int x = thing.Tile.X; x < thing.Tile.X + thing.Width && !reach; x++)
                {
                    for (int i = 0; i < 9 && !reach; i++)
                    {
                        int dx = i % 3 - 1, dy = i / 3 - 1;
                        // (A hoe is swung straight ahead.)
                        reach = i != 4 && (thing.Kind != "buried" || dx == 0 || dy == 0) && tiles.Contains(new Point(x + dx, thing.Tile.Y + dy));
                    }
                }
            }
            return new Grown(thing.Place.NameOrUniqueName, thing.Tile, thing.Kind, thing.Id, reach);
        });
    }
}
