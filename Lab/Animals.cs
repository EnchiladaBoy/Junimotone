using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Characters;
using StardewValley.Extensions;

namespace JunimotoneLab;

/// <summary>
/// Farming scenarios with animals: in a barn or a coop the lab builds at the far end of the farm, or out on
/// the farm beside the plot. The lab puts the animals there with or without something to milk or shear,
/// and writes down afterwards which were petted, what they still carry, and how much hay is in the trough.
/// </summary>
internal sealed partial class LabEntry
{
    private readonly List<(string Name, Character Animal)> farmAnimals = new();

    private bool InAnimalHouse => scenario.House.Length > 0;

    /// <summary>The inside of a building of this type, built if there isn't one yet.</summary>
    private GameLocation HouseFor(string type)
    {
        Farm farm = Game1.getFarm();
        // (As a farmhand: only the host's game can make the inside of a building, so its lab has put one there.)
        foreach (Building standing in farm.buildings)
        {
            if (standing.buildingType.Value == type && standing.GetIndoors() is { } there)
            {
                // The inside a new building has at first is thrown away, and the game goes on finding that one by its name.
                if (!ReferenceEquals(Game1.getLocationFromName(there.NameOrUniqueName), there))
                    Game1.flushLocationLookup();
                return there;
            }
        }
        Point at = FindGround(farm, 9, 8, diggable: true, last: true);
        ClearGround(farm, at.X, at.Y, 9, 8);
        if (!farm.buildStructure(type, new Vector2(at.X + 1, at.Y + 2), Game1.player, out Building built, magicalConstruction: true, skipSafetyChecks: true))
            throw new InvalidOperationException($"The lab couldn't build a {type}");
        built.daysOfConstructionLeft.Value = 0;
        built.load();   // (or the game does it at the building's first update, and makes its inside anew)
        farmGround.Clear();
        return built.GetIndoors() ?? throw new InvalidOperationException($"A {type} has no inside");
    }

    /// <summary>Put animals where they start: "Kind@x,y" with ":ready" for one with something to milk or shear, ":petted" and ":baby".</summary>
    /// <param name="prefix">What to put before their names in the results.</param>
    private void StockAnimals(GameLocation place, IReadOnlyList<string> animals, string prefix = "")
    {
        foreach (FarmAnimal old in place.animals.Values.ToList())
            place.animals.Remove(old.myID.Value);
        place.characters.RemoveWhere(character => character is Pet);
        if (place is AnimalHouse house)
        {
            house.animalsThatLiveHere.Clear();
            foreach (Vector2 tile in house.objects.Keys.Where(tile => house.objects[tile].QualifiedItemId != "(BC)99").ToList())
                house.objects.Remove(tile);
        }
        // (A building put up while someone stands on the farm comes without its fittings: a hopper, for the hay.)
        foreach (var item in place.ParentBuilding?.GetData()?.IndoorItems ?? new())
        {
            var tile = new Vector2(item.Tile.X, item.Tile.Y);
            if (!place.objects.ContainsKey(tile) && ItemRegistry.Create(item.ItemId) is StardewValley.Object thing and not StardewValley.Objects.Furniture)
            {
                thing.TileLocation = tile;
                place.objects.Add(tile, thing);
            }
        }
        if (scenario.Hay >= 0)
            Game1.getFarm().piecesOfHay.Value = scenario.Hay;
        foreach (string entry in animals)
        {
            string[] parts = entry.Split('@', 2);
            string[] where = parts[1].Split(':');
            int[] at = where[0].Split(',').Select(int.Parse).ToArray();
            var position = new Vector2((farmOrigin.X + at[0]) * 64f, (farmOrigin.Y + at[1]) * 64f);
            if (parts[0] is "Cat" or "Dog")
            {
                var pet = new Pet(farmOrigin.X + at[0], farmOrigin.Y + at[1], "0", parts[0]) { currentLocation = place };
                if (where.Contains("petted"))
                    pet.lastPetDay[Game1.player.UniqueMultiplayerID] = Game1.Date.TotalDays;
                place.characters.Add(pet);
                farmAnimals.Add((prefix + entry, pet));
                continue;
            }
            var animal = new FarmAnimal(parts[0], Game1.random.NextInt64(1, long.MaxValue), Game1.player.UniqueMultiplayerID);
            if (!where.Contains("baby"))
                animal.growFully();
            animal.currentProduce.Value = where.Contains("ready") ? animal.GetProduceID(Game1.random) : null;
            animal.wasPet.Value = where.Contains("petted");
            if (place is AnimalHouse home)
                home.adoptAnimal(animal);
            else
            {
                place.animals.Add(animal.myID.Value, animal);
                animal.currentLocation = place;
            }
            animal.Position = position;
            farmAnimals.Add((prefix + entry, animal));
        }
    }

    /// <summary>What has become of them.</summary>
    private Dictionary<string, object?> AnimalsAfter()
    {
        var after = new Dictionary<string, object?>();
        foreach ((string name, Character animal) in farmAnimals)
        {
            after[name] = animal switch
            {
                FarmAnimal farmAnimal => new Dictionary<string, object?> { ["petted"] = farmAnimal.wasPet.Value, ["carries"] = farmAnimal.currentProduce.Value ?? "", ["tile"] = farmAnimal.TilePoint.ToString(), ["in"] = string.Join("+", PlacesWith(farmAnimal)) },
                Pet pet => new Dictionary<string, object?> { ["petted"] = pet.lastPetDay.TryGetValue(Game1.player.UniqueMultiplayerID, out int day) && day == Game1.Date.TotalDays, ["carries"] = "", ["tile"] = pet.TilePoint.ToString() },
                _ => null,
            };
        }
        return after;
    }

    /// <summary>The places that have an animal in them, by the game's own lists.</summary>
    private IEnumerable<string> PlacesWith(FarmAnimal animal)
    {
        var places = new List<GameLocation> { Game1.getFarm() };
        places.AddRange(Game1.getFarm().buildings.Select(building => building.GetIndoors()).Where(inside => inside is not null));
        return places.Where(place => place.animals.ContainsKey(animal.myID.Value)).Select(place => $"{LabelOf(place)}{(ReferenceEquals(place.animals[animal.myID.Value], animal) ? "" : " (another of it)")}");
    }

    private void RemoveAnimals()
    {
        foreach ((_, Character animal) in farmAnimals)
        {
            GameLocation place = animal.currentLocation ?? farmPlace!;
            if (animal is FarmAnimal farmAnimal)
                place.animals.Remove(farmAnimal.myID.Value);
            else if (animal is Pet pet)
                place.characters.Remove(pet);
        }
        farmAnimals.Clear();
    }
}
