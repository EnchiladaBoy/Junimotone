using System;
using System.Collections.Generic;
using System.Linq;
using Junimotone.Core;
using Junimotone.Menu;
using Junimotone.Mining;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.GameData.Crops;
using StardewValley.Inventories;
using StardewValley.Menus;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;

namespace Junimotone.Farming;

/// <summary>
/// The part of the farm chores that fetches what the work is short of out of the player's own chests.
/// Before the first trip it looks at what the work could use that the backpack hasn't got (a tool, seeds
/// for soil that would stay empty, fertilizer for what will be planted, sprinklers and scarecrows there's a
/// place for) and whether a chest here has it.
/// If one does, it asks (<see cref="FetchMenu"/>); nothing is taken without a yes. Then it walks to the
/// chest, opens it with the action button, and clicks the items in the chest's own menu, a stack with the
/// left button or one at a time with the right, as a player would.
/// </summary>
internal sealed partial class FarmPilot
{
    /// <summary>How long after pressing the action button a chest may take to open (ticks): the lid, and in co-op the lock.</summary>
    private const int ChestWait = 240;

    /// <summary>An open chest is looked at for this long before anything is clicked in it (ticks).</summary>
    private const int ChestLook = 12;

    /// <summary>With this many of a thing still to take one at a time, it clicks every tick and not every other.</summary>
    private const int ManyClicks = 40;

    /// <summary>One thing being fetched.</summary>
    private sealed class FetchItem
    {
        public string Id = "", Name = "";
        public FetchKind Kind;
        public int Left, Taken, Misses;
    }

    /// <summary>A round of the chests.</summary>
    private sealed class Errand
    {
        public readonly List<FetchItem> Items = new();

        /// <summary>Chests that couldn't be got to, or didn't open.</summary>
        public readonly HashSet<Point> Skip = new();
        public readonly HashSet<Point> Visited = new();

        /// <summary>The chest it's going to (or has open).</summary>
        public Chest? Chest;
        public Point At, Stand;

        /// <summary>When the action button was pressed on it (0 = not yet).</summary>
        public int PressedAt;

        /// <summary>Its menu has been seen.</summary>
        public bool Opened;
        public int NextClick;
    }

    private readonly record struct ChestHere(Chest Chest, Point Tile, Point Stand, float Walk);

    /*********
    ** What's needed, and who has it
    *********/
    /// <summary>The chests here that can be walked up to over open ground: the player's own, not fridges, shipping bins or presents.</summary>
    private static List<ChestHere> ChestsHere(Run run, GameLocation place)
    {
        var found = new List<ChestHere>();
        foreach (KeyValuePair<Vector2, StardewValley.Object> pair in place.objects.Pairs)
        {
            if (pair.Value is not Chest { playerChest.Value: true } chest || chest.giftbox.Value || chest.fridge.Value)
                continue;
            if (chest.SpecialChestType is not (Chest.SpecialChestTypes.None or Chest.SpecialChestTypes.BigChest or Chest.SpecialChestTypes.JunimoChest))
                continue;
            var tile = new Point((int)pair.Key.X, (int)pair.Key.Y);
            if (!run.Route.BestSide(tile.X, tile.Y, straightOnly: false, out int x, out int y) || !run.Scanner.Grid.IsOpen(x, y) || run.Route.ClearedOnTheWay(x, y) > 0)
                continue;
            float walk = run.Route.CostTo(x, y);
            var here = new ChestHere(chest, tile, new Point(x, y), walk);
            // (Junimo chests all open onto the same things: the nearest one will do.)
            int twin = found.FindIndex(other => ReferenceEquals(other.Chest.GetItemsForPlayer(), chest.GetItemsForPlayer()));
            if (twin < 0)
                found.Add(here);
            else if (walk < found[twin].Walk)
                found[twin] = here;
        }
        return found;
    }

    /// <summary>The best tool of a kind in the chests.</summary>
    private static Tool? ToolIn(List<ChestHere> chests, FarmTool kind)
    {
        Tool? best = null;
        foreach (ChestHere here in chests)
        {
            foreach (Item? item in here.Chest.GetItemsForPlayer())
            {
                if (item is Tool tool && FarmScanner.Is(tool, kind) && (best is null || tool.UpgradeLevel > best.UpgradeLevel))
                    best = tool;
            }
        }
        return best;
    }

    /// <summary>Work out what the chests have that this run is short of.</summary>
    /// <param name="show">An item to draw for each line.</param>
    private FetchList WhatToFetch(Run run, GameLocation place, Farmer player, FarmingSettings settings, IReadOnlyList<TileRect> fields, List<ChestHere> chests, Dictionary<string, Item> show)
    {
        FarmScanner scan = run.Scanner;
        bool clearing = run.ClearOnly is not null;
        var list = new FetchList { FreeSlots = player.freeSpotsInInventory() };

        // Tools: only for work that's there to do, and only one that's up to it.
        var tools = new Dictionary<FarmTool, Tool>();
        bool Offers(FarmTool kind, int level) => ToolIn(chests, kind) is { } tool && tool.UpgradeLevel >= level;
        bool Has(FarmTool kind) => ToolOf(player, kind) is not null || tools.ContainsKey(kind);
        void Need(FarmTool kind)
        {
            if (!tools.ContainsKey(kind) && ToolIn(chests, kind) is { } tool)
                tools[kind] = tool;
        }
        bool CanBreak(Obstacle obstacle) =>
            Breaker(player, obstacle) is not null || (tools.TryGetValue(obstacle.Tool, out Tool? tool) && tool.UpgradeLevel >= obstacle.NeedLevel);

        // Clearing. A field is cleared whole or not at all, so there's no use in a tool that only gets half of it done.
        var open = new List<TileRect>();
        foreach (TileRect area in clearing ? run.ClearArea : settings.Clear ? fields : Array.Empty<TileRect>())
        {
            var short_ = new HashSet<FarmTool>();
            bool all = true;
            foreach (Obstacle obstacle in scan.Obstacles.Values)
            {
                if (!obstacle.Overlaps(area) || Breaker(player, obstacle) is not null)
                    continue;
                if (Offers(obstacle.Tool, obstacle.NeedLevel))
                    short_.Add(obstacle.Tool);
                else
                    all = false;
            }
            if (!all && !clearing)
                continue;
            foreach (FarmTool kind in short_)
                Need(kind);
            open.Add(area);
        }

        if (!clearing)
        {
            if (!settings.Clear)
                open.AddRange(fields);
            bool thirsty = false;
            foreach (Plot plot in scan.Plots.Values)
            {
                if (settings.Harvest && !Has(FarmTool.Scythe) && (plot.Dead || (plot.Ripe && plot.ByScythe && !(plot.Flower && settings.LeaveFlowers))))
                    Need(FarmTool.Scythe);
                thirsty |= plot.NeedsWater;
            }

            // The soil there is for seeds: what's empty, or will be, and what could be dug.
            var soil = new List<(int X, int Y)>();
            if (settings.Plant)
            {
                foreach (Plot plot in scan.Plots.Values)
                {
                    bool empties = plot.Dead ? settings.Harvest && Has(FarmTool.Scythe)
                        : plot.Ripe && !plot.Regrows && settings.Harvest && !(plot.Flower && settings.LeaveFlowers) && (!plot.ByScythe || Has(FarmTool.Scythe));
                    if (plot.InPot || (plot.HasCrop && !empties))
                        continue;
                    soil.Add((plot.Tile.X, plot.Tile.Y));
                    if (plot.Dirt.HasFertilizer())
                        list.Fertilized++;
                }
            }
            // Sprinklers and scarecrows: with the chests' as well, what would go where?
            var sprinklers = new List<SprinklerStock>();
            var scarecrows = new List<ScarecrowStock>();
            CountStock(player.Items, settings, place, sprinklers, scarecrows);
            var takes = new HashSet<(int X, int Y)>();
            foreach (ChestHere here in chests)
                CountStock(here.Chest.GetItemsForPlayer(), settings, place, sprinklers, scarecrows);
            foreach (IGrouping<string, Placing> kind in Lay(run, place, player, settings, open, sprinklers, scarecrows, CanBreak, new HashSet<Point>()).GroupBy(at => at.Id))
            {
                foreach (Placing at in kind)
                    takes.Add((at.X, at.Y));
                int held = CountHeld(player, kind.Key), need = kind.Count() - held;
                if (need <= 0)
                    continue;
                Item thing = chests.SelectMany(here => here.Chest.GetItemsForPlayer()).First(item => item?.QualifiedItemId == kind.Key);
                list.Rows.Add(new FetchRow { Id = kind.Key, Name = thing.DisplayName, Kind = FetchKind.Placed, Need = need, Held = held, Available = chests.Sum(here => here.Chest.GetItemsForPlayer().Where(item => item?.QualifiedItemId == kind.Key).Sum(item => item!.Stack)) });
                show[kind.Key] = thing;
            }

            var ground = new HashSet<(int X, int Y)>();
            if (settings.Plant && settings.Till && (Has(FarmTool.Hoe) || Offers(FarmTool.Hoe, 0)))
            {
                foreach (TileRect field in open)
                {
                    for (int y = field.Y; y < field.Bottom; y++)
                    {
                        for (int x = field.X; x < field.Right; x++)
                        {
                            var tile = new Point(x, y);
                            if (scan.Bare.Contains(tile) || (settings.Clear && scan.Obstacles.TryGetValue(tile, out Obstacle? obstacle)
                                    && obstacle.Thing is not ResourceClump and not LargeTerrainFeature && CanBreak(obstacle) && FarmScanner.Diggable(place, x, y)))
                                ground.Add((x, y));
                        }
                    }
                }
            }
            soil.RemoveAll(takes.Contains);
            ground.ExceptWith(takes);
            int inSoil = soil.Count;
            soil.AddRange(ground);
            list.Soil = soil.Count;
            var spots = new HashSet<(int X, int Y)>(soil);
            soil.Sort((a, b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));
            list.TrellisSoil = PlantPlan.Assign(soil, new[] { new SeedStock("", int.MaxValue, Raised: true) }, (_, _, _) => true, (x, y) => !scan.Grid.IsOpen(x, y) && !spots.Contains((x, y))).Count;

            // Seeds and fertilizer.
            if (settings.Plant)
            {
                foreach (SeedStock held in SeedsHeld(run, player, place))
                    list.SeedsHeld += held.Count;
                foreach (Item? item in player.Items)
                {
                    if (IsFertilizer(item))
                        list.FertilizerHeld += item!.Stack;
                }
                foreach (ChestHere here in chests)
                {
                    foreach (Item? item in here.Chest.GetItemsForPlayer())
                    {
                        bool seed = Plantable(item, place, out CropData? data);
                        if (!seed && !(settings.Fertilize && IsFertilizer(item)))
                            continue;
                        FetchRow? row = list.Rows.Find(row => row.Id == item!.QualifiedItemId);
                        if (row is null)
                        {
                            row = new FetchRow
                            {
                                Id = item!.QualifiedItemId,
                                Name = item.DisplayName,
                                Kind = seed ? FetchKind.Seed : FetchKind.Fertilizer,
                                Raised = seed && data!.IsRaised,
                                Late = seed && Late(data!, place),
                                Held = CountHeld(player, item.QualifiedItemId),
                            };
                            list.Rows.Add(row);
                            show[row.Id] = item;
                        }
                        row.Available += item!.Stack;
                    }
                }
                // With nowhere to put a seed, the chests' seeds aren't worth mentioning; nor is fertilizer with nothing to plant.
                int offered = list.Rows.Where(row => row.Kind == FetchKind.Seed).Sum(row => row.Available);
                if (list.Soil <= list.SeedsHeld)
                    list.Rows.RemoveAll(row => row.Kind == FetchKind.Seed);
                if (Math.Min(list.Soil, list.SeedsHeld + offered) - list.Fertilized <= list.FertilizerHeld)
                    list.Rows.RemoveAll(row => row.Kind == FetchKind.Fertilizer);
                if (ground.Count > 0 && list.SeedsHeld + offered > inSoil && !Has(FarmTool.Hoe))
                    Need(FarmTool.Hoe);
                bool rain = place.IsOutdoors && place.IsRainingHere();
                thirsty |= !rain && list.Soil > 0 && list.SeedsHeld + offered > 0;
            }
            if (settings.Water && thirsty && !Has(FarmTool.Can))
                Need(FarmTool.Can);
        }

        foreach (KeyValuePair<FarmTool, Tool> pair in tools)
        {
            string id = pair.Value.QualifiedItemId;
            list.Rows.Add(new FetchRow { Id = id, Name = pair.Value.DisplayName, Kind = FetchKind.Tool, Available = 1 });
            show[id] = pair.Value;
        }
        list.Rows.Sort((a, b) => a.Kind != b.Kind ? a.Kind.CompareTo(b.Kind) : a.Late != b.Late ? a.Late.CompareTo(b.Late)
            : a.Available != b.Available ? b.Available.CompareTo(a.Available) : string.Compare(a.Name, b.Name, StringComparison.CurrentCulture));
        foreach (FetchRow row in list.Rows)
            row.TurnedDown = run.TurnedDown.Contains(row.Id);
        return list;
    }

    private static int CountHeld(Farmer player, string id)
    {
        int count = 0;
        foreach (Item? item in player.Items)
        {
            if (item is not null && item.QualifiedItemId == id)
                count += item.Stack;
        }
        return count;
    }

    /// <summary>Whether a crop planted here today can't be counted on to ripen before a season that kills it.</summary>
    private static bool Late(CropData data, GameLocation place)
    {
        if (!place.IsOutdoors || place.SeedsIgnoreSeasonsHere())
            return false;
        int ahead = 0;
        while (ahead < 4 && data.Seasons.Contains((Season)(((int)place.GetSeason() + ahead + 1) % 4)))
            ahead++;
        return FetchList.MayNotRipen(data.DaysInPhase.Sum(), Game1.dayOfMonth, ahead);
    }

    /*********
    ** Asking
    *********/
    /// <summary>Before the first trip: if a chest here has something the work is short of, ask. True if the question is up.</summary>
    private bool AskAboutChests(Run run, GameLocation place, Farmer player, FarmingSettings settings, IReadOnlyList<TileRect> fields)
    {
        if (run.TurnedDownDay != Game1.Date.TotalDays)
        {
            run.TurnedDownDay = Game1.Date.TotalDays;
            run.TurnedDown.Clear();
        }
        if (!settings.UseChests || !ActionPress.Available)
            return false;
        List<ChestHere> chests = ChestsHere(run, place);
        if (chests.Count == 0)
            return false;
        var show = new Dictionary<string, Item>();
        FetchList list = WhatToFetch(run, place, player, settings, fields, chests, show);
        list.Suggest();
        Log?.Invoke($"chests: {chests.Count} in reach; soil for {list.Soil} (trellis {list.TrellisSoil}), seeds held {list.SeedsHeld}, fertilizer held {list.FertilizerHeld}; "
            + string.Join(", ", list.Rows.Select(row => $"{row.Id} {row.Take}/{row.Available}{(row.Late ? " late" : "")}{(row.TurnedDown ? " turned down" : "")}")));
        if (!list.TakesAnything)
            return false;
        run.Suggested.Clear();
        foreach (FetchRow row in list.Rows)
        {
            if (row.Ticked)
                run.Suggested.Add(row.Id);
        }
        run.Ask = new FetchMenu(list, show);
        Game1.activeClickableMenu = run.Ask;
        Game1.playSound("bigSelect");
        return true;
    }

    /// <summary>The question is up, or has just been answered.</summary>
    private void HearAnswer(Run run)
    {
        Idle(run);
        FetchMenu ask = run.Ask!;
        if (ask.Answer == FetchAnswer.None && ReferenceEquals(Game1.activeClickableMenu, ask))
            return;
        run.Ask = null;
        run.Dirty = true;
        Log?.Invoke($"the answer: {ask.Answer}");
        switch (ask.Answer)
        {
            case FetchAnswer.Take:
                var errand = new Errand();
                foreach (FetchRow row in ask.List.Rows)
                {
                    if (row.Take > 0)
                        errand.Items.Add(new FetchItem { Id = row.Id, Name = row.Name, Kind = row.Kind, Left = row.Take });
                    // (Unticked by the player: not suggested again today.)
                    if (!row.Ticked && run.Suggested.Contains(row.Id))
                        run.TurnedDown.Add(row.Id);
                }
                run.Errand = errand;
                run.Path.Clear();
                return;

            case FetchAnswer.Without:
                foreach (FetchRow row in ask.List.Rows)
                    run.TurnedDown.Add(row.Id);
                return;

            default:
                Finish(run, "Farming stopped", done: false);
                return;
        }
    }

    /*********
    ** Fetching
    *********/
    /// <summary>One tick of the round of the chests, with nothing open. False once it's over.</summary>
    private bool GoToChests(Run run, GameLocation place, Farmer player, int tick)
    {
        Errand errand = run.Errand!;
        run.Dirty = true;
        if (errand.PressedAt != 0)
        {
            // Pressed: the lid is coming up, or someone else has the chest open.
            Idle(run);
            if (tick - errand.PressedAt > ChestWait)
            {
                Log?.Invoke($"the chest at {errand.At} didn't open");
                LeaveChest(run, errand, skip: true);
            }
            return true;
        }
        if (errand.Chest is null || !place.objects.TryGetValue(new Vector2(errand.At.X, errand.At.Y), out StardewValley.Object? there) || !ReferenceEquals(there, errand.Chest))
        {
            errand.Chest = null;
            if (!PickChest(run, errand, place))
            {
                EndErrand(run, errand);
                return false;
            }
        }
        if (player.TilePoint != errand.Stand)
        {
            WalkTo(run, player, errand.Stand.X, errand.Stand.Y, tick, () =>
            {
                Log?.Invoke($"couldn't get to the chest at {errand.At}");
                LeaveChest(run, errand, skip: true);
            });
            return true;
        }
        Idle(run);
        if (!MineActions.CanAct(player))
            return true;
        // With something to put down in hand, a click on a chest can mean something else (a big chest in hand
        // is swapped for the one that's there): hold a tool, or nothing.
        if (player.ActiveObject is not null)
        {
            int hand = -1;
            for (int i = 0; i < Math.Min(12, player.Items.Count) && hand < 0; i++)
            {
                if (player.Items[i] is null or Tool)
                    hand = i;
            }
            if (hand >= 0)
                player.CurrentToolIndex = hand;
            else if (player.ActiveObject.bigCraftable.Value)
            {
                LeaveChest(run, errand, skip: true);
                return true;
            }
        }
        Log?.Invoke($"opening the chest at {errand.At} from {player.TilePoint}");
        if (ActionPress.Press(player, errand.At))
        {
            errand.PressedAt = tick;
            errand.Opened = false;
        }
        else
            LeaveChest(run, errand, skip: true);
        return true;
    }

    /// <summary>Choose the chest to go to next, by what they have in them now.</summary>
    private bool PickChest(Run run, Errand errand, GameLocation place)
    {
        var wanted = new List<int>();
        foreach (FetchItem item in errand.Items)
            wanted.Add(item.Left);
        List<ChestHere> chests = ChestsHere(run, place);
        var stock = new List<int[]>();
        var distance = new List<float>();
        foreach (ChestHere here in chests)
        {
            var has = new int[errand.Items.Count];
            foreach (Item? item in here.Chest.GetItemsForPlayer())
            {
                int index = item is null ? -1 : errand.Items.FindIndex(want => want.Id == item.QualifiedItemId);
                if (index >= 0)
                    has[index] += item!.Stack;
            }
            stock.Add(has);
            distance.Add(errand.Skip.Contains(here.Tile) ? float.PositiveInfinity : here.Walk);
        }
        int pick = FetchList.NextChest(wanted, stock, distance);
        if (pick < 0)
            return false;
        errand.Chest = chests[pick].Chest;
        errand.At = chests[pick].Tile;
        errand.Stand = chests[pick].Stand;
        run.Path.Clear();
        run.StuckAtStation = 0;
        Log?.Invoke($"to the chest at {errand.At}, standing at {errand.Stand} ({chests[pick].Walk:0} tiles away)");
        return true;
    }

    /// <summary>Whether the menu that's open is the chest this run opened.</summary>
    private static bool IsOurChest(Run run, IClickableMenu? menu) =>
        run.Errand is { Chest: not null, PressedAt: not 0 } errand && menu is ItemGrabMenu grab && ReferenceEquals(grab.sourceItem, errand.Chest);

    /// <summary>The chest is open: click what's wanted, then close it.</summary>
    private void TakeOut(Run run, ItemGrabMenu menu, Farmer player, int tick)
    {
        Errand errand = run.Errand!;
        Idle(run);
        if (!errand.Opened)
        {
            errand.Opened = true;
            errand.Visited.Add(errand.At);
            errand.NextClick = tick + ChestLook;
        }
        if (tick < errand.NextClick)
            return;

        IList<Item> inside = menu.ItemsToGrabMenu.actualInventory;
        for (int slot = 0; slot < inside.Count && slot < menu.ItemsToGrabMenu.inventory.Count; slot++)
        {
            Item? item = inside[slot];
            FetchItem? want = item is null ? null : errand.Items.Find(want => want.Left > 0 && want.Id == item.QualifiedItemId);
            if (want is null)
                continue;
            if (!player.couldInventoryAcceptThisItem(item))
            {
                Note(run, $"no room in the backpack for all the {want.Name}");
                want.Left = 0;
                continue;
            }
            // A whole stack with the left button, or one off it with the right.
            int before = CountHeld(player, want.Id);
            Point at = menu.ItemsToGrabMenu.inventory[slot].bounds.Center;
            if (item!.Stack <= want.Left)
                menu.receiveLeftClick(at.X, at.Y);
            else
                menu.receiveRightClick(at.X, at.Y);
            int got = CountHeld(player, want.Id) - before;
            want.Taken += Math.Max(0, got);
            want.Left = Math.Max(0, want.Left - got);
            if (got <= 0 && ++want.Misses >= Tries)
            {
                Log?.Invoke($"couldn't take {want.Id} out of the chest at {errand.At}");
                want.Left = 0;
            }
            errand.NextClick = tick + (want.Left > ManyClicks ? 1 : 2);
            return;
        }

        // Nothing more in here: shut it.
        if (!menu.readyToClose())
        {
            Finish(run, "Farming stopped: a chest's menu wouldn't close", done: false);
            return;
        }
        LeaveChest(run, errand, skip: false);
        menu.exitThisMenu();
    }

    /// <summary>Done with a chest (or with trying to get at it).</summary>
    private static void LeaveChest(Run run, Errand errand, bool skip)
    {
        if (skip)
            errand.Skip.Add(errand.At);
        errand.Chest = null;
        errand.PressedAt = 0;
        errand.Opened = false;
        run.Path.Clear();
        run.StuckAtStation = 0;
        run.Dirty = true;
    }

    /// <summary>The round is over: note what came of it, and let the work use it.</summary>
    /// <param name="cutShort">The whole run is being stopped: say what has been taken, not what hasn't.</param>
    private void EndErrand(Run run, Errand errand, bool cutShort = false)
    {
        run.Errand = null;
        run.Path.Clear();
        run.FoodsListedAt = int.MinValue / 2;
        var took = new List<string>();
        var missed = new List<string>();
        foreach (FetchItem item in errand.Items)
        {
            if (item.Taken > 0)
            {
                took.Add(item.Kind == FetchKind.Tool ? item.Name : $"{item.Taken} x {item.Name}");
                run.Tally.Fetched += item.Taken;
                if (item.Kind == FetchKind.Seed)
                    run.SeedKinds.Add(item.Id.StartsWith("(O)", StringComparison.Ordinal) ? item.Id.Substring(3) : item.Id);
            }
            if (item.Left > 0 && !cutShort)
                missed.Add(item.Kind == FetchKind.Tool ? item.Name : $"{item.Left} x {item.Name}");
        }
        if (took.Count > 0)
            Note(run, $"taken from {(errand.Visited.Count == 1 ? "a chest" : $"{errand.Visited.Count} chests")}: {string.Join(", ", took)}");
        if (missed.Count > 0)
            Note(run, $"couldn't be got from the chests: {string.Join(", ", missed)}");
        Log?.Invoke($"done with the chests: took {(took.Count > 0 ? string.Join(", ", took) : "nothing")}");
    }
}
