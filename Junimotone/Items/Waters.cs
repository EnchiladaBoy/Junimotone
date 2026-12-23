using System;
using System.Collections.Generic;
using System.Linq;
using Junimotone.Core;
using Junimotone.Mining;
using Junimotone.Walking;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.GameData.Locations;
using StardewValley.Locations;
using StardewValley.Tools;

namespace Junimotone.Items;

/// <summary>A fish that bites in some place: the game's facts about it, and its rules for that place.</summary>
internal sealed record Biter(string Id, FishFacts Facts, List<SpawnFishData> Rules);

/// <summary>
/// Which fish bite where, by the same rules the game goes through when something takes the bait
/// (<c>GameLocation.GetFishFromLocationData</c>): season, hour, weather, the part of the water, how far from
/// the shore, and the farmer's level.
/// </summary>
internal static class Waters
{
    /// <summary>A rod only fit for fish easier than this.</summary>
    private const int TrainingRodLimit = 50;

    /// <summary>How many tiles of walking a tile further from the shore is worth: more of the fish bite there, cast after cast.</summary>
    private const float DepthWorth = 15f;

    /// <summary>The fish among some items that can be caught with a rod in a place at some time of this season: not the legends, and none that needs magic bait.</summary>
    public static List<Biter> In(GameLocation place, IEnumerable<string> ids, Farmer player)
    {
        var biters = new List<Biter>();
        // (The farm's ponds are full of what's kept in them, and the mines go by other rules.)
        if (place is Farm or MineShaft || !place.canFishHere() || place.GetData()?.Fish is not { Count: > 0 } rules)
            return biters;
        foreach (string id in ids)
        {
            var own = rules.Where(rule => rule.ItemId is string item && !rule.IsBossFish && !rule.RequireMagicBait && ItemRegistry.QualifyItemId(item) == id).ToList();
            if (own.Count == 0 || FactsOf(id) is not { ByPot: false } facts)
                continue;
            own.RemoveAll(rule => !InSeason(rule, place, player));
            if (own.Count > 0)
                biters.Add(new Biter(id, facts, own));
        }
        return biters;
    }

    public static FishFacts? FactsOf(string id) =>
        id.StartsWith("(O)", StringComparison.Ordinal) ? FishFacts.Parse(DataLoader.Fish(Game1.content).GetValueOrDefault(id.Substring(3))) : null;

    private static bool InSeason(SpawnFishData rule, GameLocation place, Farmer player)
    {
        if (rule.Season is Season season && season != Game1.GetSeasonForLocation(place))
            return false;
        if (rule.CatchLimit > -1 && player.fishCaught.TryGetValue(ItemRegistry.QualifyItemId(rule.ItemId), out int[] caught) && caught[0] >= rule.CatchLimit)
            return false;
        return rule.Condition is null || GameStateQuery.CheckConditions(rule.Condition, place);
    }

    /// <summary>Whether a fish bites in this weather and at this hour.</summary>
    public static bool BitesAt(Biter fish, GameLocation place, int time) => RightWeather(fish, place) && (Free(fish) || fish.Facts.BitesAt(time));

    public static bool RightWeather(Biter fish, GameLocation place) => Free(fish) || fish.Facts.BitesIn(place.IsRainingHere());

    /// <summary>Whether the place's own rules say the fish's usual hours and weather don't matter there.</summary>
    private static bool Free(Biter fish) => fish.Rules.Exists(rule => rule.IgnoreFishDataRequirements);

    /// <summary>The fishing level a fish takes there.</summary>
    public static int Level(Biter fish) => fish.Rules.Min(rule => Math.Max(rule.MinFishingLevel, rule.IgnoreFishDataRequirements ? 0 : fish.Facts.Level));

    /// <summary>Whether one of a source's fish bites on a tile of the water.</summary>
    public static bool BitesIn(Source source, Point water, int depth, Farmer player) =>
        BitesIn(source.Biters, source.Place, water, depth, player, source.Stand);

    private static bool BitesIn(List<Biter> fish, GameLocation place, Point water, int depth, Farmer player, Point stand)
    {
        string? area = place.TryGetFishAreaForTile(new Vector2(water.X, water.Y), out string id, out _) ? id : null;
        foreach (Biter one in fish)
        {
            if (!BitesAt(one, place, Game1.timeOfDay) || Level(one) > player.FishingLevel)
                continue;
            foreach (SpawnFishData rule in one.Rules)
            {
                if ((rule.FishAreaId is null || rule.FishAreaId == area)
                    && (rule.PlayerPosition is not Rectangle from || from.Contains(stand))
                    && (rule.BobberPosition is not Rectangle into || into.Contains(water))
                    && depth >= rule.MinDistanceFromShore && (rule.MaxDistanceFromShore <= -1 || depth <= rule.MaxDistanceFromShore))
                    return true;
            }
        }
        return false;
    }

    /// <summary>Whether a source's fish still bites, now that time has passed.</summary>
    public static bool StillBites(Source source, Farmer player) =>
        source.Biters.Exists(fish => BitesAt(fish, source.Place, Game1.timeOfDay) && Level(fish) <= player.FishingLevel && fish.Rules.Exists(rule => InSeason(rule, source.Place, player)));

    /// <summary>The rod to fish with: the best there is. The training rod only lands easy fish.</summary>
    public static FishingRod? Rod(Farmer player, Source source)
    {
        bool easy = source.Biters.Exists(Easy);
        return player.Items.OfType<FishingRod>().Where(rod => easy || !IsTraining(rod)).OrderByDescending(rod => IsTraining(rod) ? -1 : rod.UpgradeLevel).FirstOrDefault();
    }

    private static bool Easy(Biter fish) => fish.Rules.Exists(rule => rule.CanUseTrainingRod ?? fish.Facts.Difficulty < TrainingRodLimit);

    public static bool IsTraining(FishingRod rod) => rod.QualifiedItemId == "(T)TrainingRod";

    /// <summary>
    /// Where to stand and where to cast to: the tile, of those that can be walked to, with the deepest water
    /// the fish bites in within an easy cast, unless that's a long way round. Null if there's none.
    /// </summary>
    public static (Point Stand, Point Water)? Spot(GameLocation place, List<Biter> fish, Farmer player, GroundScanner ground, MineRoute route)
    {
        int width = ground.Grid.Width, height = ground.Grid.Height;
        var worth = new Dictionary<Point, int>();   // per tile: 0 = no good, else 1 + distance from the shore
        // (A tile short of what the farmer can just manage: they won't be standing in the very middle of the tile.)
        int far = CastAim.AddedDistance(player.FishingLevel) + 2;
        (Point, Point)? best = null;
        float bestValue = float.NegativeInfinity;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (!ground.Grid.IsOpen(x, y) || !route.CanReach(x, y))
                    continue;
                float walk = route.CostTo(x, y);
                // (Six is as deep as the game counts.)
                if (6 * DepthWorth - walk <= bestValue)
                    continue;
                for (int side = 0; side < 4; side++)
                {
                    int dx = side == 1 ? 1 : side == 3 ? -1 : 0, dy = side == 0 ? -1 : side == 2 ? 1 : 0;
                    for (int step = 2; step <= far; step++)
                    {
                        var water = new Point(x + dx * step, y + dy * step);
                        if (!worth.TryGetValue(water, out int value))
                        {
                            value = 0;
                            if (place.isTileOnMap(water.X, water.Y) && place.isTileFishable(water.X, water.Y))
                            {
                                int depth = FishingRod.distanceToLand(water.X, water.Y, place);
                                if (BitesIn(fish, place, water, depth, player, new Point(x, y)))
                                    value = 1 + depth;
                            }
                            worth[water] = value;
                        }
                        if (value > 0 && value * DepthWorth - walk > bestValue)
                        {
                            bestValue = value * DepthWorth - walk;
                            best = (new Point(x, y), water);
                        }
                    }
                }
            }
        }
        return best;
    }
}
