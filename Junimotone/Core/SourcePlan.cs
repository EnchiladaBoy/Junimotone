using System;
using System.Collections.Generic;

namespace Junimotone.Core;

/// <summary>The kinds of place an item can be got from, in the order they're preferred.</summary>
public enum SourceKind
{
    /// <summary>One of the farm's chests, or the fridge.</summary>
    Chest,

    /// <summary>The exact tile a quest's lost item is on.</summary>
    Lost,

    /// <summary>Lying about, to be picked up.</summary>
    Lying,

    /// <summary>A finished machine.</summary>
    Machine,

    /// <summary>A ripe crop.</summary>
    Crop,

    /// <summary>A fruit tree or a bush with something on it.</summary>
    Tree,

    /// <summary>A shop that sells it.</summary>
    Shop,

    /// <summary>Water it bites in now.</summary>
    Fish,

    /// <summary>Floors of the mines that have it.</summary>
    Mine,
}

/// <summary>One place an item can be got from, as far as choosing goes.</summary>
/// <param name="Count">How many it has (<see cref="SourcePlan.NoEnd"/> for a place that doesn't run out).</param>
/// <param name="Distance">How long the way there is, in tiles.</param>
/// <param name="Price">What one costs, where it's for sale.</param>
/// <param name="Usable">Whether it can be used right now (a shop that's shut can't).</param>
public readonly record struct Offer(SourceKind Kind, int Count, float Distance, int Price = 0, bool Usable = true);

/// <summary>A stop on the way to having enough: which offer, and how many from it.</summary>
public readonly record struct SourceStop(int Index, int Count);

/// <summary>
/// Chooses where to get an item from. What's already the player's comes first (chests), then what's free for
/// the taking, then what costs money, then what takes work with a rod or a pickaxe. Between two of a kind
/// it's the nearest that has enough by itself, or else the nearest; between shops, the cheapest.
/// </summary>
public static class SourcePlan
{
    public const int NoEnd = int.MaxValue;

    /// <summary>The offers from best to worst, by their place in the list. The ones that can't be used now come after all that can.</summary>
    public static List<int> Order(IReadOnlyList<Offer> offers, int missing)
    {
        var order = new List<int>(offers.Count);
        for (int i = 0; i < offers.Count; i++)
        {
            if (offers[i].Count > 0)
                order.Add(i);
        }
        order.Sort((a, b) => Compare(offers[a], offers[b], missing) is int by and not 0 ? by : a.CompareTo(b));
        return order;
    }

    private static int Compare(Offer a, Offer b, int missing)
    {
        if (a.Usable != b.Usable)
            return a.Usable ? -1 : 1;
        if (a.Kind != b.Kind)
            return a.Kind.CompareTo(b.Kind);
        if (a.Kind == SourceKind.Shop && a.Price != b.Price)
            return a.Price.CompareTo(b.Price);
        bool enough = a.Count >= missing;
        if (enough != b.Count >= missing)
            return enough ? -1 : 1;
        return a.Distance.CompareTo(b.Distance);
    }

    /// <summary>
    /// Where to go, in order, to have <paramref name="missing"/> more. Shops only sell what the money still
    /// covers. The plan may come up short; <see cref="Covered"/> says how many it gets.
    /// </summary>
    /// <param name="money">What the player has to spend.</param>
    /// <param name="mayBuy">Whether shops count at all.</param>
    public static List<SourceStop> Plan(int missing, IReadOnlyList<Offer> offers, int money, bool mayBuy = true)
    {
        var stops = new List<SourceStop>();
        var used = new HashSet<int>();
        while (missing > 0)
        {
            // (Which of a kind is best goes by how many are still missing, so it's asked again after every stop.)
            bool found = false;
            foreach (int index in Order(offers, missing))
            {
                Offer offer = offers[index];
                if (!offer.Usable)
                    break;
                if (used.Contains(index) || (offer.Kind == SourceKind.Shop && !mayBuy))
                    continue;
                int count = Math.Min(missing, offer.Count);
                if (offer.Kind == SourceKind.Shop)
                    count = Math.Min(count, Affordable(offer.Price, money));
                if (count <= 0)
                    continue;
                if (offer.Kind == SourceKind.Shop)
                    money -= count * offer.Price;
                used.Add(index);
                stops.Add(new SourceStop(index, count));
                missing -= count;
                found = true;
                break;
            }
            if (!found)
                break;
        }
        return stops;
    }

    /// <summary>How many the money buys.</summary>
    public static int Affordable(int price, int money) => price <= 0 ? NoEnd : Math.Max(0, money) / price;

    /// <summary>How many a plan gets in all.</summary>
    public static int Covered(IReadOnlyList<SourceStop> stops)
    {
        int count = 0;
        foreach (SourceStop stop in stops)
            count += stop.Count;
        return count;
    }
}
