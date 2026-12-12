using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using StardewAssist.Core;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Menus;
using StardewValley.Tools;

namespace StardewAssist.Mining;

/// <summary>
/// The things a mine descent does with the farmer's hands, each through the call the game itself makes
/// for that button:
/// <list type="bullet">
/// <item>a pickaxe swing is <c>Farmer.BeginUsingTool</c> after turning to face the tile, as a click does;</item>
/// <item>using a ladder or picking something up is <c>Game1.tryToCheckAt</c>, which the action button calls;</item>
/// <item>answering "Jump" or "Leave" is the answer's own key on the game's question box;</item>
/// <item>changing what's in hand is the toolbar slot, after turning the toolbar's rows the way Tab does;</item>
/// <item>eating is <c>Farmer.eatHeldObject</c>, which answering "Yes" to "Eat this?" runs.</item>
/// </list>
/// </summary>
internal static class MineActions
{
    /// <summary>The backpack slot of the best pickaxe, or -1.</summary>
    public static int FindPickaxe(Farmer player)
    {
        int pick = -1, best = -1;
        for (int i = 0; i < player.Items.Count; i++)
        {
            if (player.Items[i] is Pickaxe pickaxe && pickaxe.UpgradeLevel + pickaxe.additionalPower.Value > best)
            {
                best = pickaxe.UpgradeLevel + pickaxe.additionalPower.Value;
                pick = i;
            }
        }
        return pick;
    }

    /// <summary>
    /// The backpack slot of the weapon to fight with, or -1. The hardest hitter, except that swords count
    /// for half as much again (only a sword can block) and clubs for a fifth less (they leave you open).
    /// </summary>
    public static int FindWeapon(Farmer player)
    {
        int pick = -1;
        float best = -1f;
        for (int i = 0; i < player.Items.Count; i++)
        {
            if (player.Items[i] is not MeleeWeapon weapon || weapon.isScythe())
                continue;
            float damage = (weapon.minDamage.Value + weapon.maxDamage.Value) / 2f;
            float score = damage * (weapon.type.Value == MeleeWeapon.dagger ? 1f : weapon.type.Value == MeleeWeapon.club ? 0.8f : 1.5f);
            if (score > best)
            {
                best = score;
                pick = i;
            }
        }
        return pick;
    }

    /// <summary>
    /// Take an item in hand. If it's on another row of the backpack, the toolbar is turned to that row
    /// first (one row a tick, like pressing Tab). Returns true once it's in hand.
    /// </summary>
    /// <param name="rowsTurned">Kept up to date so the rows can be put back afterwards.</param>
    public static bool Hold(Farmer player, Item item, ref int rowsTurned)
    {
        int slot = player.Items.IndexOf(item);
        if (slot < 0)
            return false;
        if (slot >= 12)
        {
            if (player.UsingTool || !player.CanMove || Game1.dialogueUp)
                return false;
            Item? first = player.Items[0];
            int before = player.Items.IndexOf(item);
            player.shiftToolbar(true);
            if (player.Items.IndexOf(item) != before || !ReferenceEquals(player.Items[0], first))
                rowsTurned++;
            return false;
        }
        if (player.CurrentToolIndex != slot)
        {
            if (player.UsingTool)
                return false;
            player.CurrentToolIndex = slot;
        }
        return ReferenceEquals(player.CurrentItem, item);
    }

    /// <summary>Turn the toolbar back to the row it was on when the descent began.</summary>
    public static void RestoreRows(Farmer player, ref int rowsTurned)
    {
        int rows = Math.Max(1, player.Items.Count / 12);
        rowsTurned %= rows;
        for (int guard = 0; rowsTurned > 0 && guard < rows; guard++)
        {
            Item? first = player.Items[0];
            player.shiftToolbar(false);
            if (ReferenceEquals(player.Items[0], first) && player.Items.Count > 12)
                break;   // the game wouldn't turn it right now
            rowsTurned--;
        }
    }

    /// <summary>Whether the game would let a tool swing start right now.</summary>
    public static bool CanAct(Farmer player) =>
        player.CanMove && !player.UsingTool && !player.canOnlyWalk && !player.isRidingHorse() && !player.swimming.Value
        && !player.onBridge.Value && !player.isEating && !player.IsSitting() && player.freezePause <= 0
        && !Game1.eventUp && !Game1.fadeToBlack && !Game1.dialogueUp && Game1.activeClickableMenu is null;

    /// <summary>Swing the tool in hand at the tile straight beside the player.</summary>
    /// <param name="at">The spot on that tile to aim for (a monster on it), or null for its middle.</param>
    public static void Swing(Farmer player, Point tile, Vector2? at = null)
    {
        Point from = player.TilePoint;
        player.Halt();
        player.FacingDirection = Walk.Facing(from.X, from.Y, tile.X, tile.Y);
        player.lastClick = at ?? new Vector2(tile.X * 64 + 32, tile.Y * 64 + 32);
        player.BeginUsingTool();
    }

    /// <summary>Press the action button on a tile next to the player (a ladder, a hole, something to pick up).</summary>
    public static bool Check(Farmer player, Point tile)
    {
        player.Halt();
        return Game1.tryToCheckAt(new Vector2(tile.X, tile.Y), player);
    }

    /// <summary>If the game is asking a question, answer it with the key the game gave the first answer ("Jump", "Leave"). Returns true if answered.</summary>
    public static bool AnswerFirst(DialogueBox box)
    {
        if (!box.isQuestion || box.transitioning || box.responses is null || box.responses.Length == 0)
            return false;
        Keys key = box.responses[0].hotkey;
        if (key == Keys.None)
            return false;
        box.receiveKeyPress(key);
        return true;
    }

    /// <summary>Whether the game lets the player eat at all right now.</summary>
    public static bool MayEat(Farmer player, GameLocation location)
    {
        if (player.hasBuff("25"))   // nauseated
            return false;
        if (location is MineShaft mine && mine.getMineArea() == 121 && player.team.SpecialOrderRuleActive("SC_NO_FOOD"))
            return false;
        return true;
    }

    /// <summary>List what's in the backpack that could be eaten. Drinks that make you tipsy are left out.</summary>
    public static void ListFood(Farmer player, List<Food> foods)
    {
        foods.Clear();
        for (int i = 0; i < player.Items.Count; i++)
        {
            if (player.Items[i] is not StardewValley.Object item || item.bigCraftable.Value || item.Edibility <= 0)
                continue;
            if (item.HasContextTag("alcohol_item") || item.questItem.Value || item.QualifiedItemId == "(O)434")
                continue;
            foods.Add(new Food(i, item.sellToStorePrice(), item.healthRecoveredOnConsumption(), item.staminaRecoveredOnConsumption()));
        }
    }

    /// <summary>Eat the food in hand. Returns true if the farmer started eating.</summary>
    public static bool EatHeld(Farmer player)
    {
        if (player.ActiveObject is null || player.ActiveObject.Edibility <= 0)
            return false;
        player.Halt();
        // While something is carried the game keeps this pointing at it; eating reads it.
        player.mostRecentlyGrabbedItem = player.ActiveObject;
        player.eatHeldObject();
        return player.isEating;
    }
}
