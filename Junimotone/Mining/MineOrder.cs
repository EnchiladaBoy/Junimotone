using System;
using System.Linq;
using Junimotone.Core;
using StardewValley;

namespace Junimotone.Mining;

/// <summary>
/// What a descent has been sent for: one thing, on certain floors, until there's enough of it. The floors
/// above those are only passed through; on them everything that gives it is taken before going on down.
/// </summary>
internal sealed class MineOrder
{
    /// <summary>The item, by its qualified ID, and one of it.</summary>
    public string Item { get; init; } = "";
    public Item Sample { get; init; } = null!;

    /// <summary>Where it is, and what has to be done for it.</summary>
    public MineGood Good { get; init; } = null!;

    /// <summary>Whether there's enough.</summary>
    public Func<bool> Enough { get; init; } = () => false;

    public bool WantsRock(string rock) => Good.AnyRock || Good.Rocks.Contains(rock);

    /// <summary>The player's own settings for a descent, with what the order asks for in the place of what they collect otherwise.</summary>
    public MiningSettings Settings(MiningSettings own, int floor)
    {
        MiningSettings settings = own.Copy();
        bool there = floor >= Good.From && floor <= Good.To;
        settings.EachFloor = there ? EachFloor.ClearIt : EachFloor.GoDown;
        // (Below its floors there's no more of it.)
        settings.StopAtFloor = Good.To < 120 ? Good.To + 1 : 0;
        settings.HuntMonsters = there && Good.Hunt;
        settings.PickUpItems = true;
        // (The carts are full of it.)
        settings.OpenChests |= Item == "(O)382";
        return settings;
    }
}
