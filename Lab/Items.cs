using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Newtonsoft.Json;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Locations;
using StardewValley.Menus;
using StardewValley.Objects;
using StardewValley.Quests;
using StardewValley.SpecialOrders;
using StardewValley.TerrainFeatures;

namespace JunimotoneLab;

/// <summary>
/// Item scenarios (<c>"Kind": "item"</c>): set up what's wanted (a quest, an order, a bundle, or an item
/// looked up by name) and where it is, start the mod's errand for it the way the Items tab does, and write
/// down what came of it: what's in the backpack, what's left in the chests, the money, and where the
/// farmer stands.
/// <para><c>Set</c> is a list of things to put in the world first, each a line of words (see <see cref="SetUp"/>).
/// Tiles are given as in the walk scenarios ("Town&lt;BusStop", "Farm", "Beach:30,20"), with an optional
/// step from there ("Farm+4,3").</para>
/// </summary>
internal sealed partial class LabEntry
{
    private bool IsItem => scenario.Kind.Equals("item", StringComparison.OrdinalIgnoreCase);

    private static Type MinePilotType => AccessTools.TypeByName("Junimotone.Mining.MinePilot");
    private static Type ErrandType => AccessTools.TypeByName("Junimotone.Items.ErrandPilot") ?? throw new InvalidOperationException("Junimotone has no errands");
    private static object ErrandNow => AccessTools.Property(ErrandType, "Instance")!.GetValue(null) ?? throw new InvalidOperationException("The errands aren't running");
    private static bool ErrandActive => (bool)AccessTools.Property(ErrandType, "ActiveHere")!.GetValue(null)!;
    private static object ErrandRun
    {
        get
        {
            object runs = AccessTools.Field(ErrandType, "runs")!.GetValue(ErrandNow)!;
            return AccessTools.Property(runs.GetType(), "Value")!.GetValue(runs)!;
        }
    }

    private readonly List<Action> itemUndo = new();
    private readonly List<string> itemLog = new(), itemNotes = new(), itemMenus = new();
    private readonly Dictionary<string, Chest> itemChests = new();
    private object? itemWant;
    private bool itemStarted, itemEverActive;
    private int itemStopTick, itemSettleUntil, itemMoneyBefore, itemAnswerAt, itemClickStep, itemClickNext;
    private string? itemNote;
    private float itemWalked;

    /// <summary>The places it went through, in order.</summary>
    private readonly List<string> itemPlaces = new();
    private Vector2 itemLast;
    private GameLocation? itemLastPlace;
    private string itemOffered = "";

    /// <summary>A place and a tile: any of the walk scenarios' words for one, and a step from there.</summary>
    private (GameLocation Place, Point Tile) At(string spec)
    {
        // "Railroad@58,51" is that very tile.
        if (spec.IndexOf('@') is > 0 and int very)
        {
            int[] on = spec.Substring(very + 1).Split(',').Select(int.Parse).ToArray();
            return (Game1.getLocationFromName(spec.Substring(0, very)), new Point(on[0], on[1]));
        }
        int plus = spec.IndexOf('+');
        (GameLocation place, Point tile) = Where(plus < 0 ? spec : spec.Substring(0, plus), null);
        if (plus >= 0)
        {
            int[] step = spec.Substring(plus + 1).Split(',').Select(int.Parse).ToArray();
            tile = new Point(tile.X + step[0], tile.Y + step[1]);
        }
        return (place, tile);
    }

    private void TravelToItem()
    {
        SkipEveryEvent();
        Game1.player.eventsSeen.Remove("191393");   // (the one that shuts JojaMart for good, and opens Pierre's on Wednesdays)
        foreach (string line in scenario.Set)
        {
            // (Before anything's read: the day decides which map a place has.)
            string[] words = line.Split(' ');
            // (In somebody else's game the day is theirs.)
            if (words[0] == "date" && !Joined)
                SetItemDate(words[1], int.Parse(words[2]), words.Length > 3 ? int.Parse(words[3]) : 1);
        }
        Game1.timeOfDay = scenario.StartTime;
        if (!Joined && Game1.currentLocation is not MineShaft)
            MineShaft.clearActiveMines();
        if (scenario.From.StartsWith("mine:"))
        {
            // (Before the floor's made: what's on it goes by how far down the farmer has been.)
            Game1.enterMine(int.Parse(scenario.From.Substring(5)));
            return;
        }
        (walkFromPlace, walkFromTile) = At(scenario.From);
        if (!ReferenceEquals(Game1.currentLocation, walkFromPlace))
            Game1.warpFarmer(walkFromPlace.NameOrUniqueName, walkFromTile.X, walkFromTile.Y, 2);
        else
            Game1.player.Position = new Vector2(walkFromTile.X * 64f, walkFromTile.Y * 64f);
    }

    private bool ItemInPlace()
    {
        if (scenario.From.StartsWith("mine:"))
            return Game1.currentLocation is MineShaft shaft && shaft.mineLevel == int.Parse(scenario.From.Substring(5)) && Game1.locationRequest is null;
        // (A farmhand's game makes most places afresh when the farmer walks in.)
        if (Joined && Game1.locationRequest is null && Game1.currentLocation?.NameOrUniqueName == walkFromPlace?.NameOrUniqueName)
            walkFromPlace = Game1.currentLocation;
        return WalkInPlace();
    }

    private static void SetItemDate(string season, int day, int year)
    {
        Game1.season = Enum.Parse<Season>(season, ignoreCase: true);
        Game1.dayOfMonth = day;
        Game1.year = year;
        Game1.stats.DaysPlayed = (uint)((year - 1) * 112 + (int)Game1.season * 28 + day);
        Game1.netWorldState.Value.UpdateFromGame1();
        // (The rocks on the mountain, as the game would have them on that day: they never come back by themselves.)
        if (Game1.getLocationFromName("Mountain") is Mountain mountain)
        {
            ((Netcode.NetBool)AccessTools.Field(typeof(Mountain), "landslide").GetValue(mountain)!).Value = Game1.stats.DaysPlayed < 5;
            ((Netcode.NetBool)AccessTools.Field(typeof(Mountain), "railroadAreaBlocked").GetValue(mountain)!).Value = Game1.stats.DaysPlayed < 31;
        }
    }

    private static (string Id, int Count, int Quality) Stack(string text)
    {
        // "(O)24*5" or "(O)24*5@2" for gold.
        string[] at = text.Split('@'), of = at[0].Split('*');
        return (of[0], of.Length > 1 ? int.Parse(of[1]) : 1, at.Length > 1 ? int.Parse(at[1]) : 0);
    }

    private static Item Make(string text)
    {
        (string id, int count, int quality) = Stack(text);
        return ItemRegistry.Create(id, count, quality);
    }

    /// <summary>Do one line of <c>Set</c>.</summary>
    private void SetUp(string line)
    {
        Farmer player = Game1.player;
        string[] words = itemWords = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        switch (words[0])
        {
            case "date":
                break;

            // chest Farm+4,3 [big|junimo|mini] (O)24*5 ...
            case "chest":
            {
                (GameLocation place, Point tile) = At(words[1]);
                var spot = new Vector2(tile.X, tile.Y);
                int first = words.Length > 2 && !words[2].StartsWith('(') ? 3 : 2;
                string id = first == 2 ? "130" : words[2] switch { "big" => "BigChest", "junimo" => "256", "mini" => "216", _ => throw new InvalidOperationException($"No kind of chest called '{words[2]}'") };
                place.objects.Remove(spot);
                place.terrainFeatures.Remove(spot);
                Chest chest = id == "216" ? new Chest("216", spot, 217, 2) { shakeTimer = 0 } : new Chest(playerChest: true, spot, id);
                if (id == "216")
                {
                    chest.fridge.Value = true;
                    chest.playerChest.Value = true;
                }
                place.objects.Add(spot, chest);
                foreach (string stack in words.Skip(first))
                    chest.GetItemsForPlayer().Add(Make(stack));
                itemChests[words[1]] = chest;
                itemUndo.Add(() => place.objects.Remove(spot));
                break;
            }

            // fridge (O)190*3
            case "fridge":
            {
                var house = Utility.getHomeOfFarmer(player);
                if (player.HouseUpgradeLevel == 0)
                {
                    player.HouseUpgradeLevel = 1;
                    house.setMapForUpgradeLevel(1);
                    itemUndo.Add(() =>
                    {
                        player.HouseUpgradeLevel = 0;
                        house.setMapForUpgradeLevel(0);
                    });
                }
                if (house.fridgePosition == Point.Zero)
                    AccessTools.Method(typeof(FarmHouse), "resetLocalState")?.Invoke(house, null);
                // (What stood about in the smaller house stands in doorways of the bigger one.)
                List<Furniture> furniture = house.furniture.ToList();
                house.furniture.Clear();
                itemUndo.Add(() => house.furniture.Set(furniture));
                house.fridge.Value.Items.Clear();
                foreach (string stack in words.Skip(1))
                    house.fridge.Value.Items.Add(Make(stack));
                itemChests["fridge"] = house.fridge.Value;
                itemNotes.Add($"fridge at {house.fridgePosition}");
                itemUndo.Add(() => house.fridge.Value.Items.Clear());
                break;
            }

            // lie Forest<Farm+3,2 (O)18
            case "lie":
            case "cartfront":
            {
                (GameLocation place, Point tile) = words[0] == "lie" ? At(words[1]) : (Game1.RequireLocation<Forest>("Forest"), Game1.RequireLocation<Forest>("Forest").GetTravelingMerchantCartTile() + new Point(4, 2));
                var spot = new Vector2(tile.X, tile.Y);
                var thing = (StardewValley.Object)Make(words[^1]);
                thing.IsSpawnedObject = true;
                thing.CanBeGrabbed = true;
                thing.TileLocation = spot;
                place.objects[spot] = thing;
                place.terrainFeatures.Remove(spot);
                itemUndo.Add(() => place.objects.Remove(spot));
                break;
            }

            // crop Farm+4,3 472 [w,h]      (ripe ones)
            case "crop":
            {
                (GameLocation place, Point tile) = At(words[1]);
                int[] size = words.Length > 3 ? words[3].Split(',').Select(int.Parse).ToArray() : new[] { 1, 1 };
                for (int x = tile.X; x < tile.X + size[0]; x++)
                {
                    for (int y = tile.Y; y < tile.Y + size[1]; y++)
                    {
                        var spot = new Vector2(x, y);
                        place.objects.Remove(spot);
                        var dirt = new HoeDirt(HoeDirt.watered, place);
                        place.terrainFeatures[spot] = dirt;
                        var crop = new Crop(words[2], x, y, place);
                        crop.growCompletely();
                        dirt.crop = crop;
                        itemUndo.Add(() => place.terrainFeatures.Remove(spot));
                    }
                }
                break;
            }

            // machine Farm+4,3 (BC)12 (O)303
            case "machine":
            {
                (GameLocation place, Point tile) = At(words[1]);
                var spot = new Vector2(tile.X, tile.Y);
                var machine = ItemRegistry.Create<StardewValley.Object>(words[2]);
                machine.TileLocation = spot;
                machine.Location = place;
                machine.heldObject.Value = (StardewValley.Object)Make(words[3]);
                machine.readyForHarvest.Value = true;
                machine.MinutesUntilReady = 0;
                place.objects[spot] = machine;
                itemUndo.Add(() => place.objects.Remove(spot));
                break;
            }

            // grabber Farm+4,3 (O)184*3
            case "grabber":
            {
                (GameLocation place, Point tile) = At(words[1]);
                var spot = new Vector2(tile.X, tile.Y);
                var machine = ItemRegistry.Create<StardewValley.Object>("(BC)165");
                machine.TileLocation = spot;
                var inside = new Chest();
                foreach (string stack in words.Skip(2))
                    inside.Items.Add(Make(stack));
                machine.heldObject.Value = inside;
                place.objects[spot] = machine;
                itemChests[words[1]] = inside;
                itemUndo.Add(() => place.objects.Remove(spot));
                break;
            }

            // tree Farm+4,3 628 3     (a fruit tree with so many on it)
            case "tree":
            {
                (GameLocation place, Point tile) = At(words[1]);
                var spot = new Vector2(tile.X, tile.Y);
                var tree = new FruitTree(words[2], FruitTree.treeStage) { Location = place, Tile = spot };
                place.terrainFeatures[spot] = tree;
                for (int i = 0; i < int.Parse(words[3]); i++)
                    tree.fruit.Add(Make(words[4]));
                itemUndo.Add(() => place.terrainFeatures.Remove(spot));
                break;
            }

            // bush Forest<Farm+4,3 2      (a wild bush of that size, with berries on it)
            case "bush":
            {
                (GameLocation place, Point tile) = At(words[1]);
                var bush = new Bush(new Vector2(tile.X, tile.Y), int.Parse(words[2]), place);
                bush.tileSheetOffset.Value = 1;
                bush.townBush.Value = false;
                place.largeTerrainFeatures.Add(bush);
                itemUndo.Add(() => place.largeTerrainFeatures.Remove(bush));
                break;
            }

            // wall Farm+4,3 3     (a ring of fence that many tiles out, no gate)
            case "wall":
            {
                (GameLocation place, Point tile) = At(words[1]);
                int off = int.Parse(words[2]);
                for (int x = tile.X - off; x <= tile.X + off; x++)
                {
                    for (int y = tile.Y - off; y <= tile.Y + off; y++)
                    {
                        if (Math.Max(Math.Abs(x - tile.X), Math.Abs(y - tile.Y)) != off)
                            continue;
                        // ("wall Farm+7,8 1 corners" leaves the corners open)
                        if (words.Contains("corners") && Math.Abs(x - tile.X) == off && Math.Abs(y - tile.Y) == off)
                            continue;
                        var spot = new Vector2(x, y);
                        Build(place, 'f', spot);
                        itemUndo.Add(() => place.objects.Remove(spot));
                    }
                }
                break;
            }

            case "seen":
                player.eventsSeen.Add(words[1]);
                break;

            case "money":
                player.Money = int.Parse(words[1]);
                break;

            case "give":
                foreach (string stack in words.Skip(1))
                    player.addItemToInventory(Make(stack));
                break;

            // Every free slot but so many taken up by something of no use.
            case "full":
            {
                int leave = words.Length > 1 ? int.Parse(words[1]) : 0;
                string[] junk = { "(O)166", "(O)797", "(O)79", "(O)326", "(O)102", "(O)275" };
                for (int i = player.Items.Count - 1, n = 0; i >= 0; i--)
                {
                    if (player.Items[i] is null && n++ >= leave)
                        player.Items[i] = new Furniture("0", Vector2.Zero);
                }
                break;
            }

            // elevator 40      (the deepest floor reached so far)
            case "elevator":
            {
                int was = MineShaft.lowestLevelReached;
                MineShaft.lowestLevelReached = int.Parse(words[1]);
                itemUndo.Add(() => MineShaft.lowestLevelReached = was);
                break;
            }

            case "energy":
                player.Stamina = int.Parse(words[1]);
                break;

            // level fishing 3
            case "level":
            {
                Netcode.NetInt skill = words[1] == "fishing" ? player.fishingLevel : player.combatLevel;
                int was = skill.Value;
                skill.Value = int.Parse(words[2]);
                itemUndo.Add(() => skill.Value = was);
                break;
            }

            case "mail":
                player.mailReceived.Add(words[1]);
                itemUndo.Add(() => player.mailReceived.Remove(words[1]));
                break;

            // sheds 14     (a farm that's been built on: so many sheds, in rows, each with a door to go in and out by)
            case "sheds":
            {
                Farm farm = Game1.getFarm();
                int left = int.Parse(words[1]);
                for (int y = 20; y < 60 && left > 0; y += 6)
                {
                    for (int x = 12; x < 56 && left > 0; x += 9)
                    {
                        var shed = StardewValley.Buildings.Building.CreateInstanceFromId("Shed", new Vector2(x, y));
                        var room = new Rectangle(x - 1, y - 1, shed.tilesWide.Value + 2, shed.tilesHigh.Value + 3);
                        if (Enumerable.Range(room.X, room.Width).Any(i => Enumerable.Range(room.Y, room.Height).Any(j => farm.isWaterTile(i, j) || farm.buildings.Any(other => other.occupiesTile(new Vector2(i, j))))))
                            continue;
                        for (int i = room.X; i < room.Right; i++)
                        {
                            for (int j = room.Y; j < room.Bottom; j++)
                            {
                                farm.objects.Remove(new Vector2(i, j));
                                farm.terrainFeatures.Remove(new Vector2(i, j));
                            }
                        }
                        farm.resourceClumps.RemoveWhere(clump => clump.getBoundingBox().Intersects(new Rectangle(room.X * 64, room.Y * 64, room.Width * 64, room.Height * 64)));
                        shed.daysOfConstructionLeft.Value = 0;
                        farm.buildings.Add(shed);
                        shed.load();
                        itemUndo.Add(() => farm.buildings.Remove(shed));
                        left--;
                    }
                }
                itemNotes.Add($"sheds: {int.Parse(words[1]) - left}");
                break;
            }

            // (The night before a loaded save's day has brought what it brought.)
            case "dry":
                Game1.isRaining = false;
                foreach (GameLocation place in Game1.locations)
                    place.GetWeather().IsRaining = false;
                break;

            case "rain":
                Game1.isRaining = true;
                foreach (GameLocation place in Game1.locations)
                    place.GetWeather().IsRaining = true;
                itemUndo.Add(() =>
                {
                    Game1.isRaining = false;
                    foreach (GameLocation place in Game1.locations)
                        place.GetWeather().IsRaining = false;
                });
                break;

            // npc Robin ScienceHouse:8,18
            case "npc":
            {
                NPC npc = Game1.getCharacterFromName(words[1]);
                (GameLocation place, Point tile) = At(words[2]);
                // (Back to where they were afterwards: left standing there, they'd be in the way of the next one put on that tile.)
                (GameLocation home, Vector2 stood) = (npc.currentLocation, npc.Tile);
                if (home is not null)
                    itemUndo.Add(() => Game1.warpCharacter(npc, home, stood));
                Game1.warpCharacter(npc, place, new Vector2(tile.X, tile.Y));
                npc.controller = null;
                npc.temporaryController = null;
                npc.Halt();
                npc.ignoreScheduleToday = true;
                npc.followSchedule = false;
                npc.IsInvisible = false;
                if (!player.friendshipData.ContainsKey(npc.Name))
                    player.friendshipData.Add(npc.Name, new Friendship());
                break;
            }

            // deliver Jodi (O)190*1 | collect Clint (O)378*20 | fish Willy (O)132*3 | harvest (O)24*2 | lost Robin (O)788 Forest 110 81
            case "deliver":
            {
                (string id, int count, _) = Stack(words[2]);
                AddQuest(new ItemDeliveryQuest { questTitle = "Lab delivery", _questTitle = "Lab delivery", target = { Value = words[1] }, ItemId = { Value = id }, number = { Value = count } });
                break;
            }
            case "collect":
            {
                (string id, int count, _) = Stack(words[2]);
                AddQuest(new ResourceCollectionQuest { questTitle = "Lab collecting", _questTitle = "Lab collecting", target = { Value = words[1] }, ItemId = { Value = id }, number = { Value = count } });
                break;
            }
            case "fish":
            {
                (string id, int count, _) = Stack(words[2]);
                AddQuest(new FishingQuest { questTitle = "Lab fishing", _questTitle = "Lab fishing", target = { Value = words[1] }, ItemId = { Value = id }, numberToFish = { Value = count } });
                break;
            }
            case "harvest":
            {
                (string id, int count, _) = Stack(words[1]);
                AddQuest(new ItemHarvestQuest(id, count) { questTitle = "Lab harvest", _questTitle = "Lab harvest" });
                break;
            }
            case "lost":
                AddQuest(new LostItemQuest(words[1], words[3], words[2], int.Parse(words[4]), int.Parse(words[5])) { questTitle = "Lab lost", _questTitle = "Lab lost" });
                break;

            // quest 101      (one of the game's own)
            case "quest":
                player.addQuest(words[1]);
                itemUndo.Add(() => player.removeQuest(words[1]));
                break;

            // order Willy [found]
            case "order":
            {
                SpecialOrder order = SpecialOrder.GetSpecialOrder(words[1], 1);
                if (words.Length > 2)
                {
                    // Everything's been found already: only the box is left.
                    foreach (StardewValley.SpecialOrders.Objectives.OrderObjective part in order.objectives)
                    {
                        if (part is StardewValley.SpecialOrders.Objectives.CollectObjective)
                            part.currentCount.Value = part.maxCount.Value;
                    }
                }
                // (The game signs a player up a tick later: before that it isn't in the journal.)
                order.participants.TryAdd(player.UniqueMultiplayerID, true);
                player.team.specialOrders.Add(order);
                itemUndo.Add(() => player.team.specialOrders.Remove(order));
                break;
            }

            // bundles [1]      (the notes can be read, and so many bundles are done)
            case "bundles":
            {
                var center = Game1.RequireLocation<CommunityCenter>("CommunityCenter");
                bool could = player.mailReceived.Contains("canReadJunimoText"), door = player.mailReceived.Contains("ccDoorUnlock");
                player.mailReceived.Add("canReadJunimoText");
                player.mailReceived.Add("ccDoorUnlock");
                Game1.MasterPlayer.mailReceived.Add("ccDoorUnlock");
                var before = center.bundles.Pairs.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray());
                foreach (string done in words.Skip(1))
                {
                    int index = int.Parse(done);
                    var slots = center.bundles.FieldDict[index];
                    for (int i = 0; i < slots.Count; i++)
                        slots[i] = true;
                }
                itemUndo.Add(() =>
                {
                    if (!could)
                        player.mailReceived.Remove("canReadJunimoText");
                    if (!door)
                        player.mailReceived.Remove("ccDoorUnlock");
                    foreach (var pair in before)
                        center.bundles.FieldDict[pair.Key].Set(pair.Value);
                });
                break;
            }

            // The cart has come to the forest.
            case "cart":
            {
                var forest = Game1.RequireLocation<Forest>("Forest");
                bool was = forest.travelingMerchantDay;
                forest.travelingMerchantDay = true;
                Point cart = forest.GetTravelingMerchantCartTile();
                forest.travelingMerchantBounds.Clear();
                forest.travelingMerchantBounds.Add(new Rectangle(cart.X * 64, cart.Y * 64, 492, 116));
                forest.travelingMerchantBounds.Add(new Rectangle(cart.X * 64 + 180, cart.Y * 64 + 104, 76, 48));
                forest.travelingMerchantBounds.Add(new Rectangle(cart.X * 64 + 340, cart.Y * 64 + 104, 104, 48));
                itemUndo.Add(() =>
                {
                    forest.travelingMerchantDay = was;
                    if (!was)
                        forest.travelingMerchantBounds.Clear();
                });
                break;
            }

            default:
                if (!(IsForage && SetUpForage(words)) && !((IsQuest || IsMenu) && SetUpQuest(words)))
                    throw new InvalidOperationException($"The lab doesn't know how to set up '{words[0]}'");
                break;
        }
    }

    private string[] itemWords = Array.Empty<string>();

    private void AddQuest(Quest quest)
    {
        quest.accepted.Value = true;
        Dress(quest, itemWords);
        Game1.player.questLog.Add(quest);
        itemUndo.Add(() => Game1.player.questLog.Remove(quest));
    }

    /// <summary>Nothing lies about, hangs on a bush or is left from the case before: only what this one puts there.</summary>
    private static void CleanWorld()
    {
        Utility.ForEachLocation(place =>
        {
            foreach (Vector2 tile in place.objects.Pairs.Where(pair => pair.Value.isSpawnedObject.Value || pair.Value.readyForHarvest.Value).Select(pair => pair.Key).ToList())
                place.objects.Remove(tile);
            foreach (LargeTerrainFeature large in place.largeTerrainFeatures)
            {
                if (large is Bush bush)
                    bush.tileSheetOffset.Value = 0;
            }
            foreach (Vector2 tile in place.terrainFeatures.Pairs.Where(pair => pair.Value is HoeDirt { crop: not null }).Select(pair => pair.Key).ToList())
                place.terrainFeatures.Remove(tile);
            place.debris.RemoveWhere(_ => true);
            return true;
        });
    }

    /// <summary>A world with nothing in it but what the case puts there, and a farmer with the case's backpack, ready where it starts.</summary>
    private void PrepareItem()
    {
        Farmer player = Game1.player;
        var settings = new Dictionary<string, string>(plan.Config);
        foreach (var pair in scenario.Config)
            settings[pair.Key] = pair.Value;
        settings["Test.StockMeadow"] = "false";
        foreach (var pair in settings)
            SetConfig(pair.Key, pair.Value);

        itemNotes.Clear();
        itemLog.Clear();
        itemMenus.Clear();
        itemChests.Clear();
        if (player.UsingTool)
            player.completelyStopAnimatingOrDoingAction();
        if (Game1.activeClickableMenu is not null)
            Game1.exitActiveMenu();
        bool pad = scenario.Pad;
        Game1.options.snappyMenus = Game1.options.gamepadControls = pad;
        player.CanMove = true;
        player.health = player.maxHealth;
        player.Stamina = player.MaxStamina;
        player.questLog.Clear();
        player.team.specialOrders.Clear();
        Game1.player.team.GetOrCreateGlobalInventory("JunimoChests").Clear();
        CleanWorld();
        Point door = Game1.getFarm().GetMainFarmHouseEntry();
        ClearGround(Game1.getFarm(), door.X - 14, door.Y, 32, 20);

        // The backpack: just the tools, and what the case gives.
        player.Items.Clear();
        player.MaxItems = scenario.PackSlots > 0 ? scenario.PackSlots : 36;
        for (int i = 0; i < player.MaxItems; i++)
            player.Items.Add(null);
        foreach (string tool in scenario.Pack.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            player.addItemToInventory(ItemRegistry.Create(tool));
        player.CurrentToolIndex = 0;
        player.Money = 0;
        foreach (string line in scenario.Set)
            SetUp(line);

        if (Game1.currentLocation is MineShaft)
            (walkFromPlace, walkFromTile) = (Game1.currentLocation, player.TilePoint);
        else
            player.Position = new Vector2(walkFromTile.X * 64f, walkFromTile.Y * 64f);
        player.faceDirection(2);
        Game1.timeOfDay = scenario.StartTime;
        Game1.gameTimeInterval = 0;
        itemMoneyBefore = player.Money;
        itemStarted = itemEverActive = false;
        itemSettleUntil = itemStopTick = itemAnswerAt = 0;
        itemNote = null;
        itemWalked = 0f;
        itemPlaces.Clear();
        itemLast = player.Position;
        itemLastPlace = Game1.currentLocation;
        walkKeyUp = 0;
        walkShotAt = 0;
        AccessTools.Property(ErrandType, "Log")!.SetValue(null, scenario.Verbose ? new Action<string>(line => itemLog.Add($"t{Game1.ticks - scenarioStart} {line}")) : null);
        AccessTools.Property(WalkPilotType, "Log")!.SetValue(null, scenario.Verbose ? new Action<string>(line => itemLog.Add($"t{Game1.ticks - scenarioStart}   walk: {line}")) : null);
        AccessTools.Property(MinePilotType, "Log")!.SetValue(null, scenario.Verbose ? new Action<string>(line => itemLog.Add($"t{Game1.ticks - scenarioStart}   mine: {line}")) : null);
        // The same dice for the same case, wherever it sits in a plan.
        int salt = 17;
        foreach (char c in scenario.Name)
            salt = unchecked(salt * 31 + c);
        Game1.random = new Random(scenario.Seed * 104729 + (salt & 0xFFFF));
    }

    private void BeginItem()
    {
        PrepareItem();
        scenarioStart = Game1.ticks;
        phase = Phase.Running;
        if (scenario.Want == "menu")
        {
            LookAtItems();
            return;
        }
        itemWant = FindWant(scenario.Want);
        if (itemWant is null)
        {
            FinishItem("nothing wanted");
            return;
        }
        NoteSources();
        if (scenario.ClickGo)
        {
            itemClickStep = 1;
            itemClickNext = Game1.ticks + 20;
        }
        else
        {
            itemClickStep = 0;
            StartItem();
        }
    }

    /// <summary>Open the Items tab for a picture of it, and time how long that takes.</summary>
    private void LookAtItems()
    {
        savedSpeedForGo = speed;
        savedDrawForGo = drawEvery;
        speed = 1;
        drawEvery = 1;
        Type pages = AccessTools.TypeByName("Junimotone.Menu.Pages"), menuType = AccessTools.TypeByName("Junimotone.Menu.AssistMenu");
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        int tab = (int)AccessTools.Method(pages, "IndexOf")!.Invoke(null, new object[] { "items", false })!;
        Game1.activeClickableMenu = (IClickableMenu)AccessTools.Constructor(menuType, new[] { typeof(bool), typeof(int) })!.Invoke(new object[] { false, tab });
        itemNotes.Add($"the tab opened in {(System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency:0.0} ms");
    }

    /// <summary>The steps of <c>Act</c> for the open tab, "what:arg" one after the other: scroll:n, type:text, open:title (the list of places), shot:name, esc.</summary>
    private void LookOn()
    {
        int tick = Game1.ticks - scenarioStart;
        IClickableMenu? menu = Game1.activeClickableMenu;
        if (tick < 60 || tick % 20 != 0)
            return;
        string[] acts = scenario.Act.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        int at = (tick - 60) / 20;
        if (at >= acts.Length)
        {
            speed = savedSpeedForGo;
            drawEvery = savedDrawForGo;
            FinishItem(null);
            return;
        }
        string[] parts = acts[at].Split(':', 2);
        string arg = parts.Length > 1 ? parts[1] : "";
        Type menuType = AccessTools.TypeByName("Junimotone.Menu.AssistMenu");
        switch (parts[0])
        {
            case "wait":
                break;
            case "scroll":
                for (int i = 0; i < int.Parse(arg); i++)
                    menu?.receiveScrollWheelAction(-1);
                break;
            case "type":
                object box = AccessTools.Field(AccessTools.TypeByName("Junimotone.Menu.ItemsPage"), "Box")?.GetValue(AccessTools.Method(AccessTools.TypeByName("Junimotone.Menu.ItemsPage"), "For")!.Invoke(null, new object?[] { menu })) ?? throw new InvalidOperationException("There's no box to type in");
                ((TextBox)box).Text = arg;
                break;
            case "open":
                if (menu is null || RowSpot(menuType, menu, "ItemRow", "GetBounds", arg) is not Point button)
                    itemNotes.Add($"no line for {arg} on screen");
                else
                    menu.receiveLeftClick(button.X - 200, button.Y);
                break;
            case "shot":
                TakePicture(arg);
                break;
            case "note":
                itemNotes.Add($"menu: {menu?.GetType().Name ?? "none"}");
                if (menu?.GetType() == menuType)
                {
                    foreach (object row in (IEnumerable)AccessTools.Property(menuType, "Rows")!.GetValue(menu)!)
                        itemNotes.Add($"row {row.GetType().Name}: {(string)Read(row, "Label")!}{(row.GetType().Name == "ItemRow" ? $" | {AccessTools.Property(row.GetType(), "Where")?.GetValue(row) ?? AccessTools.Field(row.GetType(), "Where")?.GetValue(row)} | {AccessTools.Property(row.GetType(), "State")?.GetValue(row) ?? AccessTools.Field(row.GetType(), "State")?.GetValue(row)}" : "")}");
                }
                break;
            case "esc":
                menu?.receiveKeyPress(Keys.Escape);
                break;
            case "leave":
                Game1.activeClickableMenu?.exitThisMenu();
                break;
            default:
                throw new InvalidOperationException($"The lab doesn't know how to '{parts[0]}' in the menu");
        }
    }

    /// <summary>What to start: "quest", "order" or "bundle" for the first of its kind (or ":text" with that in its title), or "(O)24*5" for a looked-up item.</summary>
    private object? FindWant(string spec)
    {
        Type list = AccessTools.TypeByName("Junimotone.Items.WantList");
        if (spec == "cart")
        {
            // Whatever it has for money that no other shop does, and that isn't lying about. (It's something else in every game.)
            Dictionary<string, StardewValley.GameData.Shops.ShopData> shops = DataLoader.Shops(Game1.content);
            foreach (var entry in StardewValley.Internal.ShopBuilder.GetShopStock("Traveler"))
            {
                if (entry.Value.TradeItem is null && entry.Key is StardewValley.Object { IsRecipe: false } thing && !thing.bigCraftable.Value
                    && !shops.Any(shop => shop.Key != "Traveler" && shop.Value.Items?.Any(ware => ware.ItemId == thing.QualifiedItemId || ware.ItemId == thing.ItemId) == true)
                    && !thing.HasContextTag("season_spring") && !thing.HasContextTag("forage_item"))
                {
                    spec = $"{thing.QualifiedItemId}*1";
                    break;
                }
                spec = entry.Key is Item any ? $"{any.QualifiedItemId}*1" : spec;
            }
            itemNotes.Add($"from the cart: {spec}");
        }
        if (spec.StartsWith('('))
        {
            (string id, int count, _) = Stack(spec);
            return AccessTools.Method(list, "Of")!.Invoke(null, new object[] { id, count, Game1.player });
        }
        string[] parts = spec.Split(':', 2);
        object? first = null;
        // What the journal asks for, and then what the bundles do.
        var wants = new List<object>();
        foreach (object job in (IEnumerable)AccessTools.Method(AccessTools.TypeByName("Junimotone.Quests.QuestBook"), "Read")!.Invoke(null, new object[] { Game1.player })!)
        {
            if (AccessTools.Field(job.GetType(), "Want")!.GetValue(job) is { } asked && ((string)AccessTools.Field(asked.GetType(), "Title")!.GetValue(asked)!).Length > 0)
                wants.Add(asked);
        }
        wants.AddRange(((IEnumerable)AccessTools.Method(list, "Read")!.Invoke(null, null)!).Cast<object>());
        foreach (object want in wants)
        {
            string by = AccessTools.Field(want.GetType(), "By")!.GetValue(want)!.ToString()!.ToLowerInvariant();
            string about = $"{AccessTools.Field(want.GetType(), "Title")!.GetValue(want)} {AccessTools.Field(want.GetType(), "For")!.GetValue(want)}";
            itemNotes.Add($"asked for: {by}: {about} x{AccessTools.Field(want.GetType(), "Need")!.GetValue(want)}");
            if (first is null && by == parts[0] && (parts.Length == 1 || about.Contains(parts[1], StringComparison.OrdinalIgnoreCase)))
                first = want;
        }
        return first;
    }

    /// <summary>Call it with as many of the arguments as it takes: older builds of the mod, run here to compare, take fewer.</summary>
    private static object Fitting(MethodBase method, object? one, object? two = null, object? three = null, object? finder = null)
    {
        object?[] given = new[] { one, two, three }.Take(method.GetParameters().Length).ToArray();
        return (method is ConstructorInfo made ? made.Invoke(given) : method.Invoke(finder, given))!;
    }

    /// <summary>Write down every source the mod finds for it, best first.</summary>
    private void NoteSources()
    {
        Type finderType = AccessTools.TypeByName("Junimotone.Items.Finder");
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        object finder = Fitting(finderType.GetConstructors()[0], Game1.player, true, null);
        double made = (System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        var lines = new List<string>();
        itemOffered = "";
        foreach (object source in (IEnumerable)Fitting(AccessTools.Method(finderType, "For")!, itemWant, true, finder: finder))
        {
            string label = (string)AccessTools.Field(source.GetType(), "Label")!.GetValue(source)!, problem = (string)AccessTools.Field(source.GetType(), "Problem")!.GetValue(source)!;
            lines.Add(problem.Length > 0 ? $"{label} [{problem}]" : label);
            if (scenario.Pick.Length > 0 && itemOffered.Length == 0 && label.Contains(scenario.Pick, StringComparison.OrdinalIgnoreCase))
                itemOffered = (string)AccessTools.Property(source.GetType(), "Key")!.GetValue(source)!;
        }
        double all = (System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        itemSources = lines;
        itemHint = (string)AccessTools.Method(AccessTools.TypeByName("Junimotone.Items.Hints"), "For")!.Invoke(null, new[] { itemWant })!;
        itemNotes.Add($"looked round in {made:0.0} ms, sources in {all - made:0.0} ms");
    }

    private List<string> itemSources = new();
    private string itemHint = "";

    private void StartItem()
    {
        itemStarted = true;
        if (scenario.Pick.Length > 0 && itemOffered.Length == 0)
        {
            FinishItem("no such source");
            return;
        }
        bool started = (bool)AccessTools.Method(ErrandType, "Start")!.Invoke(ErrandNow, new[] { itemWant, itemOffered.Length > 0 ? itemOffered : null })!;
        if (!started)
        {
            // (A moment, for the farmer to have landed on their feet after the last case.)
            itemNote = "didn't start";
            itemStopTick = 0;
            itemSettleUntil = Game1.ticks + 20;
        }
    }

    private static bool ErrandAsking => (bool)AccessTools.Field(ErrandRun.GetType(), "Asking")!.GetValue(ErrandRun)!;

    private void RunItem()
    {
        Farmer player = Game1.player;
        if (itemSettleUntil != 0)
        {
            // (An empty line takes a moment to come in, and a fish that's just been hooked is landed first.)
            bool fish = Game1.activeClickableMenu is BobberBar || (player.CurrentTool is StardewValley.Tools.FishingRod rod && (rod.hit || rod.isReeling || rod.pullingOutOfWater || rod.fishCaught));
            // (Nor in the middle of a mouthful, or of a doorway.)
            bool between = Game1.locationRequest is not null || Game1.fadeToBlack || Game1.globalFade;
            if (Game1.ticks >= itemSettleUntil && ((!player.UsingTool && !player.isEating && !between) || Game1.ticks >= itemSettleUntil + (fish ? 1800 : 160)))
                FinishItem(null);
            return;
        }
        if (!scenario.Clock)
        {
            Game1.gameTimeInterval = 0;
            Game1.timeOfDay = scenario.StartTime;
        }
        if (Game1.currentLocation is { } passing && (itemPlaces.Count == 0 || itemPlaces[^1] != passing.NameOrUniqueName))
            itemPlaces.Add(passing.NameOrUniqueName);
        if (ReferenceEquals(Game1.currentLocation, itemLastPlace))
            itemWalked += Vector2.Distance(player.Position, itemLast) / 64f;
        itemLast = player.Position;
        itemLastPlace = Game1.currentLocation;
        string menu = Game1.activeClickableMenu?.GetType().Name ?? "";
        if (menu.Length > 0 && (itemMenus.Count == 0 || itemMenus[^1] != menu))
            itemMenus.Add(menu);
        else if (menu.Length == 0 && itemMenus.Count > 0 && itemMenus[^1] != "-")
            itemMenus.Add("-");

        if (walkShotAt != 0 && Game1.ticks >= walkShotAt)
        {
            TakePicture(walkShotName);
            drawEvery = walkShotDraw;
            walkShotAt = 0;
        }
        if (walkKeyUp != 0 && Game1.ticks >= walkKeyUp)
        {
            Tool($"keyup {walkKey}");
            walkKeyUp = 0;
        }
        if (scenario.Want == "menu")
        {
            LookOn();
            return;
        }
        if (itemClickStep != 0)
        {
            ClickItem();
            return;
        }

        // The question about buying.
        if (ErrandAsking && Game1.activeClickableMenu is DialogueBox { isQuestion: true, transitioning: false } ask)
        {
            if (itemAnswerAt == 0)
                itemAnswerAt = Game1.ticks + 30;
            else if (Game1.ticks >= itemAnswerAt)
            {
                // (The first click may only bring up the rest of the text.)
                itemAnswerAt = Game1.ticks + 12;
                itemNotes.Add($"answers: {string.Join(" / ", ask.responses.Select(response => response.responseText))}");
                switch (scenario.Buy)
                {
                    case "yes":
                        ask.receiveKeyPress(Keys.Y);
                        break;
                    case "esc":
                        ask.receiveKeyPress(Keys.Escape);
                        break;
                    default:
                        ask.selectedResponse = 1;
                        ask.receiveLeftClick(0, 0);
                        break;
                }
            }
        }

        if (scenario.RouteOnly && itemStarted && WalkActive && AccessTools.Property(WalkPilotType, "LastWay")!.GetValue(WalkPilotNow) is { } way)
        {
            AccessTools.Method(ErrandType, "Stop")!.Invoke(ErrandNow, new object[] { "Errand stopped", true });
            itemStopTick = Game1.ticks - scenarioStart;
            FinishItem($"sets off: {way}");
            return;
        }

        int tick = Game1.ticks - scenarioStart;
        foreach (string act in scenario.Act.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] parts = act.Split('@', 2);
            string[] when = parts[1].Split(':', 2);
            string arg = when.Length > 1 ? when[1] : "";
            // "menu@chest": the moment a chest (or a shop) is open; otherwise a tick.
            int length = parts[0] == "steer" && arg.Length > 0 ? int.Parse(arg) : 1;
            if (!int.TryParse(when[0], out int at))
            {
                if (!itemMoments.TryGetValue(act, out at))
                {
                    bool now = when[0] switch
                    {
                        "chest" => Game1.activeClickableMenu is ItemGrabMenu,
                        "shop" => Game1.activeClickableMenu is ShopMenu,
                        "mine" => Game1.currentLocation is MineShaft,
                        "fishing" => player.CurrentTool is StardewValley.Tools.FishingRod { isFishing: true },
                        "eating" => player.isEating,
                        _ => throw new InvalidOperationException($"The lab doesn't know the moment '{when[0]}'"),
                    };
                    if (!now)
                        continue;
                    // (A moment later: whoever closes a chest has seen it open.)
                    itemMoments[act] = at = tick + 8;
                }
            }
            if (tick < at || tick >= at + length)
                continue;
            switch (parts[0])
            {
                case "steer":
                    SetItemSteering();
                    break;
                case "menu":
                    Game1.activeClickableMenu = new GameMenu();
                    break;
                case "close":
                    Game1.exitActiveMenu();
                    break;
                case "hurt":
                    player.health -= 5;
                    break;
                case "esc":
                    typeof(Game1).GetField("inputSimulator", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(null, null);
                    break;
                case "event":
                    Game1.eventUp = true;
                    break;
                case "take":
                    // Somebody else empties every chest.
                    foreach (Chest chest in itemChests.Values)
                        chest.GetItemsForPlayer().Clear();
                    break;
                case "set":
                    SetUp(arg);
                    break;
                case "clean":
                    CleanWorld();
                    break;
                case "done":
                    player.questLog.Clear();
                    break;
                case "money":
                    player.Money = int.Parse(arg);
                    break;
                case "time":
                    scenario.StartTime = int.Parse(arg);
                    break;
                case "shot":
                    walkShotDraw = drawEvery;
                    drawEvery = 1;
                    walkShotName = arg;
                    walkShotAt = Game1.ticks + 6;
                    break;
                case "key":
                    FocusWindow();
                    Tool($"keyup {arg}");
                    Tool($"keydown {arg}");
                    walkKey = arg;
                    walkKeyUp = Game1.ticks + 6 * Math.Max(1, speed);
                    break;
                default:
                    throw new InvalidOperationException($"The lab doesn't know how to '{parts[0]}'");
            }
        }
        if (Game1.eventUp && Game1.CurrentEvent is null && !scenario.Act.Split(';').Any(a => a.Trim().StartsWith("event@") && a.Trim() == $"event@{tick}"))
            Game1.eventUp = false;

        if (ErrandActive)
            itemEverActive = true;
        else if (itemStarted && !ErrandAsking)
        {
            itemStopTick = tick;
            itemSettleUntil = Game1.ticks + 20;
            return;
        }
        if (tick >= scenario.Ticks)
        {
            itemNote = "time limit";
            itemStopTick = tick;
            AccessTools.Method(ErrandType, "Stop")!.Invoke(ErrandNow, new object[] { "Errand stopped: lab", false });
            itemSettleUntil = Game1.ticks + 20;
        }
    }

    private readonly Dictionary<string, int> itemMoments = new();

    private static void SetItemSteering()
    {
        foreach (object run in new[] { ErrandRun, RunOf(WalkPilotType, WalkPilotNow) })
        {
            object input = AccessTools.Field(run.GetType(), "Input")!.GetValue(run)!;
            AccessTools.Field(input.GetType(), "PlayerSteering")!.SetValue(input, true);
        }
    }

    /// <summary>
    /// The whole way with the real keyboard and pointer: open the Items tab with its key, type the item's
    /// name into the box if it's one to look up, and click its Get it button.
    /// </summary>
    private void ClickItem()
    {
        if (Game1.ticks < itemClickNext)
            return;
        itemClickNext = Game1.ticks + 12;
        Type menuType = AccessTools.TypeByName("Junimotone.Menu.AssistMenu");
        object? menu = AccessTools.Property(menuType, "Current")!.GetValue(null);
        switch (itemClickStep++)
        {
            case 1:
                savedSpeedForGo = speed;
                savedDrawForGo = drawEvery;
                speed = 1;
                drawEvery = 1;
                FocusWindow();
                itemClickNext = Game1.ticks + 40;
                break;
            case 2:
                Tool("keydown F4");
                break;
            case 3:
                Tool("keyup F4");
                itemClickNext = Game1.ticks + 40;
                break;
            case 4:
                if (menu is null)
                {
                    EndClickItem("the key didn't open the Items tab");
                    return;
                }
                if (scenario.Type.Length == 0)
                {
                    itemClickStep = 9;
                    return;
                }
                if (RowSpot(menuType, menu, "SearchRow", "BoxBounds", null) is not Point box)
                {
                    EndClickItem("there's no box to type in");
                    return;
                }
                MoveToUi(box.X, box.Y);
                break;
            case 5:
                Tool("mousedown 1");
                break;
            case 6:
                Tool("mouseup 1");
                break;
            case 7:
                Tool($"type --delay 60 {scenario.Type}");
                itemClickNext = Game1.ticks + 60;
                break;
            case 8:
                TakePicture("items-typed");
                break;
            case 9:
                string title = (string)AccessTools.Field(itemWant!.GetType(), "Title")!.GetValue(itemWant)!;
                if (menu is null || RowSpot(menuType, menu, "ItemRow", "GetBounds", title) is not Point button)
                {
                    EndClickItem(menu is null ? "typing closed the menu" : $"no line for {title} on screen");
                    return;
                }
                MoveToUi(button.X, button.Y);
                break;
            case 10:
                TakePicture("items-get");
                Tool("mousedown 1");
                break;
            case 11:
                Tool("mouseup 1");
                itemClickNext = Game1.ticks + 20;
                break;
            default:
                itemClickStep = 0;
                speed = savedSpeedForGo;
                drawEvery = savedDrawForGo;
                itemStarted = true;
                scenarioStart = Game1.ticks;
                if (!ErrandActive && !ErrandAsking)
                    FinishItem("the click didn't start it");
                break;
        }
    }

    private void EndClickItem(string why)
    {
        itemClickStep = 0;
        speed = savedSpeedForGo;
        drawEvery = savedDrawForGo;
        TakePicture("items-lost");
        FinishItem(why);
    }

    /// <summary>The middle of a button in a row of them, by what's on it.</summary>
    private static Point? ButtonSpot(Type menuType, object menu, string label)
    {
        foreach (object row in (IEnumerable)AccessTools.Property(menuType, "Rows")!.GetValue(menu)!)
        {
            if (row.GetType().Name != "ButtonsRow" || (Rectangle?)AccessTools.Method(menuType, "SlotOf")!.Invoke(menu, new[] { row }) is not Rectangle slot)
                continue;
            int at = ((IEnumerable)AccessTools.Field(row.GetType(), "buttons")!.GetValue(row)!).Cast<object>().ToList().FindIndex(button => (string)((System.Runtime.CompilerServices.ITuple)button)[0]! == label);
            if (at >= 0)
            {
                Rectangle part = ((IReadOnlyList<Rectangle>)AccessTools.Property(row.GetType(), "Spots")!.GetValue(row)!)[at];
                return new Point(slot.X + part.Center.X, slot.Y + part.Center.Y);
            }
        }
        return null;
    }

    /// <summary>The middle of a button on a line of the menu, or null if that line isn't on screen.</summary>
    private static Point? RowSpot(Type menuType, object menu, string kind, string bounds, string? title)
    {
        foreach (object row in (IEnumerable)AccessTools.Property(menuType, "Rows")!.GetValue(menu)!)
        {
            if (row.GetType().Name != kind || (title is not null && (string)Read(row, "Label")! != title))
                continue;
            if ((Rectangle?)AccessTools.Method(menuType, "SlotOf")!.Invoke(menu, new[] { row }) is not Rectangle slot)
                return null;
            var part = (Rectangle)AccessTools.Property(row.GetType(), bounds)!.GetValue(row)!;
            return new Point(slot.X + part.Center.X, slot.Y + part.Center.Y);
        }
        return null;
    }

    private void FinishItem(string? note)
    {
        Farmer player = Game1.player;
        itemSettleUntil = 0;
        itemClickStep = 0;
        itemMoments.Clear();
        note ??= itemNote;
        if (walkKeyUp != 0)
        {
            Tool($"keyup {walkKey}");
            walkKeyUp = 0;
        }
        AccessTools.Property(ErrandType, "Log")!.SetValue(null, null);
        AccessTools.Property(WalkPilotType, "Log")!.SetValue(null, null);
        AccessTools.Property(MinePilotType, "Log")!.SetValue(null, null);
        object tally = AccessTools.Property(ErrandType, "Report")!.GetValue(ErrandNow)!;
        var said = new Dictionary<string, object?>();
        foreach (FieldInfo field in tally.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
            said[field.Name] = field.GetValue(tally);

        string? person = itemWant is null ? null : (string?)AccessTools.Field(itemWant.GetType(), "Person")!.GetValue(itemWant);
        NPC? npc = person is null ? null : Game1.currentLocation.characters.FirstOrDefault(c => c.Name == person);
        Point at = player.TilePoint;
        var wantTile = itemWant is null ? Point.Zero : (Point)AccessTools.Field(itemWant.GetType(), "Tile")!.GetValue(itemWant)!;
        string wantPlace = itemWant is null ? "" : (string)AccessTools.Field(itemWant.GetType(), "Place")!.GetValue(itemWant)!;
        var pack = new Dictionary<string, int>();
        foreach (Item? item in player.Items)
        {
            if (item is not null and not StardewValley.Tool and not Furniture)
                pack[$"{item.QualifiedItemId}{(item.Quality > 0 ? $"@{item.Quality}" : "")}"] = pack.GetValueOrDefault($"{item.QualifiedItemId}{(item.Quality > 0 ? $"@{item.Quality}" : "")}") + item.Stack;
        }
        var result = new Dictionary<string, object?>
        {
            ["name"] = scenario.Name,
            ["kind"] = "item",
            ["ticks"] = itemStopTick,
            ["note"] = note,
            ["how"] = said["How"]!.ToString(),
            ["ended"] = said["Ended"],
            ["asked"] = said["Asked"],
            ["used"] = said["Used"],
            ["got"] = said["Got"],
            ["spent"] = itemMoneyBefore - player.Money,
            ["walks"] = said["Walks"],
            ["clicks"] = said["Clicks"],
            ["sources"] = itemSources.ToList(),
            ["hint"] = itemHint,
            ["pack"] = pack,
            ["held"] = player.CurrentItem is Item held ? $"{held.QualifiedItemId}*{held.Stack}" : "",
            ["slot"] = player.CurrentToolIndex,
            ["chests"] = itemChests.ToDictionary(pair => pair.Key, pair => pair.Value.GetItemsForPlayer().Where(item => item is not null).GroupBy(item => item.QualifiedItemId).ToDictionary(group => group.Key, group => group.Sum(item => item.Stack))),
            ["from"] = $"{walkFromPlace?.NameOrUniqueName}:{walkFromTile.X},{walkFromTile.Y}",
            ["end"] = $"{Game1.currentLocation?.NameOrUniqueName}:{at.X},{at.Y}",
            ["endPlace"] = Game1.currentLocation?.NameOrUniqueName ?? "",
            ["facing"] = player.FacingDirection,
            ["person"] = npc is null ? -1 : Math.Max(Math.Abs(npc.TilePoint.X - at.X), Math.Abs(npc.TilePoint.Y - at.Y)),
            ["box"] = wantPlace.Length > 0 && Game1.currentLocation?.NameOrUniqueName == wantPlace ? Math.Abs(wantTile.X - at.X) + Math.Abs(wantTile.Y - at.Y) : -1,
            ["menus"] = itemMenus.ToList(),
            ["open"] = Game1.activeClickableMenu?.GetType().Name ?? "",
            ["hud"] = Game1.hudMessages.Count > 0 ? Game1.hudMessages[^1].message : "",
            ["walked"] = Math.Round(itemWalked, 1),
            ["places"] = itemPlaces.ToList(),
            ["health"] = player.health,
            ["time"] = Game1.timeOfDay,
            ["quests"] = player.questLog.Count,
            ["errandFishing"] = (bool)AccessTools.Property(AccessTools.TypeByName("Junimotone.ModConfig"), "ErrandFishing")!.GetValue(null)!,
            ["lineOut"] = player.UsingTool,
            ["energy"] = player.Stamina,
            ["notes"] = itemNotes.ToList(),
            ["bars"] = Bars.Report(),
            ["farmhand"] = !Game1.IsMasterGame,
            ["mining"] = (bool)AccessTools.Property(MinePilotType, "ActiveHere")!.GetValue(null)!,
            ["farming"] = FarmActive,
            ["canMove"] = player.CanMove || HomeStage == "Going",
        };
        if (plan.Out.Length > 0)
            File.AppendAllText(plan.Out, JsonConvert.SerializeObject(result) + "\n");
        if (plan.Trace.Length > 0 && itemLog.Count > 0)
            File.AppendAllText(plan.Trace, $"===== {scenario.Name} =====\n" + string.Join("\n", itemLog) + "\n");
        itemLog.Clear();
        Monitor.Log($"Lab [{scenarioIndex + 1}/{plan.Scenarios.Count}] {scenario.Name}: {result["how"]}: {result["ended"]} ({itemStopTick} ticks, {result["end"]}).", LogLevel.Info);

        // (With the walk as well: left going, it's through the farmhouse door just as the next case is on its way to where it takes place.)
        AccessTools.Method(HomePilotType, "Reset")!.Invoke(HomePilotNow, null);
        AccessTools.Method(WalkPilotType, "Reset")!.Invoke(WalkPilotNow, null);
        if (Game1.activeClickableMenu is not null)
            Game1.exitActiveMenu();
        Game1.eventUp = false;
        foreach (Action undo in Enumerable.Reverse(itemUndo))
            undo();
        itemUndo.Clear();
        Game1.hudMessages.Clear();
        player.health = player.maxHealth;
        phase = Phase.Between;
        waitUntil = Game1.ticks + 30;
    }
}
