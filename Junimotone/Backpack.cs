using StardewValley;

namespace Junimotone;

/// <summary>
/// Whether something goes in the backpack, by the rules of the game's own <c>Farmer.couldInventoryAcceptThisItem</c>.
/// That one also puts up its red "Inventory Full" when the answer is no, which is right for a player reaching
/// for something, but not for a helper that asks about everything in sight several times a second.
/// </summary>
internal static class Backpack
{
    /// <summary>Whether there's room for an item (the whole stack of it).</summary>
    public static bool HasRoomFor(this Farmer player, Item? item)
    {
        if (item is null)
            return false;
        if (item.IsRecipe || TakesNoRoom(item.QualifiedItemId))
            return true;
        for (int i = 0; i < player.maxItems.Value && i < player.Items.Count; i++)
        {
            Item? there = player.Items[i];
            if (there is null || (item is Object && there is Object held && held.Stack + item.Stack <= held.maximumStackSize() && held.canStackWith(item)))
                return true;
        }
        return false;
    }

    /// <summary>Whether there's room for some of an item, by its ID.</summary>
    public static bool HasRoomFor(this Farmer player, string id, int stack = 1, int quality = 0)
    {
        string full = ItemRegistry.GetDataOrErrorItem(id).QualifiedItemId;
        if (TakesNoRoom(full))
            return true;
        for (int i = 0; i < player.maxItems.Value && i < player.Items.Count; i++)
        {
            Item? there = player.Items[i];
            if (there is null || (there.Stack + stack <= there.maximumStackSize() && there.QualifiedItemId == full && there.Quality == quality))
                return true;
        }
        return false;
    }

    /// <summary>What's never kept in the backpack: golden walnuts, Qi gems, lost books, coins and the like.</summary>
    private static bool TakesNoRoom(string id) => id is "(O)73" or "(O)930" or "(O)102" or "(O)858" or "(O)GoldCoin";
}
