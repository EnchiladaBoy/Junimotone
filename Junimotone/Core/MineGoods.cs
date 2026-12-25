using System;
using System.Collections.Generic;

namespace Junimotone.Core;

/// <summary>Where in the mines an item is found, and what has to be done to get it.</summary>
/// <param name="From">The first floor worth looking on.</param>
/// <param name="To">The last one.</param>
/// <param name="Rocks">The game's IDs for the rocks that hold it (none for something a monster drops or that lies about).</param>
/// <param name="AnyRock">Every rock gives it (stone).</param>
/// <param name="Hunt">Monsters drop it: go after them.</param>
/// <param name="How">For the player: what it comes from.</param>
public sealed record MineGood(int From, int To, string[] Rocks, bool AnyRock, bool Hunt, string How);

/// <summary>
/// What the Mines have and where: the ores and gems by the floors whose rocks hold them, and what the
/// monsters of each stretch drop. Only what turns up often enough to be worth being sent for.
/// </summary>
public static class MineGoods
{
    private static readonly string[] None = Array.Empty<string>();

    /// <summary>By qualified item ID. (The rocks' IDs are the ones the game's own floors are made with.)</summary>
    private static readonly Dictionary<string, MineGood> Goods = new(StringComparer.Ordinal)
    {
        ["(O)390"] = new(1, 39, None, AnyRock: true, Hunt: false, "any rock"),
        ["(O)378"] = new(2, 39, new[] { "751", "849" }, false, false, "copper nodes"),
        ["(O)380"] = new(41, 79, new[] { "290", "850" }, false, false, "iron nodes"),
        ["(O)384"] = new(81, 119, new[] { "764" }, false, false, "gold nodes"),
        ["(O)382"] = new(41, 79, new[] { "BasicCoalNode0", "BasicCoalNode1", "VolcanoCoalNode0", "VolcanoCoalNode1" }, false, Hunt: true, "dust sprites and coal carts"),
        ["(O)535"] = new(1, 39, new[] { "75" }, true, false, "rocks"),
        ["(O)536"] = new(41, 79, new[] { "76" }, true, false, "rocks"),
        ["(O)537"] = new(81, 119, new[] { "77" }, true, false, "rocks"),
        ["(O)66"] = new(1, 39, new[] { "8" }, false, false, "amethyst nodes"),
        ["(O)68"] = new(1, 39, new[] { "10" }, false, false, "topaz nodes"),
        ["(O)70"] = new(41, 79, new[] { "6" }, false, false, "jade nodes"),
        ["(O)62"] = new(41, 79, new[] { "14" }, false, false, "aquamarine nodes"),
        ["(O)64"] = new(81, 119, new[] { "4" }, false, false, "ruby nodes"),
        ["(O)60"] = new(81, 119, new[] { "12" }, false, false, "emerald nodes"),
        ["(O)72"] = new(81, 119, new[] { "2" }, false, false, "diamond nodes"),
        // Lying on the floors.
        ["(O)80"] = new(1, 39, None, false, false, "the ground"),
        ["(O)86"] = new(1, 39, None, false, false, "the ground"),
        ["(O)84"] = new(41, 79, None, false, false, "the ground"),
        ["(O)82"] = new(81, 119, None, false, false, "the ground"),
        ["(O)420"] = new(21, 39, None, false, false, "the ground"),
        ["(O)422"] = new(81, 119, None, false, false, "the ground"),
        // Dropped by what lives there.
        ["(O)766"] = new(1, 29, None, false, true, "slimes"),
        ["(O)684"] = new(6, 29, None, false, true, "bugs, grubs and flies"),
        ["(O)767"] = new(31, 69, None, false, true, "bats"),
        ["(O)881"] = new(71, 79, None, false, true, "skeletons"),
        ["(O)769"] = new(81, 119, None, false, true, "shadow people"),
        ["(O)768"] = new(81, 119, None, false, true, "metal heads and squid kids"),
        ["(O)814"] = new(91, 119, None, false, true, "squid kids"),
    };

    /// <summary>Where an item is found, or null if the mines aren't the place to look.</summary>
    public static MineGood? Find(string itemId) => Goods.GetValueOrDefault(itemId);

    /// <summary>Every item with an entry.</summary>
    public static IEnumerable<string> All => Goods.Keys;

    /// <summary>How many floors it's worth walking down from the elevator's last stop to the first that has the item.</summary>
    public const int WalkDown = 5;

    /// <summary>
    /// The floor to have the elevator stop at, given the deepest one reached: the last stop above the item's
    /// floors, or 0 for going in at the top. -1 if the floors that have it are still too far down.
    /// </summary>
    /// <param name="onFoot">Walk down however far the elevator doesn't go yet: getting there is what it's for.</param>
    public static int Elevator(MineGood good, int deepest, bool onFoot = false)
    {
        int first = Math.Max(0, good.From - 1) / 5 * 5, stop = Math.Min(first, Math.Clamp(deepest, 0, 120) / 5 * 5);
        return first - stop > WalkDown && !onFoot ? -1 : stop;
    }
}
