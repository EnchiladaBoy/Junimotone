using System;
using System.Collections.Generic;
using System.Linq;
using Junimotone.Core;
using Junimotone.Farming;
using Junimotone.Mining;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Menus;

namespace Junimotone.Items;

/// <summary>
/// The part of an errand that buys: up to the counter, the action button, "Shop" if the keeper asks, and
/// then as many clicks on the thing as the player said yes to. If the price on the shelf isn't the one they
/// said yes to, nothing is bought.
/// </summary>
internal sealed partial class ErrandPilot
{
    /// <summary>With nobody behind the counter: how often to try again, and for how long (ticks).</summary>
    private const int CounterAgain = 90, KeeperWait = 900;

    /// <summary>After the shop has said something: how long it gets to open after all (ticks). It does when there's a box for the money.</summary>
    private const int AfterMessage = 40;

    /// <summary>What the keepers call the way into their shop when they ask, by the game's names for the answers.</summary>
    private static readonly string[] ShopAnswers = { "Shop", "Supplies" };

    private void GoShopping(Run run, Source source) => WalkTo(run, source.Place, source.Stand, onTile: true, straight: false);

    /// <summary>In front of the counter: press it until the shop opens, which takes someone behind it.</summary>
    private void AtCounter(Run run, GameLocation place, Farmer player, int tick)
    {
        Source source = run.Source!;
        if (!ReferenceEquals(place, source.Place))
        {
            run.Phase = Phase.Choose;
            return;
        }
        if (run.Told)
        {
            if (tick - run.Since > AfterMessage)
                Fail(run, run.Why);
            return;
        }
        if (tick < run.NextClick || !MineActions.CanAct(player) || !MineActions.FreeHand(player, ref run.RowsTurned))
            return;
        if (tick - run.CounterSince > KeeperWait)
        {
            Fail(run, $"there's nobody at the counter in {source.Counter!.Name}");
            return;
        }
        run.NextClick = tick + CounterAgain;
        ActionPress.Press(player, source.Tile);
    }

    /// <summary>The keeper asks what it's to be. "Shop"; anything else is the player's to answer.</summary>
    private static bool AnswerShop(Run run, DialogueBox box)
    {
        if (box.responses is null || !box.responses.Any(response => ShopAnswers.Contains(response.responseKey)))
            return false;
        if (box.transitioning || box.safetyTimer > 0)
            return true;
        box.selectedResponse = Array.FindIndex(box.responses, response => ShopAnswers.Contains(response.responseKey));
        box.receiveLeftClick(0, 0);
        run.Told = false;
        run.Since = Game1.ticks;
        return true;
    }

    /// <summary>The shop is open.</summary>
    private void Buy(Run run, ShopMenu shop, Farmer player, int tick)
    {
        Source source = run.Source!;
        if (!run.Opened)
        {
            run.Opened = true;
            run.NextClick = tick + LookTicks;
            run.Misses = 0;
        }
        if (tick < run.NextClick || shop.safetyTimer > 0)
            return;
        run.NextClick = tick + (run.Take > ManyClicks ? 1 : 3);

        (int Count, int Price) leave = run.Approved.GetValueOrDefault(source.Key);
        int clicks = run.Take > ManyClicks * 4 ? 4 : 1;
        for (int i = 0; i < clicks; i++)
        {
            if (!BuyOne(run, shop, player, source, ref leave))
                break;
        }
        run.Approved[source.Key] = leave;
        if (run.Take > 0 && leave.Count > 0 && run.Misses < Tries)
            return;

        // What's on the pointer goes into the backpack, and then it's shut.
        if (shop.heldItem is Item held)
        {
            if (SlotFor(shop.inventory, held) is not Point slot)
            {
                Finish(run, $"Errand stopped: there's no room in the backpack for {run.Want.Title}", ErrandEnd.Interrupted);
                return;
            }
            shop.receiveLeftClick(slot.X, slot.Y);
            return;
        }
        if (!shop.readyToClose())
        {
            if (++run.Attempts > 200)
                Finish(run, "Errand stopped: the shop's menu wouldn't close", ErrandEnd.Interrupted);
            return;
        }
        Finder.ForgetShelves();
        run.Failed.Add(source.Key);
        run.Opened = false;
        run.Phase = Phase.Choose;
        shop.exitThisMenu();
    }

    /// <summary>One click on the shelf. False if there's nothing more to click on, or it's still further down the list.</summary>
    private static bool BuyOne(Run run, ShopMenu shop, Farmer player, Source source, ref (int Count, int Price) leave)
    {
        if (run.Take <= 0 || leave.Count <= 0 || run.Misses >= Tries)
            return false;
        int price = leave.Price;
        // (A stack on the pointer that's full goes into the backpack before the next one.)
        if (shop.heldItem is Item held && held.Stack >= held.maximumStackSize())
        {
            if (SlotFor(shop.inventory, held) is Point slot)
                shop.receiveLeftClick(slot.X, slot.Y);
            else
                run.Misses = Tries;
            return false;
        }
        int index = shop.ShopId != source.Counter!.Shop ? -1 : shop.forSale.FindIndex(thing => thing is Item item && item.QualifiedItemId == source.Ware
            && shop.itemPriceAndStock.TryGetValue(thing, out ItemStockInformation? stock) && Finder.IsPlain(thing, stock) && stock.Price == price);
        if (index < 0)
        {
            run.Why = run.Take < leave.Count || shop.ShopId != source.Counter.Shop ? "the shop has no more of it" : $"it isn't {Money(price)} at {source.Counter.Name} any more";
            run.Misses = Tries;
            return false;
        }
        var ware = (Item)shop.forSale[index];
        if (player.Money < price)
        {
            run.Why = "there isn't money for more";
            run.Misses = Tries;
            return false;
        }
        // (As many as are on the pointer have to go in as well.)
        Item with = ware.getOne();
        with.Stack = Math.Min(with.maximumStackSize(), (shop.heldItem?.Stack ?? 0) + 1);
        if (!player.couldInventoryAcceptThisItem(with))
        {
            run.Why = "there's no room in the backpack for more";
            run.Misses = Tries;
            return false;
        }
        if (index < shop.currentItemIndex || index >= shop.currentItemIndex + shop.forSaleButtons.Count)
        {
            Rectangle arrow = (index < shop.currentItemIndex ? shop.upArrow : shop.downArrow).bounds;
            shop.receiveLeftClick(arrow.Center.X, arrow.Center.Y);
            return false;
        }
        int before = player.Money;
        Point at = shop.forSaleButtons[index - shop.currentItemIndex].bounds.Center;
        shop.receiveLeftClick(at.X, at.Y);
        run.Tally.Clicks++;
        int paid = before - player.Money;
        if (paid <= 0)
        {
            run.Misses++;
            return false;
        }
        run.Misses = 0;
        run.Tally.Spent += paid;
        run.Take--;
        leave.Count--;
        return true;
    }

    /// <summary>The middle of a slot of the backpack that what's on the pointer can go into.</summary>
    private static Point? SlotFor(InventoryMenu backpack, Item held)
    {
        Point? empty = null;
        for (int i = 0; i < backpack.inventory.Count && i < backpack.actualInventory.Count; i++)
        {
            Item? there = backpack.actualInventory[i];
            if (there is not null && there.canStackWith(held) && there.Stack < there.maximumStackSize())
                return backpack.inventory[i].bounds.Center;
            if (there is null)
                empty ??= backpack.inventory[i].bounds.Center;
        }
        return empty;
    }
}
