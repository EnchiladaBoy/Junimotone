using System;
using System.Collections.Generic;
using StardewValley;

namespace Junimotone.Items;

/// <summary>What the player has said yes to using, on a round of quests. It's used up as things are taken and bought.</summary>
internal sealed class Permit
{
    /// <summary>What may be taken out of the player's chests: how many of which item, by its qualified ID.</summary>
    public readonly Dictionary<string, int> Chests = new();

    /// <summary>What may be bought: how many at which counter (by the source's key), and for how much each.</summary>
    public readonly Dictionary<string, (int Count, int Price)> Shops = new();

    public void Allow(string item, int count) => Chests[item] = Chests.GetValueOrDefault(item) + count;

    public void AllowBuying(string source, int count, int price) =>
        Shops[source] = (count + (Shops.TryGetValue(source, out var had) && had.Price == price ? had.Count : 0), price);

    /// <summary>How much of a stack in a chest may be taken.</summary>
    public int Of(Item item) => Math.Min(item.Stack, Chests.GetValueOrDefault(item.QualifiedItemId));

    public void Took(string item, int count) => Chests[item] = Math.Max(0, Chests.GetValueOrDefault(item) - count);
}
