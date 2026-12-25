using System;
using System.Collections.Generic;
using System.Linq;
using Junimotone.Core;
using Junimotone.People;
using Junimotone.Walking;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Extensions;
using StardewValley.Locations;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;
using StardewValley.Tools;

namespace Junimotone.Farming;

/// <summary>
/// The part of the farm chores that goes round the whole farm. When the place it's in is done, it looks
/// (without going there) at the farm's other places: the barns, coops and sheds, the greenhouse, the cave,
/// the farmhouse and its cellar. The nearest with something to do is next, and <see cref="WalkPilot"/>
/// takes the farmer there, through the same doors a player uses. One with nothing to do isn't gone to.
/// </summary>
internal sealed partial class FarmPilot
{
    /// <summary>Another place of the farm, and the way to it from where the farmer is.</summary>
    /// <param name="Door">The tile the way in lands on.</param>
    /// <param name="Far">How far off it is, roughly, in tiles.</param>
    private readonly record struct Ahead(GameLocation Place, Point Door, int Far);

    /*********
    ** Which places
    *********/
    /// <summary>The places that make up the farm a place belongs to, for this player.</summary>
    private static List<GameLocation> PlacesOf(GameLocation start, Farmer player)
    {
        var places = new List<GameLocation>();
        void Add(GameLocation? place)
        {
            if (place is not null && !places.Exists(other => other.NameOrUniqueName == place.NameOrUniqueName))
                places.Add(place);
        }

        if (start is IslandWest or IslandFarmHouse)
        {
            Add(Game1.getLocationFromName("IslandWest"));
            if (Game1.getLocationFromName("IslandWest") is IslandWest { farmhouseRestored.Value: true })
                Add(Game1.getLocationFromName("IslandFarmHouse"));
            return places;
        }

        Farm farm = Game1.getFarm();
        Add(farm);
        foreach (Building building in farm.buildings)
        {
            // (The greenhouse's door goes by the host's mail: see GreenhouseBuilding.OnUseHumanDoor.)
            if (building.isUnderConstruction() || (building is GreenhouseBuilding && !Game1.MasterPlayer.mailReceived.Contains("ccPantry")))
                continue;
            // (Not among the slimes, who hurt; and other players' homes are theirs to see to.)
            if (building.GetIndoors() is { } inside and not SlimeHutch and not FarmHouse)
                Add(inside);
        }
        if (Utility.getHomeOfFarmer(player) is { } home)
        {
            Add(home);
            if (home.upgradeLevel >= 3 && home.GetCellarName() is string cellar)
                Add(Game1.getLocationFromName(cellar));
        }
        Add(Game1.getLocationFromName("FarmCave"));
        return places;
    }

    private static bool IsOneOf(List<GameLocation> places, GameLocation place) =>
        places.Exists(other => other.NameOrUniqueName == place.NameOrUniqueName);

    /// <summary>
    /// Whether this copy of the game knows what a place looks like without being in it. The host's always
    /// does; a farmhand's is only told about the farm and its buildings, the greenhouse and the farmhouses.
    /// </summary>
    internal static bool Known(GameLocation place) =>
        AlwaysKnown(place) || ReferenceEquals(place, Game1.currentLocation);

    /// <summary>The same, wherever the farmer is.</summary>
    internal static bool AlwaysKnown(GameLocation place) =>
        Game1.IsMasterGame || place.isAlwaysActive.Value || place.GetRootLocation()?.isAlwaysActive.Value == true;

    /// <summary>The farm's other places that there's a way to on foot, nearest first.</summary>
    private static List<Ahead> PlacesAhead(Run run, GameLocation here, Farmer player)
    {
        run.Ways ??= PlaceMap.Build(player);
        Point at = player.TilePoint;
        var ahead = new List<Ahead>();
        foreach (GameLocation place in PlacesOf(here, player))
        {
            if (place.NameOrUniqueName == here.NameOrUniqueName || run.Blocked.Contains(place.NameOrUniqueName))
                continue;
            if (run.Ways.Route(here.NameOrUniqueName, at.X, at.Y, place.NameOrUniqueName) is { Count: > 0 } route)
                ahead.Add(new Ahead(place, new Point(route[^1].ArriveX, route[^1].ArriveY), PlaceGraph.Length(route, at.X, at.Y)));
        }
        ahead.Sort((a, b) => a.Far.CompareTo(b.Far));
        return ahead;
    }

    private static IReadOnlyList<TileRect> FieldsIn(GameLocation place) =>
        FieldMarker.Instance?.Marks.In(FieldMarker.NameOf(place)) ?? Array.Empty<TileRect>();

    /*********
    ** Looking from outside
    *********/
    /// <summary>Read a place the farmer isn't in as they would find it on coming in by its door. What's planned with it is thrown away.</summary>
    private static Run LookInto(Run run, Ahead ahead, Farmer player, FarmingSettings settings)
    {
        var look = new Run { Place = ahead.Place, PlaceName = FieldMarker.NameOf(ahead.Place), Touring = true, AnyFields = run.AnyFields };
        look.SeedKinds.UnionWith(run.SeedKinds);
        look.AnimalsLeft.UnionWith(run.AnimalsLeft);
        look.Scanner.Scan(ahead.Place, player, FieldsIn(ahead.Place), Game1.ticks, Wanted(look, settings, ahead.Place));
        look.Route.Build(look.Scanner.Grid, ahead.Door.X, ahead.Door.Y);
        return look;
    }

    /// <summary>Whether there's anything to do in a place that was looked into.</summary>
    private bool WorthGoing(Run look, Ahead ahead, Farmer player, FarmingSettings settings) =>
        MakePlan(look, ahead.Place, player, ahead.Door, settings, FieldsIn(ahead.Place)) || AnimalsWaiting(look, ahead.Place, player, settings);

    private static bool AnimalsWaiting(Run look, GameLocation place, Farmer player, FarmingSettings settings) =>
        settings.Animals && NearestAnimal(look, place, player, out _) is not null;

    /// <summary>How many plants in a place are waiting to be watered.</summary>
    private static int Thirsty(GameLocation place)
    {
        int thirsty = 0;
        void Count(HoeDirt? dirt)
        {
            if (dirt?.crop is { dead.Value: false } && !dirt.isWatered())
                thirsty++;
        }
        foreach (TerrainFeature feature in place.terrainFeatures.Values)
            Count(feature as HoeDirt);
        foreach (StardewValley.Object thing in place.objects.Values)
            Count((thing as IndoorPot)?.hoeDirt.Value);
        return thirsty;
    }

    private static bool HasWater(GameLocation place)
    {
        xTile.Layers.Layer back = place.map.RequireLayer("Back");
        for (int y = 0; y < back.LayerHeight; y++)
        {
            for (int x = 0; x < back.LayerWidth; x++)
            {
                if (place.CanRefillWateringCanOnTile(x, y))
                    return true;
            }
        }
        return false;
    }

    /// <summary>Whether a place still to come has more to water than the can holds now, and no water of its own.</summary>
    private static bool DryAhead(Run run, List<Ahead> ahead, Farmer player, FarmingSettings settings)
    {
        if (!settings.Water || ToolOf(player, FarmTool.Can) is not WateringCan can || can.IsBottomless || can.WaterLeft >= can.waterCanMax)
            return false;
        foreach (Ahead next in ahead)
        {
            if (run.Visits.GetValueOrDefault(next.Place.NameOrUniqueName) == 0 && Known(next.Place) && Thirsty(next.Place) > can.WaterLeft && !HasWater(next.Place))
                return true;
        }
        return false;
    }

    /*********
    ** Going on
    *********/
    /// <summary>Put down what a place leaves to be said about it, once, when it's done with.</summary>
    private static void CloseBooks(Run run)
    {
        if (run.Booked || run.Place is null)
            return;
        run.Booked = true;
        run.OutOfReach[run.PlaceName] = run.Unreached.Count;
        if (run.Fields.Count > 0 && !run.FieldPlaces.Contains(run.Place))
            run.FieldPlaces.Add(run.Place);
        var kept = new Dictionary<string, int>();
        foreach (KeyValuePair<Point, string> pair in run.Scanner.Kept)
        {
            // (Not what it has just put there itself.)
            if (!run.PutDown.Contains(pair.Key))
                kept[pair.Value] = kept.GetValueOrDefault(pair.Value) + 1;
        }
        run.Kept[run.PlaceName] = kept;
        run.Visits[run.PlaceName] = run.Visits.GetValueOrDefault(run.PlaceName) + 1;
    }

    /// <summary>The place it's in is done: go on to the next one that has something to do. False if there's none left.</summary>
    private bool GoOn(Run run, GameLocation place, Farmer player, FarmingSettings settings)
    {
        CloseBooks(run);
        if (!run.Touring)
            return false;
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        List<Ahead> ahead = PlacesAhead(run, place, player);

        // Pots in a shed, and no water in there: fill the can while there's some about.
        bool dry = DryAhead(run, ahead, player, settings);
        if (dry && !run.ToppedUp && !run.NoWater)
        {
            run.ToppedUp = true;
            if (BeginRefill(run, place, justInCase: true))
                return true;
        }

        GameLocation? next = null;
        foreach (Ahead other in ahead)
        {
            string name = other.Place.NameOrUniqueName;
            if (run.Visits.GetValueOrDefault(name) > 0)
                continue;
            if (!Known(other.Place))
            {
                // (Nobody can tell from here: go and see, if there's anything it could collect there.)
                if (Wanted(run, settings, other.Place) == FindKind.None)
                    continue;
                next = other.Place;
                break;
            }
            Run look = LookInto(run, other, player, settings);
            if (WorthGoing(look, other, player, settings) || (dry && other.Place is Farm && !run.ToppedUp))
            {
                next = other.Place;
                break;
            }
            Log?.Invoke($"nothing to do in {name}, coming in at {other.Door}: {look.Scanner.Plots.Count} plots, {look.Scanner.Finds.Count} finds, {other.Place.animals.Length} animals, {look.Unreached.Count} out of reach");
            // Nothing it can do there. What it would have said about it is still worth saying.
            run.Visits[name] = 1;
            run.OutOfReach[name] = look.Unreached.Count;
            foreach (string note in look.Tally.Notes)
                Note(run, note);
        }
        if (next is null)
        {
            // Animals come and go: one that was outdoors when the barn was seen to may be in there now.
            foreach (Ahead other in ahead)
            {
                if (run.Visits.GetValueOrDefault(other.Place.NameOrUniqueName) == 1 && Known(other.Place) && AnimalsWaiting(LookInto(run, other, player, settings), other.Place, player, settings))
                {
                    next = other.Place;
                    break;
                }
            }
        }
        Log?.Invoke($"looked round {ahead.Count} other places in {(System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency:0.0} ms: {(next is null ? "nothing more to do" : "on to " + next.NameOrUniqueName)}");
        return next is not null && SetOut(run, next);
    }

    /// <summary>Hand the farmer over to the walk, to take them to another place.</summary>
    private bool SetOut(Run run, GameLocation next)
    {
        Idle(run);
        run.Path.Clear();
        run.Input.Remove();
        if (WalkPilot.Instance is { } walk && walk.StartFor(next, run.Ways ??= PlaceMap.Build(Game1.player)))
        {
            run.GoingTo = next;
            return true;
        }
        run.Input.Install();
        run.Blocked.Add(next.NameOrUniqueName);
        Note(run, $"{Whereabouts.PlaceName(next)} wasn't tended: couldn't set off for it");
        return false;
    }

    /// <summary>On the way to another place: the walk has the farmer until it's there, or can't get there, or is stopped.</summary>
    private void Travel(Run run)
    {
        if (WalkPilot.ActiveHere)
            return;
        GameLocation goal = run.GoingTo!;
        run.GoingTo = null;
        WalkPilot.Tally walk = WalkPilot.Instance!.Report;
        run.Tally.Gates += walk.Gates;
        if (!walk.Reached && !walk.NoWay)
        {
            // Stopped: the player, a menu, a cutscene. The chores stop with it, and for the same reason.
            const string walking = "Walking stopped";
            Finish(run, walk.Ended.StartsWith(walking, StringComparison.Ordinal) ? "Farming stopped" + walk.Ended.Substring(walking.Length) : "Farming stopped", done: false);
            return;
        }
        if (!walk.Reached)
        {
            run.Blocked.Add(goal.NameOrUniqueName);
            Log?.Invoke($"no way to {goal.NameOrUniqueName}: {walk.Why}");
            Note(run, run.Errand is not null ? $"the chests in {WalkPilot.InASentence(Whereabouts.PlaceName(goal))} couldn't be got to: {walk.Why}"
                : $"{Whereabouts.PlaceName(goal)} wasn't tended: {walk.Why}");
        }
        if (!run.Input.Install())
        {
            Finish(run, "Farming stopped", done: false);
            return;
        }
        // (Turned back on the way: it's wherever it got to, and goes on from there.)
        SettleIn(run, Game1.currentLocation);
    }
}
