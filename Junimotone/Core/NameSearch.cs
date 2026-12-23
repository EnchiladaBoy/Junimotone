using System;
using System.Collections.Generic;

namespace Junimotone.Core;

/// <summary>Finds items by what the player types: the name itself first, then names that begin with it, then ones with a word that does, then ones that have it anywhere.</summary>
public static class NameSearch
{
    /// <summary>How well a name fits what was typed: 0 is the name itself, higher is worse, -1 is not at all.</summary>
    public static int Rank(string typed, string name)
    {
        typed = typed.Trim();
        if (typed.Length == 0)
            return -1;
        int at = name.IndexOf(typed, StringComparison.CurrentCultureIgnoreCase);
        if (at < 0)
            return AllWords(typed, name) ? 4 : -1;
        if (at == 0)
            return name.Length == typed.Length ? 0 : 1;
        for (; at > 0; at = at + 1 < name.Length ? name.IndexOf(typed, at + 1, StringComparison.CurrentCultureIgnoreCase) : -1)
        {
            if (!char.IsLetterOrDigit(name[at - 1]))
                return 2;
        }
        return 3;
    }

    /// <summary>Whether every word typed is somewhere in the name ("ore gold" finds Gold Ore).</summary>
    private static bool AllWords(string typed, string name)
    {
        string[] words = typed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length > 1 && Array.TrueForAll(words, word => name.Contains(word, StringComparison.CurrentCultureIgnoreCase));
    }

    /// <summary>The names that fit, best first (by name between equals), and no more than <paramref name="most"/>.</summary>
    public static List<int> Find(string typed, IReadOnlyList<string> names, int most)
    {
        var found = new List<(int Rank, int Index)>();
        for (int i = 0; i < names.Count; i++)
        {
            int rank = Rank(typed, names[i]);
            if (rank >= 0)
                found.Add((rank, i));
        }
        found.Sort((a, b) => a.Rank != b.Rank ? a.Rank.CompareTo(b.Rank)
            : string.Compare(names[a.Index], names[b.Index], StringComparison.CurrentCultureIgnoreCase) is int by and not 0 ? by : a.Index.CompareTo(b.Index));
        var best = new List<int>();
        for (int i = 0; i < found.Count && i < most; i++)
            best.Add(found[i].Index);
        return best;
    }
}
