using System;
using System.Collections.Generic;
using System.Globalization;

namespace Junimotone.Core;

/// <summary>What the game's own line of text about a fish says: when it bites and for whom.</summary>
public sealed class FishFacts
{
    /// <summary>Caught in a crab pot, not with a rod.</summary>
    public bool ByPot;

    /// <summary>When it bites: from one time up to another, as the game writes them (600, 1900).</summary>
    public readonly List<(int From, int To)> Hours = new();

    /// <summary>"sunny", "rainy" or "both".</summary>
    public string Weather = "both";
    public int Level;
    public int Difficulty;

    /// <summary>Read a fish's line. Null if it can't be read.</summary>
    public static FishFacts? Parse(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return null;
        string[] parts = text.Split('/');
        if (parts.Length > 1 && parts[1] == "trap")
            return new FishFacts { ByPot = true };
        if (parts.Length < 13)
            return null;
        var fish = new FishFacts { Weather = parts[7] };
        if (!Number(parts[1], out fish.Difficulty) || !Number(parts[12], out fish.Level))
            return null;
        string[] times = parts[5].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i + 1 < times.Length; i += 2)
        {
            if (!Number(times[i], out int from) || !Number(times[i + 1], out int to))
                return null;
            fish.Hours.Add((from, to));
        }
        return fish;
    }

    private static bool Number(string text, out int number) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out number);

    public bool BitesAt(int time) => Hours.Exists(span => time >= span.From && time < span.To);

    public bool BitesIn(bool rain) => Weather switch
    {
        "rainy" => rain,
        "sunny" => !rain,
        _ => true,
    };

    /// <summary>The next time today it starts biting after a time, or 0 if it doesn't any more.</summary>
    public int NextAfter(int time)
    {
        int next = 0;
        foreach ((int from, _) in Hours)
        {
            if (from > time && (next == 0 || from < next))
                next = from;
        }
        return next;
    }

    /// <summary>When it stops biting, if it bites at a time; 2600 for a fish that bites into the night.</summary>
    public int Until(int time)
    {
        int until = 0;
        foreach ((int from, int to) in Hours)
        {
            if (time >= from && time < to)
                until = Math.Max(until, to);
        }
        return until;
    }
}
