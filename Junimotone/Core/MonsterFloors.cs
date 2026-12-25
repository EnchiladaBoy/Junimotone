using System;
using System.Collections.Generic;

namespace Junimotone.Core;

/// <summary>
/// Where in the Mines each monster is met often enough to be worth being sent after, by the game's own name
/// for it. (What the Skull Cavern and the volcano have isn't here: there's no way there on foot. Nor are duggies:
/// they come up out of the ground where they like, and there's nothing to go up to.)
/// </summary>
public static class MonsterFloors
{
    private static MineGood On(int from, int to, string what) => new(from, to, Array.Empty<string>(), AnyRock: false, Hunt: true, what);

    private static readonly Dictionary<string, MineGood> Floors = new(StringComparer.Ordinal)
    {
        ["Green Slime"] = On(1, 29, "slimes"),
        ["Bug"] = On(1, 29, "bugs"),
        ["Rock Crab"] = On(1, 29, "rock crabs"),
        ["Grub"] = On(16, 29, "grubs"),
        ["Fly"] = On(16, 29, "flies"),
        ["Stone Golem"] = On(31, 39, "stone golems"),
        ["Frost Jelly"] = On(41, 69, "frost slimes"),
        ["Dust Spirit"] = On(41, 69, "dust sprites"),
        // (Any of them will do: the frost bats' floors have the most.)
        ["Bat"] = On(41, 69, "bats"),
        ["Frost Bat"] = On(41, 69, "frost bats"),
        ["Ghost"] = On(51, 69, "ghosts"),
        ["Skeleton"] = On(71, 79, "skeletons"),
        ["Sludge"] = On(81, 119, "red slimes"),
        ["Lava Crab"] = On(81, 119, "lava crabs"),
        ["Metal Head"] = On(81, 119, "metal heads"),
        ["Shadow Brute"] = On(81, 119, "shadow brutes"),
        ["Shadow Shaman"] = On(81, 119, "shadow shamans"),
        ["Squid Kid"] = On(91, 119, "squid kids"),
    };

    /// <summary>Where a monster is met, or null if it isn't in the Mines.</summary>
    public static MineGood? Find(string monster) => Floors.GetValueOrDefault(monster);

    /// <summary>Every monster with an entry.</summary>
    public static IEnumerable<string> All => Floors.Keys;

    /// <summary>
    /// Whether a monster that was met counts as the one that's wanted. The game goes by part of the name, so a
    /// Frost Bat is a Bat. (For the Adventurer's Guild's ten slimes any colour will do.)
    /// </summary>
    public static bool Counts(string met, string wanted, bool anySlime = false) =>
        met.Contains(wanted, StringComparison.Ordinal)
        || (anySlime && (met.Contains("Slime", StringComparison.Ordinal) || met.Contains("Jelly", StringComparison.Ordinal) || met.Contains("Sludge", StringComparison.Ordinal)));
}
