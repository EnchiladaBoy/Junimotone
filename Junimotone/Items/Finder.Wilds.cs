using System;
using System.Collections.Generic;
using System.Linq;
using Junimotone.Core;
using Junimotone.Farming;
using Junimotone.Mining;
using Junimotone.Walking;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Tools;

namespace Junimotone.Items;

/// <summary>The sources that take some work: water that a fish bites in, and the floors of the mines.</summary>
internal sealed partial class Finder
{
    private List<GameLocation>? waters;

    /// <summary>The places with water to fish in.</summary>
    private List<GameLocation> WatersInReach()
    {
        if (waters is not null)
            return waters;
        waters = new List<GameLocation>();
        foreach (string name in any.Keys.Append(startsIn).Distinct())
        {
            if (Game1.getLocationFromName(name) is { } place and not (Farm or MineShaft) && place.GetData()?.Fish is { Count: > 0 } && place.canFishHere())
                waters.Add(place);
        }
        return waters;
    }

    private void Caught(Want want, List<Source> sources, bool settle)
    {
        // (Most of what's wanted is no fish at all.)
        var ids = want.Ids.Where(id => Waters.FactsOf(id) is { ByPot: false } && WantList.Sample(id) is Item one && want.Counts(one)).ToList();
        if (ids.Count == 0)
            return;
        foreach (GameLocation place in WatersInReach())
        {
            List<Biter> biters = Waters.In(place, ids, player);
            biters.RemoveAll(fish => !Waters.RightWeather(fish, place));
            if (biters.Count == 0)
                continue;
            var source = new Source { Kind = SourceKind.Fish, Place = place, Count = SourcePlan.NoEnd, Distance = Arrival(place) };
            source.Biters.AddRange(biters);
            int then = OpeningHours.After(Game1.timeOfDay, source.Distance);
            var now = biters.Where(fish => Waters.BitesAt(fish, place, then) && Waters.Level(fish) <= player.FishingLevel).ToList();
            string where = NameOf(place);
            if (now.Count == 0)
            {
                // What it would take: another hour, or a better fisher.
                source.Label = $"Bites at {where}";
                int next = biters.Select(fish => fish.Facts.NextAfter(then)).Where(time => time > 0).DefaultIfEmpty(0).Min(), level = biters.Min(Waters.Level);
                if (level > player.FishingLevel)
                    source.Problem = $"takes fishing level {level}";
                else if (next > 0)
                    source.Problem = $"not until {OpeningHours.Clock(next)}";
                else
                    continue;
                sources.Add(source);
                continue;
            }
            int until = now.Max(fish => fish.Facts.Until(then));
            source.Label = $"{(now.Count > 1 ? $"{now.Count} kinds bite" : "Bites")} at {where}{(until is > 0 and < 2600 ? $", until {OpeningHours.Clock(until)}" : "")}";
            if (!player.Items.OfType<FishingRod>().Any())
                source.Problem = "you need a fishing rod";
            else if (Waters.Rod(player, source) is null)
                source.Problem = "too hard for a training rod";
            else if (settle)
            {
                if (SpotAt(place, now) is not (Point stand, Point water))
                    continue;
                source.Stand = stand;
                source.Tile = water;
                source.Distance = Distance(place, stand);
            }
            sources.Add(source);
        }
    }

    /// <summary>How far it is to a place, up to coming in.</summary>
    public float Arrival(GameLocation place)
    {
        string name = place.NameOrUniqueName;
        return name == startsIn ? 0 : open.TryGetValue(name, out (int Length, Way By) way) || any.TryGetValue(name, out way) ? way.Length : float.PositiveInfinity;
    }

    private (Point Stand, Point Water)? SpotAt(GameLocation place, List<Biter> fish)
    {
        if (Ground(place) is not GroundScanner ground)
            return null;
        var route = new MineRoute();
        foreach (Point landing in Landings(place, ground).Take(LandingTries))
        {
            route.Build(ground.Grid, landing.X, landing.Y);
            if (Waters.Spot(place, fish, player, ground, route) is { } spot)
                return spot;
        }
        return null;
    }

    /*********
    ** The mines
    *********/
    /// <summary>Whether a floor the farmer is on will do for a start: one that has the thing, or a few above.</summary>
    public static bool Suits(MineShaft mine, MineGood good) =>
        mine.getMineArea() != MineShaft.desertArea && mine.mineLevel <= good.To && mine.mineLevel >= good.From - MineGoods.WalkDown;

    private void Dug(Want want, List<Source> sources)
    {
        foreach (string id in want.Ids)
        {
            if (MineGoods.Find(id) is MineGood good && WantList.Sample(id) is Item one && want.Counts(one) && Down(good, id, onFoot: false) is Source source)
                sources.Add(source);
        }
    }

    /// <summary>Down the mines: for something that's there, for a monster, or for a floor.</summary>
    /// <param name="onFoot">Walk down however far the elevator doesn't go yet.</param>
    private Source? Down(MineGood good, string id, bool onFoot)
    {
        bool inside = here is MineShaft mine && Suits(mine, good);
        // (No way to the mines: before the landslide is cleared, or from the desert.)
        if (Game1.getLocationFromName("Mine") is not { } top || (!inside && float.IsInfinity(Arrival(top))))
            return null;
        int deepest = MineShaft.lowestLevelReached, stop = MineGoods.Elevator(good, deepest, onFoot);
        if (Entrance(top, stop > 0 ? "MineElevator" : "Mine") is not Point way)
            return null;
        var source = new Source
        {
            Kind = SourceKind.Mine, Place = top, Tile = way, Count = SourcePlan.NoEnd, Good = good, Mined = id, OnFoot = onFoot,
            Distance = inside ? 0 : Distance(top, way),
            Label = $"The mines, floor{(good.From == good.To ? $" {good.From}" : $"s {good.From} to {good.To}")}{(good.How.Length > 0 ? $": {good.How}" : "")}",
        };
        int leave = Assist.Config.Mining.LeaveByTime;
        if (FarmScanner.FindTool(player, FarmTool.Pickaxe) < 0)
            source.Problem = "you need a pickaxe";
        else if (good.Hunt && MineActions.FindWeapon(player) < 0)
            source.Problem = "you need a weapon";
        else if (!inside && stop < 0)
            source.Problem = deepest < 5 ? "too far down: the elevator doesn't run yet" : $"too far down: the elevator only goes to floor {Math.Min(deepest, 120) / 5 * 5} so far";
        else if (leave > 0 && OpeningHours.After(Game1.timeOfDay, source.Distance) >= leave)
            source.Problem = "too late in the day for the mines";
        else if (!inside)
            source.Problem = WhyShut(top, out _, out _);
        if (source.Problem.Length == 0 && MineActions.FindWeapon(player) < 0)
            source.Label += " (you have no weapon)";
        return source;
    }

    /// <summary>The tile to press for the elevator, or for the ladder down.</summary>
    private static Point? Entrance(GameLocation top, string action)
    {
        foreach ((Point at, string[] words) in PlaceMap.Pressed(top))
        {
            // (The other "Mine" there, with a number to it, is the quarry's.)
            if (words.Length == 1 && words[0] == action)
                return at;
        }
        return null;
    }
}
