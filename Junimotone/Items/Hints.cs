using System;
using System.Collections.Generic;
using System.Linq;
using Junimotone.Core;
using StardewValley;
using StardewValley.GameData.Crops;
using StardewValley.GameData.FruitTrees;
using StardewValley.GameData.Shops;
using StardewValley.TokenizableStrings;

namespace Junimotone.Items;

/// <summary>
/// How a thing is come by when it isn't there for the fetching: what it grows from and when, what it's
/// made with, when and where it bites, who sells it out of reach. One short sentence, from the game's own data.
/// </summary>
internal static class Hints
{
    private static readonly Dictionary<string, string> Kept = new();

    /// <summary>What isn't in any of the game's lists, or not in a way a player could use.</summary>
    private static readonly Dictionary<string, string> Known = new(StringComparer.Ordinal)
    {
        ["(O)388"] = "Chop trees and twigs for it",
        ["(O)709"] = "Chop hardwood stumps for it, in the Secret Woods every day",
        ["(O)92"] = "Chop trees for it",
        ["(O)771"] = "Cut weeds for it",
        ["(O)330"] = "Dig with a hoe for it",
        ["(O)178"] = "Cut grass with a silo on the farm",
        ["(O)78"] = "In the mines' boxes, barrels and earth",
        ["(O)412"] = "Dig for it in winter, where worms stick out of the ground",
        ["(O)416"] = "Dig for it in winter, where worms stick out of the ground",
        ["(O)386"] = "Dig for it in the Skull Cavern",
        ["(O)74"] = "Rare: from the deepest floors of the mines and the Skull Cavern",
        ["(O)749"] = "Break rocks below floor 20 of the mines",
        ["(O)309"] = "Shake or chop oak trees",
        ["(O)310"] = "Shake or chop maple trees",
        ["(O)311"] = "Shake or chop pine trees",
        ["(O)851"] = "From magma duggies and caps in the volcano",
        ["(O)848"] = "Mined and fought for in the volcano",
        ["(O)413"] = "From slimes",
        ["(O)157"] = "Fish anywhere for it",
        ["(O)152"] = "Fish in the sea for it",
        ["(O)153"] = "Fish in fresh water for it",
        ["(O)167"] = "Trash: fish for it, or look in bins",
        ["(O)168"] = "Trash: fish for it, or look in bins",
        ["(O)169"] = "Trash: fish for it, or look in bins",
        ["(O)170"] = "Trash: fish for it, or look in bins",
        ["(O)171"] = "Trash: fish for it, or look in bins",
        ["(O)172"] = "Trash: fish for it, or look in bins",
    };

    /// <summary>Shops there's no way to on foot, or that this doesn't go to.</summary>
    private static readonly Dictionary<string, string> FarShops = new(StringComparer.Ordinal)
    {
        ["Sandy"] = "Sandy sells it, in the desert",
        ["DesertTrade"] = "The desert trader has it, for something in return",
        ["ShadowShop"] = "Krobus sells it, in the sewers",
        ["Dwarf"] = "The dwarf in the mines sells it",
        ["VolcanoShop"] = "The dwarf in the volcano sells it",
        ["IslandTrade"] = "The island trader has it, for something in return",
        ["ResortBar"] = "Sold at the island's resort",
        ["QiGemShop"] = "Mr. Qi has it, for gems",
        ["Bookseller"] = "The bookseller has it, on some days",
        ["Casino"] = "The casino in the desert has it",
    };

    public static string For(Want want)
    {
        if (want.Hint.Length > 0)
            return Sentence(want.Hint);
        string? id = want.Ids.FirstOrDefault();
        if (id is null || want.Ids.Count > 4)
            return "";
        // (The season and the clock are part of some of these.)
        string key = $"{id} {want.CaughtOnly} {want.Quality} {Game1.Date.TotalDays}";
        if (Kept.TryGetValue(key, out string? hint))
            return hint;
        if (Kept.Count > 500)
            Kept.Clear();
        try
        {
            hint = Work(want, id);
        }
        catch (Exception)
        {
            hint = "";
        }
        return Kept[key] = hint;
    }

    public static void Reset() => Kept.Clear();

    private static string Work(Want want, string id)
    {
        if (Known.TryGetValue(id, out string? known))
            return known;
        if (id.StartsWith("(O)", StringComparison.Ordinal) && Fish(id.Substring(3)) is { Length: > 0 } bites)
            return bites;
        if (Wild(id) is { Length: > 0 } wild)
            return wild;
        if (Grows(id) is { Length: > 0 } grows)
            return want.Quality > 0 ? $"{grows}. It has to be of better quality" : grows;
        if (Made(id) is { Length: > 0 } made)
            return made;
        if (MineGoods.Find(id) is MineGood good)
            return $"In the mines, floors {good.From} to {good.To}: {good.How}";
        if (Sold(id) is { Length: > 0 } sold)
            return sold;
        return ItemRegistry.GetData(id)?.Category switch
        {
            StardewValley.Object.EggCategory or StardewValley.Object.MilkCategory or StardewValley.Object.sellAtPierresAndMarnies => "From the farm's animals",
            StardewValley.Object.artisanGoodsCategory => "Made in one of the farm's machines",
            StardewValley.Object.syrupCategory => "Tapped from trees",
            _ => "",
        };
    }

    private static string Sentence(string text) => char.ToUpperInvariant(text[0]) + text.Substring(1);

    internal static string Seasons(IEnumerable<Season> seasons)
    {
        var list = seasons.Distinct().OrderBy(season => season).Select(season => Utility.getSeasonNameFromNumber((int)season).ToLowerInvariant()).ToList();
        return list.Count == 4 ? "any season" : List(list);
    }

    internal static string List(IReadOnlyList<string> words) =>
        words.Count <= 1 ? string.Concat(words) : string.Join(", ", words.Take(words.Count - 1)) + " and " + words[^1];

    /// <summary>Where and when it grows wild.</summary>
    private static string Wild(string id)
    {
        var places = new List<string>();
        var seasons = new HashSet<Season>();
        foreach (var location in Game1.locationData)
        {
            // (The island isn't somewhere to send anyone for a leek.)
            if (location.Key.StartsWith("Island", StringComparison.Ordinal))
                continue;
            foreach (var spawn in location.Value.Forage ?? new())
            {
                if (spawn.ItemId is null || ItemRegistry.QualifyItemId(spawn.ItemId) != id)
                    continue;
                if (spawn.Season is Season one)
                    seasons.Add(one);
                else if (SeasonsIn(spawn.Condition) is { Count: > 0 } some)
                    seasons.UnionWith(some);
                else
                    seasons.UnionWith(Enum.GetValues<Season>());
                string name = Walking.WalkPilot.InASentence(People.Whereabouts.PlaceName(location.Key));
                if (!places.Contains(name))
                    places.Add(name);
            }
        }
        if (places.Count == 0)
            return "";
        string when = seasons.Count is > 0 and < 4 ? $" in {Seasons(seasons)}" : "";
        return $"Found{when}: {List(places.Take(3).ToList())}";
    }

    /// <summary>What it grows from, and when.</summary>
    private static string Grows(string id)
    {
        foreach (KeyValuePair<string, CropData> crop in Game1.cropData)
        {
            if (ItemRegistry.QualifyItemId(crop.Value.HarvestItemId) == id && ItemRegistry.GetData("(O)" + crop.Key) is { } seed)
                return $"Grows from {seed.DisplayName}{(crop.Value.Seasons?.Count > 0 ? $", in {Seasons(crop.Value.Seasons)}" : "")}";
        }
        foreach (KeyValuePair<string, FruitTreeData> tree in Game1.fruitTreeData)
        {
            if (tree.Value.Fruit?.Any(fruit => ItemRegistry.QualifyItemId(fruit.ItemId) == id) == true)
                return $"Grows on a {TokenParser.ParseText(tree.Value.DisplayName).ToLowerInvariant()} tree{(tree.Value.Seasons?.Count > 0 ? $", in {Seasons(tree.Value.Seasons)}" : "")}";
        }
        return "";
    }

    /// <summary>A recipe that makes it, and whether the farmer knows it.</summary>
    private static string Made(string id)
    {
        foreach ((Dictionary<string, string> recipes, bool cooking) in new[] { (CraftingRecipe.craftingRecipes, false), (CraftingRecipe.cookingRecipes, true) })
        {
            foreach (KeyValuePair<string, string> recipe in recipes)
            {
                string[] parts = recipe.Value.Split('/');
                if (parts.Length < 4)
                    continue;
                string output = parts[2].Split(' ')[0];
                bool big = !cooking && parts[3] == "true";
                if (ItemRegistry.QualifyItemId(output.StartsWith('(') ? output : (big ? "(BC)" : "(O)") + output) != id)
                    continue;
                bool knows = cooking ? Game1.player.cookingRecipes.ContainsKey(recipe.Key) : Game1.player.craftingRecipes.ContainsKey(recipe.Key);
                var made = new CraftingRecipe(recipe.Key, cooking);
                string from = List(made.recipeList.Select(part => $"{part.Value} {made.getNameFromIndex(part.Key)}").ToList());
                return $"{(cooking ? "Cook" : "Craft")} it from {from}{(knows ? "" : ". You don't know the recipe yet")}";
            }
        }
        return id switch
        {
            "(O)334" or "(O)335" or "(O)336" or "(O)337" or "(O)338" or "(O)910" => "Smelt it in a furnace",
            _ => "",
        };
    }

    private static string Sold(string id)
    {
        foreach (KeyValuePair<string, string> shop in FarShops)
        {
            if (DataLoader.Shops(Game1.content).TryGetValue(shop.Key, out ShopData? data) && data.Items?.Any(item => item.ItemId is string sold && ItemRegistry.QualifyItemId(sold) == id) == true)
                return shop.Value;
        }
        return "";
    }

    /// <summary>When and where a fish bites. Empty for anything else.</summary>
    private static string Fish(string id)
    {
        if (FishFacts.Parse(DataLoader.Fish(Game1.content).GetValueOrDefault(id)) is not FishFacts fish)
            return "";
        if (fish.ByPot)
            return "Caught in a crab pot";
        // (The island is named only for what bites nowhere else.)
        (List<string> places, HashSet<Season> seasons) = BitesIn(id, island: false);
        if (places.Count == 0)
            (places, seasons) = BitesIn(id, island: true);
        if (id is "158" or "161" or "162")
            places.Add($"The Mines, floor {(id == "158" ? 20 : id == "161" ? 60 : 100)}");
        if (places.Count == 0)
            return "";
        string when = fish.Hours.Count == 0 || fish.Hours[0] is (<= 600, >= 2600) ? "" : $", {string.Join(" and ", fish.Hours.Select(span => $"{OpeningHours.Clock(span.From)} to {OpeningHours.Clock(span.To)}"))}";
        string weather = fish.Weather switch { "rainy" => ", in the rain", "sunny" => ", when it's dry", _ => "" };
        return $"Bites at {List(places.Take(3).Select(Walking.WalkPilot.InASentence).ToList())}{(seasons.Count is > 0 and < 4 ? $", in {Seasons(seasons)}" : "")}{when}{weather}";
    }

    private static (List<string> Places, HashSet<Season> Seasons) BitesIn(string id, bool island)
    {
        var places = new List<string>();
        var seasons = new HashSet<Season>();
        foreach (var location in Game1.locationData)
        {
            if (location.Key.StartsWith("Island", StringComparison.Ordinal) != island || location.Key is "Default" or "BeachNightMarket" or "Temp" or "fishingGame" || location.Key.StartsWith("Farm", StringComparison.Ordinal))
                continue;
            foreach (var spawn in location.Value.Fish ?? new())
            {
                if (spawn.ItemId is null || ItemRegistry.QualifyItemId(spawn.ItemId) != "(O)" + id)
                    continue;
                if (spawn.Season is Season one)
                    seasons.Add(one);
                else if (SeasonsIn(spawn.Condition) is { Count: > 0 } some)
                    seasons.UnionWith(some);
                else
                    seasons.UnionWith(Enum.GetValues<Season>());
                string name = People.Whereabouts.PlaceName(location.Key == "UndergroundMine" ? "Mine" : location.Key);
                if (!places.Contains(name))
                    places.Add(name);
            }
        }
        return (places, seasons);
    }

    /// <summary>The seasons a condition names, if that's what it does ("LOCATION_SEASON Here spring fall").</summary>
    internal static List<Season> SeasonsIn(string? condition)
    {
        var seasons = new List<Season>();
        if (condition is null || !condition.Contains("SEASON", StringComparison.OrdinalIgnoreCase))
            return seasons;
        foreach (string word in condition.Split(' ', ','))
        {
            if (Enum.TryParse(word, ignoreCase: true, out Season season) && !int.TryParse(word, out _))
                seasons.Add(season);
        }
        return seasons;
    }
}
