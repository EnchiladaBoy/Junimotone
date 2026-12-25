using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Junimotone.Core;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.ItemTypeDefinitions;
using StardewValley.Locations;
using StardewValley.Objects;
using StardewValley.Quests;
using StardewValley.SpecialOrders;
using StardewValley.SpecialOrders.Objectives;

namespace Junimotone.Items;

/// <summary>
/// Reads what the player is being asked for: by the quests in the journal, by the special orders the farm
/// has taken on, and by the Community Center's bundles. And makes the same kind of want out of any item the
/// player looks up.
/// </summary>
internal static class WantList
{
    private static readonly string[] Areas = { "Pantry", "Crafts Room", "Fish Tank", "Boiler Room", "Vault", "Bulletin Board" };

    /// <summary>Where each room's note hangs in the Community Center (the game keeps this list to itself).</summary>
    private static readonly Point[] Notes = { new(14, 5), new(14, 23), new(40, 10), new(63, 14), new(55, 6), new(46, 11) };

    /// <summary>Everything the Community Center's bundles ask for now. (<see cref="Quests.QuestBook"/> has what the journal does.)</summary>
    public static List<Want> Read()
    {
        var wants = new List<Want>();
        try
        {
            OfBundles(wants);
        }
        catch (Exception)
        {
            // (Another mod's bundles that don't read like the game's: the rest of the list is still good.)
        }
        return wants;
    }

    /*********
    ** Quests
    *********/
    internal static Want? OfQuest(Quest quest, Farmer player)
    {
        Want? want = null;
        switch (quest)
        {
            case ItemDeliveryQuest delivery:
                want = OfItem(delivery.ItemId.Value, Math.Max(1, delivery.number.Value));
                Give(want, delivery.target.Value);
                if (want is not null)
                {
                    want.OneStack = true;
                    want.Takes = (npc, item) => delivery.OnItemOfferedToNpc(npc, item, probe: true);
                }
                break;

            case ResourceCollectionQuest resource:
                want = OfItem(resource.ItemId.Value, Math.Max(1, resource.number.Value));
                Give(want, resource.target.Value);
                if (want is not null)
                    want.StillToCome = () => resource.number.Value - resource.numberCollected.Value;
                break;

            case FishingQuest fishing:
                want = OfItem(fishing.ItemId.Value, Math.Max(1, fishing.numberToFish.Value));
                Give(want, fishing.target.Value ?? "Willy");
                if (want is not null)
                {
                    want.StillToCome = () => fishing.numberToFish.Value - fishing.numberFished.Value;
                    want.CaughtOnly = true;
                }
                break;

            case LostItemQuest lost:
                want = OfItem(lost.ItemId.Value, 1);
                Give(want, lost.npcName.Value);
                if (want is not null)
                    want.Lost = (lost.locationOfItem.Value, new Point(lost.tileX.Value, lost.tileY.Value));
                break;

            case ItemHarvestQuest harvest:
                want = harvest.ItemId.Value is { Length: > 0 } id && id[0] == '-' && int.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out int category)
                    ? OfCategory(category, harvest.Number.Value)
                    : OfItem(harvest.ItemId.Value, harvest.Number.Value);
                if (want is not null)
                    want.StillToCome = () => harvest.Number.Value;
                break;

            case SlayMonsterQuest slay when slay.monsterName.Value is { Length: > 0 } monster:
                want = OfMonster(new[] { monster }, anySlime: slay.id.Value == "15", slay.numberToKill.Value);
                want.StillToCome = () => slay.numberToKill.Value - slay.numberKilled.Value;
                Give(want, slay.target.Value);
                break;

            case CraftingQuest crafting:
                want = OfItem(crafting.ItemId.Value, 1);
                if (want is not null)
                    want.Hint = "has to be made, on the crafting page";
                break;
        }
        if (want is null)
            return null;
        want.By = AskedBy.Quest;
        want.HandsIn = want.To != HandOver.Nobody;
        want.Key = $"quest {quest.id.Value} {quest.GetType().Name} {want.Ids.FirstOrDefault()}";
        want.For = Line(quest.questTitle);
        want.Stands = () => !quest.completed.Value && !quest.destroy.Value && player.questLog.Contains(quest);
        return want;
    }

    private static void Give(Want? want, string? person)
    {
        if (want is null || string.IsNullOrEmpty(person) || person == "null")
            return;
        want.To = HandOver.Person;
        want.Person = person;
    }

    /*********
    ** Special orders
    *********/
    internal static Want? OfOrder(SpecialOrder order, OrderObjective objective)
    {
        if (objective.IsComplete())
            return null;
        int Left() => objective.GetMaxCount() - objective.GetCount();
        Want? want;
        switch (objective)
        {
            case CollectObjective collect:
                want = OfTags(collect.acceptableContextTagSets, null, Left());
                if (want is null)
                    return null;
                want.StillToCome = Left;
                // Found first and handed in afterwards: it goes where the order's other half says.
                foreach (OrderObjective other in order.objectives)
                {
                    if (other is DonateObjective or ShipObjective && !other.IsComplete())
                        Drop(want, other);
                }
                break;

            case DeliverObjective deliver:
                want = OfTags(deliver.acceptableContextTagSets, null, Left());
                Give(want, deliver.targetName.Value);
                if (want is not null)
                {
                    want.OneStack = true;
                    want.HandsIn = true;
                    want.Takes = (npc, item) => deliver.OnItemDelivered(Game1.player, npc, item, probe: true) > 0;
                }
                break;

            case SlayObjective slay when slay.targetNames.Count > 0:
                want = OfMonster(slay.targetNames.ToList(), anySlime: false, Left());
                want.StillToCome = Left;
                break;

            case DonateObjective donate:
                if (StillCollecting(order))
                    return null;
                want = OfTags(donate.acceptableContextTagSets, donate.IsValidItem, Left());
                if (want is not null)
                {
                    Drop(want, donate);
                    want.HandsIn = want.To != HandOver.Nobody;
                }
                break;

            case ShipObjective ship:
                if (StillCollecting(order) || ship.useShipmentValue.Value)
                    return null;
                // (What's in the bin already counts tonight.)
                int binned = InTheBin(ship);
                if (binned >= Left())
                    return null;
                want = OfTags(ship.acceptableContextTagSets, null, Left() - binned);
                if (want is not null)
                {
                    Drop(want, ship);
                    want.HandsIn = want.To != HandOver.Nobody;
                }
                break;

            case FishObjective fish:
                want = OfTags(fish.acceptableContextTagSets, null, Left());
                if (want is null)
                    return null;
                want.StillToCome = Left;
                want.CaughtOnly = true;
                break;

            default:
                return null;
        }
        if (want is null)
            return null;
        want.By = AskedBy.Order;
        want.Key = $"order {order.questKey.Value} {order.objectives.IndexOf(objective)}";
        want.For = Line(order.GetName());
        // (Found is one half and handed in the other: the want stands while its own half isn't done.)
        want.Stands = () => order.questState.Value == SpecialOrderStatus.InProgress;
        return want;
    }

    /// <summary>How many of what an order wants shipped the player has put in the shipping bin since it was last emptied.</summary>
    internal static int InTheBin(ShipObjective ship)
    {
        if (OfTags(ship.acceptableContextTagSets, null, 1) is not Want want)
            return 0;
        int count = want.CountIn(Game1.getFarm().getShippingBin(Game1.player));
        return count;
    }

    internal static bool StillCollecting(SpecialOrder order)
    {
        foreach (OrderObjective other in order.objectives)
        {
            if (other is CollectObjective && !other.IsComplete())
                return true;
        }
        return false;
    }

    private static void Drop(Want want, OrderObjective objective)
    {
        if (objective is DonateObjective donate && Game1.getLocationFromName(donate.GetDropboxLocationName()) is { } place && BoxIn(place, donate.dropBox.Value) is Point box)
        {
            want.To = HandOver.Box;
            want.Place = place.NameOrUniqueName;
            want.Tile = box;
            want.Box = "the drop box";
        }
        else if (objective is ShipObjective)
        {
            foreach (Building building in Game1.getFarm().buildings)
            {
                if (building is not ShippingBin bin || bin.daysOfConstructionLeft.Value > 0)
                    continue;
                want.To = HandOver.Box;
                want.Place = Game1.getFarm().NameOrUniqueName;
                want.Tile = new Point(bin.tileX.Value, bin.tileY.Value);
                want.Box = "the shipping bin";
                break;
            }
        }
    }

    /// <summary>The tile an order's drop box is on, from the map.</summary>
    private static Point? BoxIn(GameLocation place, string box)
    {
        foreach ((Point at, string[] words) in Walking.PlaceMap.Pressed(place))
        {
            if (words[0] == "DropBox" && words.Length > 1 && words[1] == box)
                return at;
        }
        return null;
    }

    /*********
    ** Bundles
    *********/
    private static void OfBundles(List<Want> wants)
    {
        if (!Game1.MasterPlayer.mailReceived.Contains("canReadJunimoText") || Game1.MasterPlayer.mailReceived.Contains("JojaMember")
            || Game1.getLocationFromName("CommunityCenter") is not CommunityCenter center)
            return;
        foreach (KeyValuePair<string, string> entry in Game1.netWorldState.Value.BundleData)
        {
            string[] key = entry.Key.Split('/');
            if (key.Length < 2 || !int.TryParse(key[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int index))
                continue;
            int area = CommunityCenter.getAreaNumberFromName(key[0]);
            if (area < 0 || area >= Areas.Length || center.areasComplete[area] || !center.shouldNoteAppearInArea(area))
                continue;
            if (BundleNeeds.Parse(entry.Value) is not BundleNeeds bundle || !center.bundles.TryGetValue(index, out bool[] done))
                continue;
            List<BundleItem> missing = bundle.Missing(done, out int open);
            foreach (BundleItem asked in missing)
            {
                if (asked.IsMoney)
                    continue;
                Want? want = OfBundleItem(asked);
                if (want is null)
                    continue;
                BundleItem item = asked;
                want.By = AskedBy.Bundle;
                want.Key = $"bundle {index} {item.Index}";
                want.For = $"{Line(bundle.Name)} Bundle{(missing.Count > open ? $" (any {open} of {missing.Count})" : "")}";
                want.OneStack = true;
                want.To = HandOver.Bundle;
                want.Place = center.NameOrUniqueName;
                want.Tile = Notes[area];
                want.Box = $"the note in the {Areas[area]}";
                want.Stands = () => center.bundles.TryGetValue(index, out bool[] now) && bundle.Missing(now, out _).Exists(left => left.Index == item.Index);
                wants.Add(want);
            }
        }
    }

    private static Want? OfBundleItem(BundleItem item)
    {
        Want? want = item.Category != 0 ? OfCategory(item.Category, item.Count) : OfItem(item.Id, item.Count);
        if (want is null || item.Quality <= 0)
            return want;
        Func<Item, bool> fits = want.Fits;
        want.Quality = item.Quality;
        want.Fits = thing => thing.Quality >= item.Quality && fits(thing);
        return want;
    }

    /*********
    ** What counts
    *********/
    /// <summary>Some of one item.</summary>
    public static Want? OfItem(string? id, int need)
    {
        if (string.IsNullOrEmpty(id) || ItemRegistry.GetData(id) is not { } data)
            return null;
        return new Want
        {
            Title = data.DisplayName,
            Icon = Sample(data.QualifiedItemId),
            Ids = { data.QualifiedItemId },
            Fits = _ => true,
            Need = Math.Max(1, need),
        };
    }

    /// <summary>Some of a monster, by the names the game lets count.</summary>
    private static Want OfMonster(IReadOnlyList<string> names, bool anySlime, int need)
    {
        string title = names[0];
        if (DataLoader.Monsters(Game1.content).TryGetValue(title, out string? data) && ArgUtility.Get(data.Split('/'), 14) is { Length: > 0 } shown)
            title = shown;
        return new Want
        {
            Title = title,
            Need = Math.Max(1, need),
            Prey = met => names.Any(name => MonsterFloors.Counts(met, name, anySlime)),
            Hunting = names.Select(MonsterFloors.Find).FirstOrDefault(place => place is not null),
        };
    }

    /// <summary>What a kind of item is called where the game's own name for the category isn't what a player would say.</summary>
    private static readonly Dictionary<int, string> Kinds = new()
    {
        [StardewValley.Object.FishCategory] = "Any fish",
        [StardewValley.Object.EggCategory] = "Any egg",
        [StardewValley.Object.MilkCategory] = "Any milk",
        [StardewValley.Object.VegetableCategory] = "Any vegetable",
        [StardewValley.Object.FruitsCategory] = "Any fruit",
        [StardewValley.Object.flowersCategory] = "Any flower",
        [StardewValley.Object.GreensCategory] = "Any forage",
        [StardewValley.Object.GemCategory] = "Any gem",
        [StardewValley.Object.mineralsCategory] = "Any mineral",
        [StardewValley.Object.artisanGoodsCategory] = "Any artisan good",
        [StardewValley.Object.metalResources] = "Any metal",
        [StardewValley.Object.SeedsCategory] = "Any seed",
    };

    private static Want? OfCategory(int category, int need)
    {
        List<string> ids = Matching($"category {category}", item => item.Category == category || (category == StardewValley.Object.EggCategory && item.QualifiedItemId == "(O)107"));
        if (ids.Count == 0)
            return null;
        string name = StardewValley.Object.GetCategoryDisplayName(category);
        return new Want
        {
            Title = Kinds.TryGetValue(category, out string? kind) ? kind : name.Length > 0 ? $"Any {name}" : "Something",
            Icon = Sample(ids[0]),
            Ids = new HashSet<string>(ids),
            Fits = _ => true,
            Need = Math.Max(1, need),
        };
    }

    /// <summary>What an order's own tags let in: "a, b" is both, "a/b" either; an item has to pass any one of the sets.</summary>
    private static Want? OfTags(IList<string> sets, Func<Item, bool>? test, int need)
    {
        if (sets.Count == 0)
            return null;
        test ??= item =>
        {
            foreach (string set in sets)
            {
                if (set.Split(',').All(part => ItemContextTagManager.DoAnyTagsMatch(part.Split('/'), item.GetContextTags())))
                    return true;
            }
            return false;
        };
        // Which items could: by the same tags, leaving aside what's only known of one in the hand (its quality, and what it's made of).
        List<string> ids = Matching("tags " + string.Join(";", sets), item => sets.Any(set => set.Split(',').All(part =>
            part.Trim() is var tag && (tag.StartsWith("quality_", StringComparison.Ordinal) || tag.StartsWith("preserve_sheet_index_", StringComparison.Ordinal)
                || ItemContextTagManager.DoAnyTagsMatch(part.Split('/'), item.GetContextTags())))));
        if (ids.Count == 0)
            return null;
        int quality = sets.All(set => set.Contains("quality_gold")) ? 2 : sets.All(set => set.Contains("quality_silver")) ? 1 : sets.All(set => set.Contains("quality_iridium")) ? 4 : 0;
        bool made = sets.All(set => set.Contains("preserve_sheet_index_"));
        return new Want
        {
            Title = ids.Count == 1 ? ItemRegistry.GetDataOrErrorItem(ids[0]).DisplayName + (made ? " (of one kind)" : "") : KindOf(sets, ids),
            Icon = Sample(ids[0]),
            Ids = new HashSet<string>(ids),
            Fits = test,
            Quality = quality,
            Need = Math.Max(1, need),
        };
    }

    private static string KindOf(IList<string> sets, List<string> ids)
    {
        string all = string.Join(",", sets);
        if (all.Contains("egg_item"))
            return "Any egg";
        if (all.Contains("trash_item"))
            return "Any trash";
        if (all.Contains("bone_item"))
            return "Any bone item";
        if (all.Contains("category_vegetable"))
            return "Any vegetable";
        if (all.Contains("category_fish"))
            return "Any fish";
        string first = ItemRegistry.GetDataOrErrorItem(ids[0]).DisplayName;
        return ids.Count == 2 ? $"{first} or {ItemRegistry.GetDataOrErrorItem(ids[1]).DisplayName}" : $"{first} and the like";
    }

    /// <summary>Which of the game's objects pass a test, worked out once and kept (there are hundreds, and each has to be made to be asked).</summary>
    private static List<string> Matching(string key, Func<Item, bool> test)
    {
        if (Matches.TryGetValue(key, out List<string>? ids))
            return ids;
        ids = new List<string>();
        foreach (string id in Game1.objectData.Keys)
        {
            string full = ItemRegistry.type_object + id;
            if (Sample(full) is Item item && test(item))
                ids.Add(full);
        }
        return Matches[key] = ids;
    }

    private static readonly Dictionary<string, List<string>> Matches = new();
    private static readonly Dictionary<string, Item?> Samples = new();

    /// <summary>One of an item, to ask things of and to draw. Not to be given to anyone.</summary>
    public static Item? Sample(string id)
    {
        if (Samples.TryGetValue(id, out Item? item))
            return item;
        try
        {
            item = ItemRegistry.Create(id, allowNull: true);
        }
        catch (Exception)
        {
            item = null;
        }
        return Samples[id] = item;
    }

    /// <summary>Forget what's kept (the game's data may have changed with the save).</summary>
    public static void Reset()
    {
        Matches.Clear();
        Samples.Clear();
        names = null;
    }

    internal static string Line(string? text) => string.IsNullOrWhiteSpace(text) ? "" : text.Replace('\n', ' ').Trim();

    /*********
    ** Looking an item up
    *********/
    private static (List<string> Ids, List<string> Names)? names;

    /// <summary>The items whose names fit what was typed, best first.</summary>
    public static List<string> Search(string typed, int most)
    {
        if (names is not (List<string> ids, List<string> shown))
        {
            ids = new List<string>();
            shown = new List<string>();
            foreach (IItemDataDefinition kind in ItemRegistry.ItemTypes)
            {
                // Things that go in a backpack and lie, grow, sell or are kept somewhere. (Wallpapers, clothes and the like only come from shops.)
                foreach (string id in kind.GetAllIds())
                {
                    ParsedItemData data = kind.GetData(id);
                    if (data is null || data.IsErrorItem || string.IsNullOrWhiteSpace(data.DisplayName) || Unobtainable(kind, id, data))
                        continue;
                    ids.Add(data.QualifiedItemId);
                    shown.Add(data.DisplayName);
                }
            }
            names = (ids, shown);
        }
        // (Several items can have one name: the weeds have nine. One line each will do.)
        var found = new List<string>();
        var seen = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        foreach (int index in NameSearch.Find(typed, shown, int.MaxValue))
        {
            if (!seen.Add(shown[index]))
                continue;
            found.Add(ids[index]);
            if (found.Count >= most)
                break;
        }
        return found;
    }

    /// <summary>Things with a name that nobody can carry: the rocks and twigs that lie about, weeds, artifact spots, quest props.</summary>
    private static bool Unobtainable(IItemDataDefinition kind, string id, ParsedItemData data)
    {
        if (kind.Identifier != ItemRegistry.type_object)
            return false;
        return data.ObjectType is "Litter" or "Quest" or "asdf" || data.Category == StardewValley.Object.litterCategory || (data.InternalName is "Stone" or "Twig" or "Weeds" && id != "390");
    }

    /// <summary>A want for so many more of an item than the farmer has now.</summary>
    public static Want? Of(string id, int more, Farmer player)
    {
        Want? want = OfItem(id, 1);
        if (want is null)
            return null;
        want.By = AskedBy.Player;
        want.Key = $"item {id}";
        want.Need = want.Held(player) + Math.Max(1, more);
        return want;
    }
}
