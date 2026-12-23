using System;
using System.Collections.Generic;
using System.Globalization;

namespace Junimotone.Core;

/// <summary>One thing a bundle takes.</summary>
/// <param name="Id">The item's number or ID; a negative number is a kind of item (-5 is any egg), and -1 is money.</param>
/// <param name="Quality">The least quality that counts (0 = any, 1 silver, 2 gold, 4 iridium).</param>
/// <param name="Index">Its place in the bundle.</param>
public readonly record struct BundleItem(string Id, int Count, int Quality, int Index)
{
    /// <summary>The kind of item asked for, or 0 for one particular item.</summary>
    public int Category => int.TryParse(Id, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) && number < 0 ? number : 0;

    /// <summary>It's money that's asked for (the vault).</summary>
    public bool IsMoney => Category == -1;
}

/// <summary>A Community Center bundle, read from the game's one line of text for it.</summary>
public sealed class BundleNeeds
{
    public string Name = "";
    public readonly List<BundleItem> Items = new();

    /// <summary>How many of the things have to be handed in (often fewer than are listed).</summary>
    public int Slots;

    /// <summary>
    /// Read a bundle: "name/reward/id count quality id count quality.../color/slots/sheet/name in the
    /// player's language". Null if it isn't one.
    /// </summary>
    public static BundleNeeds? Parse(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return null;
        string[] parts = text.Split('/');
        if (parts.Length < 3)
            return null;
        var bundle = new BundleNeeds { Name = parts.Length > 6 && parts[6].Trim().Length > 0 ? parts[6].Trim() : parts[0].Trim() };
        string[] words = parts[2].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i + 2 < words.Length; i += 3)
        {
            if (!int.TryParse(words[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int count) || !int.TryParse(words[i + 2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int quality))
                return null;
            bundle.Items.Add(new BundleItem(words[i], Math.Max(1, count), quality, i / 3));
        }
        if (bundle.Items.Count == 0)
            return null;
        bundle.Slots = parts.Length > 4 && int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out int slots) && slots > 0 ? Math.Min(slots, bundle.Items.Count) : bundle.Items.Count;
        return bundle;
    }

    /// <summary>What can still be handed in. Empty once the bundle is complete.</summary>
    /// <param name="done">Which of the things have been, by their place in the bundle.</param>
    /// <param name="open">How many more have to be.</param>
    public List<BundleItem> Missing(IReadOnlyList<bool> done, out int open)
    {
        int handed = 0;
        var left = new List<BundleItem>();
        foreach (BundleItem item in Items)
        {
            if (item.Index < done.Count && done[item.Index])
                handed++;
            else
                left.Add(item);
        }
        open = Math.Max(0, Slots - handed);
        if (open == 0)
            left.Clear();
        return left;
    }
}
