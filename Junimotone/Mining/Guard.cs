using System;
using System.Collections.Generic;
using Junimotone.Core;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Monsters;
using StardewValley.Tools;

namespace Junimotone.Mining;

/// <summary>
/// Looks after a farmer who's being walked where there are monsters, outside a mine descent (which has its
/// own way of fighting): the weapon in hand when one is about, and a meal when health is low. The combat
/// help does the rest. On the way home, and when foraging in the Secret Woods.
/// </summary>
internal static class Guard
{
    /// <summary>With a monster this near, the weapon is taken in hand.</summary>
    private const float WeaponRange = 10 * 64f;

    /// <summary>Whether there's a live monster in a place, anywhere or near the farmer.</summary>
    public static bool Monsters(GameLocation place, Farmer player, bool near = false)
    {
        foreach (NPC npc in place.characters)
        {
            if (npc is Monster { Health: > 0 } monster && (!near || Vector2.DistanceSquared(monster.Position, player.Position) < WeaponRange * WeaponRange))
                return true;
        }
        return false;
    }

    /// <summary>Once a tick on the walk. Goes by the mine descent's settings for eating.</summary>
    /// <returns>Whether it was busy with a meal, so that nothing else should be taken in hand.</returns>
    public static bool LookAfter(Farmer player, GameLocation place, MiningSettings settings, List<Food> foods, ref int rowsTurned, Action<string>? log = null)
    {
        if (Game1.eventUp || Game1.activeClickableMenu is not null || !player.CanMove || player.UsingTool || player.isEating)
            return false;
        if (Hungry(player, settings) && Meal(player, place, settings, foods) is Item food)
        {
            if (MineActions.Hold(player, food, ref rowsTurned) && MineActions.CanAct(player) && MineActions.EatHeld(player))
                log?.Invoke($"ate {food.Name} at health {player.health}");
            return true;
        }
        if (player.CurrentTool is not MeleeWeapon && Monsters(place, player, near: true))
        {
            int slot = MineActions.FindWeapon(player);
            if (slot >= 0)
                MineActions.Hold(player, player.Items[slot], ref rowsTurned);
        }
        return false;
    }

    /// <summary>Whether health is so low, with nothing to eat, that it's time to be somewhere else.</summary>
    public static bool InDanger(Farmer player, GameLocation place, MiningSettings settings, List<Food> foods) =>
        player.health * 100 < settings.LeaveHealthPercent * player.maxHealth && !player.isEating && Meal(player, place, settings, foods) is null;

    private static bool Hungry(Farmer player, MiningSettings settings) => player.health * 100 < settings.EatHealthPercent * player.maxHealth;

    private static Item? Meal(Farmer player, GameLocation place, MiningSettings settings, List<Food> foods)
    {
        if (!settings.EatFood || !MineActions.MayEat(player, place))
            return null;
        MineActions.ListFood(player, foods);
        int pick = DescentRules.PickFood(foods, forHealth: true, forEnergy: false, settings.FoodPriceCap);
        return pick < 0 ? null : player.Items[foods[pick].Slot];
    }
}
