using System;
using System.Collections.Generic;

namespace Junimotone.Core;

/// <summary>What sort of thing a rock in the mines holds.</summary>
public enum RockHolds
{
    /// <summary>Nothing of its own: a plain rock.</summary>
    Nothing,
    Ore,
    Gem,
    Geode,
}

/// <summary>The stretches of the mines, by what the game puts in their rocks.</summary>
[Flags]
public enum MineStretch
{
    None = 0,

    /// <summary>Floors 1 to 39.</summary>
    Upper = 1,

    /// <summary>Floors 40 to 79.</summary>
    Frozen = 2,

    /// <summary>Floors 80 to 120.</summary>
    Lava = 4,

    /// <summary>The Skull Cavern.</summary>
    Skull = 8,
}

/// <summary>
/// The rocks that hold something, by the game's own IDs: what comes out of each (<c>GameLocation.breakStone</c>)
/// and where the game puts them (<c>MineShaft.createLitterObject</c>, <c>getAppropriateOre</c>). No game types, so
/// it can be tested on its own.
/// </summary>
public static class MineRocks
{
    /// <summary>How many floors further down still count as "here": what's on them is a few minutes away.</summary>
    public const int NextFloors = 5;

    private const string Copper = "(O)378", Iron = "(O)380", Gold = "(O)384", Iridium = "(O)386", Radioactive = "(O)909", Coal = "(O)382";
    private const string Amethyst = "(O)66", Topaz = "(O)68", Jade = "(O)70", Aquamarine = "(O)62", Emerald = "(O)60", Ruby = "(O)64", Diamond = "(O)72";

    /// <param name="Gives">What comes out. More than one: either of them.</param>
    /// <param name="Where">Where it's common enough to go on down for. (None for the ones that are a stroke of luck, or that only other places have.)</param>
    /// <param name="Hard">Only on the floors made harder (Mr. Qi's, or the Shrine of Challenge).</param>
    private sealed record Rock(RockHolds Holds, string[] Gives, MineStretch Where, bool Hard = false);

    private static readonly Dictionary<string, Rock> Rocks = new(StringComparer.Ordinal)
    {
        ["751"] = new(RockHolds.Ore, new[] { Copper }, MineStretch.Upper | MineStretch.Frozen | MineStretch.Skull),
        ["849"] = new(RockHolds.Ore, new[] { Copper }, MineStretch.Upper),
        ["290"] = new(RockHolds.Ore, new[] { Iron }, MineStretch.Frozen | MineStretch.Skull),
        ["850"] = new(RockHolds.Ore, new[] { Iron }, MineStretch.Frozen),
        ["764"] = new(RockHolds.Ore, new[] { Gold }, MineStretch.Lava | MineStretch.Skull),
        ["VolcanoGoldNode"] = new(RockHolds.Ore, new[] { Gold }, MineStretch.None),
        ["765"] = new(RockHolds.Ore, new[] { Iridium }, MineStretch.Skull),
        ["95"] = new(RockHolds.Ore, new[] { Radioactive }, MineStretch.Upper | MineStretch.Frozen | MineStretch.Lava | MineStretch.Skull, Hard: true),
        ["BasicCoalNode0"] = new(RockHolds.Ore, new[] { Coal }, MineStretch.None),
        ["BasicCoalNode1"] = new(RockHolds.Ore, new[] { Coal }, MineStretch.None),
        ["VolcanoCoalNode0"] = new(RockHolds.Ore, new[] { Coal }, MineStretch.None),
        ["VolcanoCoalNode1"] = new(RockHolds.Ore, new[] { Coal }, MineStretch.None),

        ["8"] = new(RockHolds.Gem, new[] { Amethyst }, MineStretch.Upper | MineStretch.Frozen | MineStretch.Lava | MineStretch.Skull),
        ["10"] = new(RockHolds.Gem, new[] { Topaz }, MineStretch.Upper | MineStretch.Frozen | MineStretch.Lava | MineStretch.Skull),
        ["6"] = new(RockHolds.Gem, new[] { Jade }, MineStretch.Frozen | MineStretch.Lava | MineStretch.Skull),
        ["14"] = new(RockHolds.Gem, new[] { Aquamarine }, MineStretch.Frozen | MineStretch.Lava | MineStretch.Skull),
        ["12"] = new(RockHolds.Gem, new[] { Emerald }, MineStretch.Lava | MineStretch.Skull),
        ["4"] = new(RockHolds.Gem, new[] { Ruby }, MineStretch.Lava | MineStretch.Skull),
        ["2"] = new(RockHolds.Gem, new[] { Diamond }, MineStretch.Lava | MineStretch.Skull),
        // The gem node is any of the seven; the mystic stone has iridium and gold in it.
        ["44"] = new(RockHolds.Gem, new[] { Amethyst, Topaz, Jade, Aquamarine, Emerald, Ruby, Diamond }, MineStretch.None),
        ["46"] = new(RockHolds.Gem, new[] { Iridium, Gold }, MineStretch.None),

        ["75"] = new(RockHolds.Geode, new[] { "(O)535" }, MineStretch.None),
        ["76"] = new(RockHolds.Geode, new[] { "(O)536" }, MineStretch.None),
        ["77"] = new(RockHolds.Geode, new[] { "(O)537" }, MineStretch.None),
        ["819"] = new(RockHolds.Geode, new[] { "(O)749" }, MineStretch.None),
    };

    /// <summary>What sort of thing is in a rock.</summary>
    public static RockHolds Holds(string rock) => Rocks.TryGetValue(rock, out Rock? known) ? known.Holds : RockHolds.Nothing;

    /// <summary>What comes out of a rock, by qualified item ID (any one of these; none for a plain rock).</summary>
    public static IReadOnlyList<string> Gives(string rock) => Rocks.TryGetValue(rock, out Rock? known) ? known.Gives : Array.Empty<string>();

    /// <summary>The stretch a floor is in, by the game's number for it (the Skull Cavern begins at 121).</summary>
    public static MineStretch StretchOf(int floor) => floor switch
    {
        < 1 => MineStretch.None,
        < 40 => MineStretch.Upper,
        < 80 => MineStretch.Frozen,
        <= 120 => MineStretch.Lava,
        _ => MineStretch.Skull,
    };

    /// <summary>
    /// With no empty slot in the backpack: whether there's still something to mine for, which is a kind of rock found
    /// on this floor or the next few whose contents go on a stack that's there already.
    /// </summary>
    /// <param name="hard">The mines are on their harder setting.</param>
    /// <param name="wanted">Whether the player has a sort collected.</param>
    /// <param name="fits">Whether there's room for one of an item.</param>
    public static bool RoomForSome(int floor, bool hard, Func<RockHolds, bool> wanted, Func<string, bool> fits)
    {
        // (The mines end at 120: the Skull Cavern isn't further down.)
        MineStretch near = StretchOf(floor) | StretchOf(floor <= 120 ? Math.Min(120, floor + NextFloors) : floor);
        foreach (Rock rock in Rocks.Values)
        {
            if ((rock.Where & near) == 0 || (rock.Hard && !hard) || !wanted(rock.Holds))
                continue;
            foreach (string item in rock.Gives)
            {
                if (fits(item))
                    return true;
            }
        }
        return false;
    }
}
