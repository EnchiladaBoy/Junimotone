using System;
using System.Collections.Generic;
using System.Linq;
using Junimotone.Core;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.GameData.Crops;
using StardewValley.TerrainFeatures;
using SObject = StardewValley.Object;

namespace Junimotone.Farming;

/// <summary>
/// The part of the farm chores that decides where the sprinklers and scarecrows in the backpack go
/// (<see cref="SprinklerPlan"/>, <see cref="ScarecrowPlan"/>) and which fertilizer goes under which crop
/// (<see cref="FertilizerPlan"/>). They're only ever put down inside a marked field, with the same call a
/// click with one in hand makes, and what's there already is never moved.
/// </summary>
internal sealed partial class FarmPilot
{
    /// <summary>With fewer crops than this on a farm the game sends no crows.</summary>
    private const int CrowsComeAt = 16;

    private static bool IsScarecrow(Item? item) => item is SObject { bigCraftable.Value: true } thing && thing.IsScarecrow();

    private static bool IsSprinkler(Item? item) => item is SObject { bigCraftable.Value: false } thing && thing.IsSprinkler();

    /// <summary>The sprinklers and scarecrows among some items, by kind.</summary>
    private static void CountStock(IEnumerable<Item?> items, FarmingSettings settings, GameLocation place, List<SprinklerStock> sprinklers, List<ScarecrowStock> scarecrows)
    {
        foreach (Item? item in items)
        {
            if (settings.PlaceSprinklers && IsSprinkler(item))
            {
                int at = sprinklers.FindIndex(kind => kind.Id == item!.QualifiedItemId);
                if (at >= 0)
                    sprinklers[at] = sprinklers[at] with { Count = sprinklers[at].Count + item!.Stack };
                else
                    sprinklers.Add(new SprinklerStock(item!.QualifiedItemId, ((SObject)item).GetBaseRadiusForSprinkler(), item.Stack));
            }
            // (Crows only come to the farm itself: not to the greenhouse, nor to the island.)
            else if (settings.PlaceScarecrows && place is Farm && IsScarecrow(item))
            {
                int at = scarecrows.FindIndex(kind => kind.Id == item!.QualifiedItemId);
                if (at >= 0)
                    scarecrows[at] = scarecrows[at] with { Count = scarecrows[at].Count + item!.Stack };
                else
                    scarecrows.Add(new ScarecrowStock(item!.QualifiedItemId, ((SObject)item).GetRadiusForScarecrow(), item.Stack));
            }
        }
    }

    /// <summary>Work out where sprinklers and scarecrows would go.</summary>
    /// <param name="open">The marked fields that are being worked in.</param>
    /// <param name="canBreak">Whether something standing in a field can be cleared away first.</param>
    /// <param name="wet">Gets the tiles the new sprinklers will reach.</param>
    private static List<Placing> Lay(Run run, GameLocation place, Farmer player, FarmingSettings settings, IReadOnlyList<TileRect> open,
        List<SprinklerStock> sprinklers, List<ScarecrowStock> scarecrows, Func<Obstacle, bool> canBreak, HashSet<Point> wet)
    {
        FarmScanner scan = run.Scanner;
        var placed = new List<Placing>();
        wet.Clear();
        if (open.Count == 0 || (sprinklers.Count == 0 && scarecrows.Count == 0))
            return placed;

        bool InOpen(int x, int y)
        {
            foreach (TileRect field in open)
            {
                if (field.Contains(x, y))
                    return true;
            }
            return false;
        }
        bool Clearable(Point tile) => settings.Clear && scan.Obstacles.TryGetValue(tile, out Obstacle? obstacle) && obstacle.Width == 1 && obstacle.Height == 1
            && obstacle.Thing is not ResourceClump and not LargeTerrainFeature && canBreak(obstacle) && !run.Failed.Contains((tile, Job.Clear));
        // What a tile is worth to a farmer: a crop on it, soil, or ground in a field that could be dug.
        int Worth(int x, int y)
        {
            var tile = new Point(x, y);
            if (scan.Plots.TryGetValue(tile, out Plot? plot))
                return plot.InPot ? 0 : plot.HasCrop && !plot.Dead ? 3 : 2;
            if (!InOpen(x, y))
                return 0;
            return scan.Bare.Contains(tile) || (Clearable(tile) && FarmScanner.Diggable(place, x, y)) ? 1 : 0;
        }
        bool CanPlace(int x, int y)
        {
            var tile = new Point(x, y);
            if (!InOpen(x, y) || run.Failed.Contains((tile, Job.Place)))
                return false;
            bool clear = scan.Plots.TryGetValue(tile, out Plot? plot) ? !plot.InPot && !plot.HasCrop : scan.Free.Contains(tile) || Clearable(tile);
            return clear && place.isTilePlaceable(new Vector2(x, y));
        }

        // Fields with something growing in them first; near the middle of what grows there, or the corner by the farmer.
        int soilTiles = 0;
        long sumX = 0, sumY = 0;
        var order = new List<(TileRect Field, int Soil)>();
        foreach (TileRect field in open)
        {
            int soil = 0;
            foreach (Plot plot in scan.Plots.Values)
            {
                if (plot.InPot || !field.Contains(plot.Tile.X, plot.Tile.Y))
                    continue;
                soil++;
                sumX += plot.Tile.X;
                sumY += plot.Tile.Y;
            }
            soilTiles += soil;
            order.Add((field, soil));
        }
        var fields = order.OrderByDescending(pair => pair.Soil).Select(pair => pair.Field).ToList();
        Point near = soilTiles > 0 ? new Point((int)(sumX / soilTiles), (int)(sumY / soilTiles)) : player.TilePoint;

        if (sprinklers.Count > 0)
        {
            foreach (Placing at in SprinklerPlan.Choose(fields, Worth, (x, y) => scan.Sprinkled.Contains(new Point(x, y)),
                         (x, y) => CanPlace(x, y) && place.doesTileHavePropertyNoNull(x, y, "NoSprinklers", "Back") != "T", sprinklers, near.X, near.Y))
            {
                placed.Add(at);
                foreach ((int x, int y) in SprinklerPlan.Reach(sprinklers.Find(kind => kind.Id == at.Id).Radius, at.X, at.Y))
                    wet.Add(new Point(x, y));
            }
        }

        if (scarecrows.Count > 0)
        {
            var needs = new List<(int X, int Y, int Worth)>();
            int all = 0, growing = 0;
            bool Guarded(int x, int y)
            {
                foreach ((Point tile, int radius) in scan.Scarecrows)
                {
                    if (ScarecrowPlan.Guards(radius, tile.X, tile.Y, x, y))
                        return true;
                }
                return false;
            }
            void Need(int x, int y)
            {
                int worth = Worth(x, y);
                if (worth == 0 || placed.Exists(at => at.X == x && at.Y == y))
                    return;
                all += worth;
                growing++;
                if (!Guarded(x, y))
                    needs.Add((x, y, worth));
            }
            foreach (Plot plot in scan.Plots.Values)
                Need(plot.Tile.X, plot.Tile.Y);
            var spots = new List<(int X, int Y, int Cost)>();
            var seen = new HashSet<Point>();
            foreach (TileRect field in open)
            {
                for (int y = field.Y; y < field.Bottom; y++)
                {
                    for (int x = field.X; x < field.Right; x++)
                    {
                        var tile = new Point(x, y);
                        if (!seen.Add(tile))
                            continue;
                        if (!scan.Plots.ContainsKey(tile))
                            Need(x, y);
                        if (CanPlace(x, y) && !placed.Exists(at => at.X == x && at.Y == y))
                            spots.Add((x, y, Worth(x, y) == 0 ? 0 : wet.Contains(tile) || scan.Sprinkled.Contains(tile) ? 3 : Worth(x, y)));
                    }
                }
            }
            if (growing >= CrowsComeAt)
                placed.AddRange(ScarecrowPlan.Choose(needs, spots, scarecrows, all));
        }
        return placed;
    }

    /// <summary>Something from the backpack to put down, by its ID.</summary>
    private static SObject? FindThing(Farmer player, string qualifiedId)
    {
        foreach (Item? item in player.Items)
        {
            if (item is SObject thing && thing.QualifiedItemId == qualifiedId && thing.Stack > 0)
                return thing;
        }
        return null;
    }

    /*********
    ** Fertilizer
    *********/
    /// <summary>The kinds of fertilizer in the backpack.</summary>
    private static List<string> FertilizersHeld(Farmer player, out int count)
    {
        var kinds = new List<string>();
        count = 0;
        foreach (Item? item in player.Items)
        {
            if (!IsFertilizer(item))
                continue;
            count += item!.Stack;
            if (!kinds.Contains(item.QualifiedItemId))
                kinds.Add(item.QualifiedItemId);
        }
        return kinds;
    }

    /// <summary>What a crop's prospects are here: how long it takes, and how long it has.</summary>
    private static CropOutlook Outlook(Run run, CropData data, HoeDirt dirt, Point tile, Farmer player)
    {
        GameLocation place = run.Place!;
        var crop = new CropOutlook
        {
            Stages = data.DaysInPhase,
            Regrow = Math.Max(0, data.RegrowDays),
            Hurry = player.professions.Contains(Farmer.agriculturist) ? 0.1f : 0f,
            Sprinkled = run.Scanner.Sprinkled.Contains(tile) || run.WillSprinkle.Contains(tile),
        };
        if (place.IsOutdoors && !place.SeedsIgnoreSeasonsHere())
        {
            int ahead = 0;
            while (ahead < 4 && data.Seasons.Contains((Season)(((int)place.GetSeason() + ahead + 1) % 4)))
                ahead++;
            crop.DaysLeft = ahead >= 4 ? -1 : 28 * (1 + ahead) - Game1.dayOfMonth;
        }
        if (dirt.crop is { } growing)
        {
            crop.Growing = true;
            crop.Stage = growing.currentPhase.Value;
            crop.Day = growing.dayOfCurrentPhase.Value;
        }
        return crop;
    }

    /// <summary>The fertilizer to put under a seed, or null.</summary>
    private static SObject? FertilizerFor(Run run, Plot plot, Item seed, Farmer player, FarmingSettings settings)
    {
        if (plot.Dirt.HasFertilizer() || !Crop.TryGetData(Crop.ResolveSeedId(seed.ItemId, run.Place!), out CropData? data))
            return null;
        List<string> held = FertilizersHeld(player, out _);
        if (held.Count == 0)
            return null;
        string? pick = FertilizerPlan.Choose(held, Outlook(run, data, plot.Dirt, plot.Tile, player), settings.FertilizerFirst);
        return pick is not null && plot.Dirt.CanApplyFertilizer(pick) ? FindThing(player, pick) : null;
    }

    /// <summary>Give the fertilizer that planting leaves over to the crops that are growing already, where it does them some good.</summary>
    /// <param name="toPlant">The soil that's about to be planted: its fertilizer is kept for it.</param>
    private static void FeedGrowing(Run run, Farmer player, FarmingSettings settings, HashSet<Point> toPlant)
    {
        run.Feed.Clear();
        if (!settings.Fertilize || !settings.FertilizeGrowing)
            return;
        List<string> kinds = FertilizersHeld(player, out int spare);
        if (kinds.Count == 0)
            return;
        foreach (Point tile in toPlant)
        {
            if (!run.Scanner.Plots.TryGetValue(tile, out Plot? plot) || !plot.Dirt.HasFertilizer())
                spare--;
        }
        var left = kinds.ToDictionary(id => id, id => CountHeld(player, id));
        foreach (Plot plot in run.Scanner.Plots.Values.OrderBy(plot => plot.Tile.Y).ThenBy(plot => plot.Tile.X))
        {
            if (spare <= 0)
                return;
            if (!plot.HasCrop || plot.Dead || plot.Ripe || plot.Dirt.HasFertilizer() || run.Failed.Contains((plot.Tile, Job.Fertilize)) || plot.Dirt.crop.GetData() is not { } data)
                continue;
            // (A crop that has ripened once only grows back from here on: neither speed nor a sprout's fertilizer reaches that.)
            string? pick = FertilizerPlan.Choose(kinds, Outlook(run, data, plot.Dirt, plot.Tile, player), settings.FertilizerFirst);
            if (pick is null || !plot.Dirt.CanApplyFertilizer(pick))
                continue;
            run.Feed[plot.Tile] = pick;
            spare--;
            if (--left[pick] <= 0)
                kinds.Remove(pick);
        }
    }
}
