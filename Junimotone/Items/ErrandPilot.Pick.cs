using System;
using System.Collections.Generic;
using System.Linq;
using Junimotone.Core;
using Junimotone.Farming;
using Junimotone.Mining;
using Junimotone.Walking;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Inventories;
using StardewValley.Menus;
using StardewValley.TerrainFeatures;
using StardewValley.Tools;

namespace Junimotone.Items;

/// <summary>The part of an errand that takes things: out of a chest or the fridge, off the ground, from a tree, a bush, a stalk or a machine.</summary>
internal sealed partial class ErrandPilot
{
    /// <summary>Beside what it came for: open it, press it or cut it.</summary>
    private void Act(Run run, GameLocation place, Farmer player, int tick)
    {
        Source source = run.Source!;
        if (!ReferenceEquals(place, source.Place))
        {
            run.Phase = Phase.Choose;
            return;
        }
        if (!MineActions.CanAct(player))
            return;

        if (source.Kind == SourceKind.Chest)
        {
            if (!FreeHand(run, player))
                return;
            Log?.Invoke($"opening the {(source.Grabber is null ? "chest" : "auto-grabber")} at {source.Tile} from {player.TilePoint}");
            run.Since = tick;
            run.Opened = false;
            run.Phase = Phase.Wait;
            if (!ActionPress.Press(player, source.Tile))
                Fail(run, "it wouldn't open");
            return;
        }

        Pickup pickup = run.Pickup!;
        if (!StillThere(pickup, place))
        {
            // (Someone else had it, or a cow walked over it.)
            Log?.Invoke($"it's gone from {pickup.Tile}");
            run.FailedTiles.Add((place.NameOrUniqueName, pickup.Tile));
            run.Phase = Phase.Choose;
            return;
        }
        var tile = new Point(pickup.Tile.X + run.PickupTile, pickup.Tile.Y);
        if (!player.couldInventoryAcceptThisItem(pickup.Gives))
        {
            Finish(run, $"Errand stopped: there's no room in the backpack for {run.Want.Title}{SoFar(run, player)}", ErrandEnd.Short);
            return;
        }
        if (pickup.ByScythe)
        {
            int slot = FarmScanner.FindTool(player, FarmTool.Scythe);
            if (slot < 0)
            {
                Fail(run, "that needs a scythe");
                return;
            }
            if (!MineActions.Hold(player, player.Items[slot], ref run.RowsTurned))
                return;
            MineActions.Swing(player, tile);
        }
        else
        {
            if (!FreeHand(run, player))
                return;
            ActionPress.Press(player, tile);
        }
        run.Attempts++;
        run.Since = tick;
        run.Phase = Phase.Wait;
    }

    /// <summary>Pressed. A chest opens; a thing is gone from where it was.</summary>
    private void Wait(Run run, GameLocation place, Farmer player, int tick)
    {
        Source source = run.Source!;
        if (source.Kind == SourceKind.Chest)
        {
            // (Its menu is dealt with above, the moment it's there. Until then: the lid, or someone else has it open.)
            if (tick - run.Since > OpenWait)
                Fail(run, "someone else has the chest open");
            return;
        }
        Pickup pickup = run.Pickup!;
        if (StillThere(pickup, place))
        {
            if (tick - run.Since <= ActWait)
                return;
            if (run.Attempts >= Tries)
                Fail(run, "it wouldn't come loose");
            else
                run.Phase = Phase.Act;
            return;
        }
        run.Since = tick;
        run.DropsWalked = 0;
        run.Phase = pickup.Falls ? Phase.Drops : Phase.Choose;
        // (Taken: were it to grow back at once, it isn't the same one.)
        source.Pickups.Remove(pickup);
        run.Pickup = null;
    }

    /// <summary>Whether a thing is still there to be had.</summary>
    private static bool StillThere(Pickup pickup, GameLocation place)
    {
        var at = new Vector2(pickup.Tile.X, pickup.Tile.Y);
        switch (pickup.Thing)
        {
            case StardewValley.Object machine when !machine.isSpawnedObject.Value:
                return place.objects.TryGetValue(at, out StardewValley.Object? standing) && ReferenceEquals(standing, machine) && machine.readyForHarvest.Value && machine.heldObject.Value is not null;

            case StardewValley.Object lying:
                return place.objects.TryGetValue(at, out StardewValley.Object? there) && ReferenceEquals(there, lying);

            case HoeDirt dirt:
                return dirt.crop is Crop crop && (crop.forageCrop.Value || dirt.readyForHarvest());

            case FruitTree tree:
                return tree.fruit.Count > 0;

            case Bush bush:
                return bush.readyForHarvest();

            default:
                // A quest's lost item: the game puts it there when the farmer comes in.
                return place.overlayObjects.TryGetValue(at, out StardewValley.Object? lost) && lost.QualifiedItemId == pickup.Gives.QualifiedItemId;
        }
    }

    /// <summary>
    /// Have something in hand that the action button does nothing with: a tool, or an empty slot. (With a
    /// seed or a chest in hand it means something else.) False while the toolbar is still being turned.
    /// </summary>
    private static bool FreeHand(Run run, Farmer player)
    {
        if (player.CurrentItem is null or Tool)
            return true;
        for (int i = 0; i < Math.Min(12, player.Items.Count); i++)
        {
            if (player.Items[i] is null or Tool)
            {
                player.CurrentToolIndex = i;
                return true;
            }
        }
        foreach (Item? item in player.Items)
        {
            if (item is Tool tool)
                return MineActions.Hold(player, tool, ref run.RowsTurned);
        }
        return true;
    }

    /*********
    ** What fell
    *********/
    /// <summary>The fruit is on the ground, or the wheat: what isn't drawn in by itself is walked to.</summary>
    private void PickUpDrops(Run run, GameLocation place, Farmer player, int tick)
    {
        if (tick - run.Since < DropWait)
            return;
        Point? nearest = null;
        float best = float.PositiveInfinity, pull = player.GetAppliedMagneticRadius();
        foreach (Debris debris in place.debris)
        {
            string? id = debris.item?.QualifiedItemId ?? (string.IsNullOrEmpty(debris.itemId.Value) ? null : ItemRegistry.QualifyItemId(debris.itemId.Value));
            if (id is null || !run.Want.Ids.Contains(id) || debris.Chunks.Count == 0)
                continue;
            Vector2 at = debris.Chunks[0].position.Value + new Vector2(32f, 32f);
            float distance = Vector2.Distance(at, player.getStandingPosition());
            // (Near enough to be drawn in: that takes a moment longer.)
            Vector2 off = at - player.getStandingPosition();
            if (Math.Abs(off.X) <= pull && Math.Abs(off.Y) <= pull && tick - run.Since < DrawnIn && run.Want.Missing(player) > 0)
                return;
            var tile = new Point((int)(at.X / 64f), (int)(at.Y / 64f));
            if (distance < best && !run.FailedTiles.Contains((place.NameOrUniqueName, tile)))
            {
                best = distance;
                nearest = tile;
            }
        }
        if (nearest is not Point drop || run.Want.Missing(player) == 0 || run.DropsWalked >= DropWalks)
        {
            Log?.Invoke($"drops: {place.debris.Count} lying about, nearest wanted {nearest}, {run.DropsWalked} walked to, at {player.TilePoint}");
            run.Phase = Phase.Choose;
            return;
        }
        run.DropsWalked++;
        run.FailedTiles.Add((place.NameOrUniqueName, drop));   // (once each)
        Log?.Invoke($"what fell is at {drop}, {best / 64f:0.0} tiles from {player.TilePoint}");
        run.ToDrops = true;
        run.Drop = drop;
        run.DropBeside = false;
        WalkTo(run, place, drop, onTile: true, straight: false);
    }

    /*********
    ** Chests
    *********/
    private static bool IsOurChest(Run run, IClickableMenu? menu) =>
        run is { Phase: Phase.Wait, Source: { Kind: SourceKind.Chest } source } && menu is ItemGrabMenu grab
        && (source.Grabber is not null ? ReferenceEquals(grab.context, source.Grabber) : ReferenceEquals(grab.sourceItem, source.Chest));

    /// <summary>The chest is open: click what's wanted, then close it.</summary>
    private void TakeOut(Run run, ItemGrabMenu menu, Farmer player, int tick)
    {
        Want want = run.Want;
        if (!run.Opened)
        {
            run.Opened = true;
            run.NextClick = tick + LookTicks;
            run.Misses = 0;
        }
        if (tick < run.NextClick)
            return;

        int left = Math.Min(run.Take, want.Missing(player));
        IList<Item> inside = menu.ItemsToGrabMenu.actualInventory;
        if (left > 0 && run.Misses < Tries && WhichToTake(want, inside, player, left) is (string id, int quality, int held))
        {
            // (For one stack: as many as that kind is short of, whatever else is in the backpack.)
            if (want.OneStack)
                left = want.Need - held;
            for (int slot = 0; slot < inside.Count && slot < menu.ItemsToGrabMenu.inventory.Count; slot++)
            {
                Item? item = inside[slot];
                if (item is null || item.QualifiedItemId != id || item.Quality != quality || !want.Counts(item))
                    continue;
                if (!player.couldInventoryAcceptThisItem(item))
                {
                    run.Misses = Tries;
                    run.Why = "there's no room in the backpack for more";
                    break;
                }
                // A whole stack with the left button, or one off it with the right.
                int before = player.Items.CountId(id);
                Point at = menu.ItemsToGrabMenu.inventory[slot].bounds.Center;
                if (item.Stack <= left)
                    menu.receiveLeftClick(at.X, at.Y);
                else
                    menu.receiveRightClick(at.X, at.Y);
                run.Tally.Clicks++;
                int got = player.Items.CountId(id) - before;
                run.Take -= Math.Max(0, got);
                run.Misses = got > 0 ? 0 : run.Misses + 1;
                run.NextClick = tick + (run.Take > ManyClicks ? 1 : 2);
                return;
            }
        }

        // Nothing more to take: shut it.
        if (!menu.readyToClose())
        {
            Finish(run, "Errand stopped: a chest's menu wouldn't close", ErrandEnd.Interrupted);
            return;
        }
        // (Whatever's still in it, it's been to. Coming back would come to the same.)
        run.Failed.Add(run.Source!.Key);
        run.Opened = false;
        run.Phase = Phase.Choose;
        menu.exitThisMenu();
    }

    /// <summary>
    /// Of several things that would do, which to take: a kind there's enough of, the least valuable; or
    /// else the most plentiful. What's in the backpack already counts toward a kind when it has to be one stack.
    /// </summary>
    private static (string Id, int Quality, int Held)? WhichToTake(Want want, IList<Item> inside, Farmer player, int left)
    {
        var kinds = inside.Where(item => item is not null && want.Counts(item)).GroupBy(item => (item.QualifiedItemId, item.Quality)).Select(kind => new
        {
            kind.Key,
            Count = kind.Sum(item => item.Stack),
            Have = want.OneStack ? player.Items.Where(item => item is not null && item.QualifiedItemId == kind.Key.QualifiedItemId && item.Quality == kind.Key.Quality).Sum(item => item.Stack) : 0,
            Worth = kind.First().sellToStorePrice(),
        }).ToList();
        if (kinds.Count == 0)
            return null;
        // (In one stack: enough is what's needed in all, with what's held of the same kind.)
        int needed = want.OneStack ? want.Need : left;
        var best = kinds.OrderByDescending(kind => kind.Count + kind.Have >= needed).ThenBy(kind => kind.Count + kind.Have >= needed ? kind.Worth : 0).ThenByDescending(kind => kind.Count + kind.Have).First();
        return (best.Key.QualifiedItemId, best.Key.Quality, best.Have);
    }
}
