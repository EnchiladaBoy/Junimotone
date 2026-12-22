using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Extensions;
using StardewValley.Objects;

namespace JunimotoneLab;

/// <summary>
/// Farming scenarios that go round the whole farm: more places than the one with the plot (a barn, a shed,
/// the greenhouse, the cave, the farmhouse), each with a plot, fields, animals and chests of its own.
/// Afterwards the lab writes down what each looks like, and which places the farmer was really in.
/// </summary>
internal sealed partial class LabEntry
{
    private sealed class Ground
    {
        public ElsewherePlan Plan = null!;
        public string Name = "";
        public GameLocation Place = null!;
        public Point Origin;
        public int Width, Height;
        public List<string> Before = new();
    }

    private readonly List<Ground> elsewhere = new();
    private readonly List<string> tourSeen = new();
    private (GameLocation Place, Point Tile) farmStart;
    private int tourWalkSince;

    /// <summary>When the farmer was first seen in each place (ticks into the scenario).</summary>
    private readonly Dictionary<string, int> tourFirst = new();

    private static bool TourWalking => (bool)AccessTools.Property(WalkPilotType, "ActiveHere")!.GetValue(null)!;

    /// <summary>Put up the buildings the scenario needs. (Before anything else: they take up ground.)</summary>
    private void BuildElsewhere()
    {
        elsewhere.Clear();
        Farm farm = Game1.getFarm();
        if (scenario.Open || scenario.Elsewhere.Count > 0)
        {
            // The test save's farm is as wild as on the first day, and its trees and rocks would wall a barn in.
            ClearGround(farm, 0, 0, farm.map.RequireLayer("Back").LayerWidth, farm.map.RequireLayer("Back").LayerHeight);
        }
        if (scenario.Elsewhere.Count > 0)
        {
            SkipFirstVisitEvents();
            // What earlier scenarios left in the lab's buildings would be work to do.
            foreach (GameLocation inside in farm.buildings.Select(building => building.GetIndoors()).Where(inside => inside is AnimalHouse || inside?.ParentBuilding?.buildingType.Value == "Shed").ToList())
            {
                foreach (FarmAnimal old in inside.animals.Values.ToList())
                    inside.animals.Remove(old.myID.Value);
                (inside as AnimalHouse)?.animalsThatLiveHere.Clear();
                foreach (Vector2 tile in inside.objects.Keys.Where(tile => inside.objects[tile].QualifiedItemId != "(BC)99").ToList())
                    inside.objects.Remove(tile);
            }
        }
        foreach (ElsewherePlan plan in scenario.Elsewhere)
        {
            if (plan.Place == "Greenhouse")
            {
                // (What the door goes by, and what the farm goes by.)
                Game1.MasterPlayer.mailReceived.Add("ccPantry");
                Game1.getFarm().greenhouseUnlocked.Value = true;
            }
            if (plan.Place == "Cellar" && Utility.getHomeOfFarmer(Game1.player) is { upgradeLevel: < 3 } house)
            {
                houseWas = house.upgradeLevel;
                house.setMapForUpgradeLevel(3);
            }
            GameLocation place = plan.House.Length > 0 ? HouseFor(plan.House) : plan.Place == "FarmHouse" ? Utility.getHomeOfFarmer(Game1.player) : Game1.getLocationFromName(plan.Place)
                ?? throw new InvalidOperationException($"No place called '{plan.Place}'");
            elsewhere.Add(new Ground { Plan = plan, Name = plan.House.Length > 0 ? plan.House : plan.Place, Place = place });
        }
    }

    /// <summary>One of the other places as it is now: a new building's inside, and a farmhand's copy of a place, aren't always the ones there were at the start.</summary>
    private GameLocation Now(Ground ground) =>
        ground.Plan.House.Length > 0 ? HouseFor(ground.Plan.House) : Game1.getLocationFromName(ground.Place.NameOrUniqueName) ?? ground.Place;

    /// <summary>Do something with one of the other places as if its plot were the scenario's.</summary>
    private void On(Ground ground, Action act)
    {
        var kept = (farmPlace, farmOrigin, farmWidth, farmHeight);
        ground.Place = Now(ground);
        (farmPlace, farmOrigin, farmWidth, farmHeight) = (ground.Place, ground.Origin, ground.Width, ground.Height);
        try
        {
            act();
        }
        finally
        {
            (farmPlace, farmOrigin, farmWidth, farmHeight) = kept;
        }
    }

    private void SetUpElsewhere()
    {
        object marker = AccessTools.Property(AccessTools.TypeByName("Junimotone.Farming.FieldMarker"), "Instance")!.GetValue(null)!;
        object marks = AccessTools.Property(marker.GetType(), "Marks")!.GetValue(marker)!;
        Type rect = AccessTools.TypeByName("Junimotone.Core.TileRect");
        foreach (Ground ground in elsewhere)
        {
            GameLocation place = ground.Place = Now(ground);
            ground.Height = ground.Plan.Plot.Count;
            ground.Width = ground.Plan.Plot.Count == 0 ? 0 : ground.Plan.Plot.Max(row => row.Length);
            if (ground.Plan.Tile.Length > 0)
            {
                int[] at = ground.Plan.Tile.Split(',').Select(int.Parse).ToArray();
                ground.Origin = new Point(at[0], at[1]);
            }
            else if (ground.Width > 0)
                ground.Origin = FindGround(place, ground.Width, ground.Height, place.IsGreenhouse);
            On(ground, () =>
            {
                ClearGround(place, farmOrigin.X, farmOrigin.Y, farmWidth, farmHeight);
                foreach (Vector2 at in place.objects.Keys.Where(at => place.objects[at].isSpawnedObject.Value).ToList())
                    place.objects.Remove(at);
                var area = new Rectangle(farmOrigin.X * 64, farmOrigin.Y * 64, farmWidth * 64, farmHeight * 64);
                place.furniture.RemoveWhere(thing => thing is not BedFurniture && thing.GetBoundingBox().Intersects(area));
                StockAnimals(place, ground.Plan.Animals, ground.Name + "/");
                for (int y = 0; y < farmHeight; y++)
                {
                    for (int x = 0; x < ground.Plan.Plot[y].Length; x++)
                        Build(place, ground.Plan.Plot[y][x], new Vector2(farmOrigin.X + x, farmOrigin.Y + y));
                }
                PutChests(place, ground.Plan.Chests, ground.Name + "/");
                AccessTools.Method(marks.GetType(), "Clear")!.Invoke(marks, new object[] { place.NameOrUniqueName });
                foreach (string field in ground.Plan.Fields)
                {
                    int[] n = field.Split(',').Select(int.Parse).ToArray();
                    AccessTools.Method(marks.GetType(), "Add")!.Invoke(marks, new[] { place.NameOrUniqueName, Activator.CreateInstance(rect, farmOrigin.X + n[0], farmOrigin.Y + n[1], n[2], n[3])! });
                }
                ground.Before = Snap(place, out _, out _);
            });
            if (ground.Plan.WalledOff)
            {
                foreach (Vector2 tile in RoundTheDoor(ground))
                {
                    Game1.getFarm().terrainFeatures.Remove(tile);
                    Game1.getFarm().objects[tile] = new Fence(tile, "322", isGate: false);
                }
            }
        }
        AccessTools.Method(marker.GetType(), "Save")!.Invoke(marker, null);
    }

    /// <summary>The tiles in front of a building's door.</summary>
    private static List<Vector2> RoundTheDoor(Ground ground)
    {
        Building building = ground.Place.ParentBuilding ?? throw new InvalidOperationException($"{ground.Name} has no building to wall off");
        Point door = building.getPointForHumanDoor();
        return Enumerable.Range(-1, 3).Select(dx => new Vector2(door.X + dx, door.Y + 1)).ToList();
    }

    /// <summary>Where the farmer starts, when it isn't by the plot.</summary>
    private (GameLocation, Point) StartingPoint()
    {
        if (scenario.StartIn == "bed")
        {
            var home = Utility.getHomeOfFarmer(Game1.player);
            return (home, home.GetPlayerBedSpot());
        }
        Ground ground = elsewhere.Find(ground => ground.Name == scenario.StartIn) ?? throw new InvalidOperationException($"'{scenario.StartIn}' isn't one of the scenario's places");
        // Just inside its door.
        Warp exit = ground.Place.warps.First(warp => !warp.npcOnly.Value);
        return (ground.Place, new Point(exit.X, exit.Y - 1));
    }

    private string LabelOf(GameLocation? place) =>
        place is null ? "" : place.ParentBuilding is { } building && place.NameOrUniqueName != place.Name ? building.buildingType.Value : place.Name;

    /// <summary>Once a tick: where the farmer is, and whether it's on its way to another place.</summary>
    private void WatchTour()
    {
        string here = LabelOf(Game1.currentLocation);
        if (tourSeen.Count == 0 || tourSeen[^1] != here)
            tourSeen.Add(here);
        tourFirst.TryAdd(here, Game1.ticks - scenarioStart);
        if (tourWalkSince < 0 && TourWalking)
            tourWalkSince = Game1.ticks - scenarioStart;
        if (scenario.Verbose && elsewhere.Count > 0)
        {
            static int Id(object? thing) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(thing) % 10000;
            string state = $"farm {Id(Game1.getFarm())}" + string.Concat(Game1.getFarm().buildings.Where(b => b.GetIndoors() is AnimalHouse || b.buildingType.Value == "Shed").Select(b => $", {b.buildingType.Value} {Id(b)}/{Id(b.GetIndoors())}: {b.GetIndoors().animals.Length} animals {b.GetIndoors().objects.Length} things"))
                + $"; set up in {string.Join(", ", elsewhere.Select(g => $"{g.Name} {Id(g.Place)}"))}";
            if (state != tourState)
                farmLog.Add($"t{Game1.ticks - scenarioStart} [lab] {tourState = state}");
        }
    }

    private string tourState = "";

    /// <summary>
    /// The tick a plan means by "120", "walk+30" (thirty ticks after it first set off for another place) or
    /// "Greenhouse+10" (ten ticks after the farmer was first in there). Null while that hasn't happened yet.
    /// </summary>
    private int? TickOf(string when)
    {
        int plus = when.IndexOf('+');
        if (plus < 0)
            return int.Parse(when);
        int after = int.Parse(when.Substring(plus + 1));
        string what = when.Substring(0, plus);
        if (what == "walk")
            return tourWalkSince < 0 ? null : tourWalkSince + after;
        return tourFirst.TryGetValue(what, out int since) ? since + after : null;
    }

    /// <summary>Another animal turns up in a place, as when one comes in from the farm.</summary>
    private void ComeIn(string name)
    {
        Ground ground = elsewhere.Find(ground => ground.Name == name)!;
        On(ground, () =>
        {
            var late = new FarmAnimal("White Cow", Game1.random.NextInt64(1, long.MaxValue), Game1.player.UniqueMultiplayerID);
            late.growFully();
            late.currentProduce.Value = null;
            ((AnimalHouse)ground.Place).adoptAnimal(late);
            late.Position = new Vector2((farmOrigin.X + 3) * 64f, (farmOrigin.Y + 2) * 64f);
            farmAnimals.Add((name + "/late", late));
        });
    }

    private Dictionary<string, object?> ElsewhereAfter()
    {
        var after = new Dictionary<string, object?>();
        foreach (Ground ground in elsewhere)
        {
            On(ground, () =>
            {
                List<string> now = Snap(ground.Place, out List<string> wet, out Dictionary<string, string> crops);
                after[ground.Name] = new Dictionary<string, object?>
                {
                    ["before"] = ground.Before, ["after"] = now, ["wet"] = wet, ["crops"] = crops,
                    ["hayOut"] = ground.Place is AnimalHouse barn ? barn.numberOfObjectsWithName("Hay") : 0,
                    ["lying"] = ground.Place.objects.Values.Count(o => o.isSpawnedObject.Value),
                };
            });
        }
        return after;
    }

    /// <summary>Leave the other places as they were found.</summary>
    private void ClearElsewhere()
    {
        foreach (Ground ground in elsewhere)
        {
            On(ground, () => ClearGround(ground.Place, farmOrigin.X, farmOrigin.Y, farmWidth, farmHeight));
            if (ground.Plan.WalledOff)
            {
                foreach (Vector2 tile in RoundTheDoor(ground))
                    Game1.getFarm().objects.Remove(tile);
            }
        }
        elsewhere.Clear();
        if (houseWas >= 0)
            Utility.getHomeOfFarmer(Game1.player).setMapForUpgradeLevel(houseWas);
        houseWas = -1;
    }

    /// <summary>How big the farmhouse was before a scenario had a cellar put under it.</summary>
    private int houseWas = -1;
}
