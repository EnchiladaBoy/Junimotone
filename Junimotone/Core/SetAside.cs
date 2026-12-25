using System;
using System.Collections.Generic;

namespace Junimotone.Core;

/// <summary>
/// What's been set aside for one quest, so that it isn't counted a second time for the next: with one
/// amethyst in the backpack and two people waiting for one, one more has to come from somewhere.
/// </summary>
public sealed class SetAside
{
    private readonly Dictionary<object, int> taken = new(ReferenceEqualityComparer.Instance);

    /// <summary>What everything set aside so far costs.</summary>
    public long Spent { get; private set; }

    /// <summary>How many of a thing (a stack, a crop) nobody has been promised yet.</summary>
    /// <param name="have">How many there are in all.</param>
    public int Left(object thing, int have) => Math.Max(0, have - taken.GetValueOrDefault(thing));

    /// <summary>Set some of a thing aside, no more than there are left. Returns how many that was.</summary>
    public int Take(object thing, int have, int want)
    {
        int got = Math.Clamp(want, 0, Left(thing, have));
        if (got > 0)
            taken[thing] = taken.GetValueOrDefault(thing) + got;
        return got;
    }

    public void Pay(long money) => Spent += money;

    /// <summary>What's left of the player's money.</summary>
    public int MoneyLeft(int money) => (int)Math.Max(0, money - Spent);
}
