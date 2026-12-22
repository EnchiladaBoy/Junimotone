using System;
using System.Collections.Generic;

namespace Junimotone.Core;

/// <summary>What a fertilizer does.</summary>
public enum FertilizerFamily
{
    /// <summary>Better crops (Basic, Quality and Deluxe Fertilizer).</summary>
    Quality,

    /// <summary>Faster growth (Speed-Gro).</summary>
    Speed,

    /// <summary>The soil may stay wet overnight (Retaining Soil).</summary>
    Water,

    /// <summary>One another mod adds: nothing is known about it.</summary>
    Unknown,
}

/// <summary>Which fertilizer to use first, when there's more than one kind.</summary>
public enum FertilizerFirst
{
    /// <summary>The one that does this crop the most good.</summary>
    Best,
    Quality,
    Speed,
    Water,
}

/// <summary>What's to be fertilized.</summary>
public sealed class CropOutlook
{
    /// <summary>The days in each stage of its growth, from the seed to the last one before it's ripe, with nothing to hurry it.</summary>
    public IReadOnlyList<int> Stages = Array.Empty<int>();

    /// <summary>The stage it's in and how many days it has been in it (0 and 0 for a seed about to be planted).</summary>
    public int Stage, Day;

    /// <summary>Days between pickings of a crop that grows back, or 0 for one that's picked once.</summary>
    public int Regrow;

    /// <summary>Days until the season that ends it, counted from today, or a negative number if none does.</summary>
    public int DaysLeft = -1;

    /// <summary>What hurries it already (a farmer who's an agriculturist, rice beside water).</summary>
    public float Hurry;

    /// <summary>Whether a sprinkler waters it, so soil that holds water is no use to it.</summary>
    public bool Sprinkled;

    /// <summary>It's in the ground already.</summary>
    public bool Growing;
}

/// <summary>
/// Which fertilizer to put under which crop. Speed-Gro is worth it when it brings one more picking before
/// the season ends, or gets a crop ripe that otherwise wouldn't be; if it doesn't, better crops are, and
/// then faster ones; soil that stays wet only helps where no sprinkler reaches. No game types, so it can
/// be tested on its own.
/// </summary>
public static class FertilizerPlan
{
    /// <summary>What the game's own fertilizers do, how strongly, and by how much a Speed-Gro hurries a crop.</summary>
    public static (FertilizerFamily Family, int Level, float Speed) Known(string id) => id switch
    {
        "(O)368" => (FertilizerFamily.Quality, 1, 0f),
        "(O)369" => (FertilizerFamily.Quality, 2, 0f),
        "(O)919" => (FertilizerFamily.Quality, 3, 0f),
        "(O)465" => (FertilizerFamily.Speed, 1, 0.1f),
        "(O)466" => (FertilizerFamily.Speed, 2, 0.25f),
        "(O)918" => (FertilizerFamily.Speed, 3, 0.33f),
        "(O)370" => (FertilizerFamily.Water, 1, 0f),
        "(O)371" => (FertilizerFamily.Water, 2, 0f),
        "(O)920" => (FertilizerFamily.Water, 3, 0f),
        _ => (FertilizerFamily.Unknown, 0, 0f),
    };

    /// <summary>
    /// Days until a crop is ripe if it's watered every day (the game's own sums: the days saved are taken
    /// off the stages one at a time, first to last, going round at most three times, and a first stage of one
    /// day is left alone).
    /// </summary>
    public static int DaysToRipe(IReadOnlyList<int> stages, int stage, int day, float hurry)
    {
        int[] days = new int[stages.Count];
        int sum = 0;
        for (int i = 0; i < days.Length; i++)
        {
            days[i] = stages[i];
            sum += days[i];
        }
        int save = hurry > 0f ? (int)Math.Ceiling(sum * hurry) : 0;
        for (int round = 0; save > 0 && round < 3; round++)
        {
            for (int i = 0; i < days.Length && save > 0; i++)
            {
                if ((i > 0 || days[i] > 1) && days[i] > 0)
                {
                    days[i]--;
                    save--;
                }
            }
        }
        if (stage >= days.Length)
            return 0;
        // (A stage that's over already still takes a night to move on from.)
        int left = Math.Max(1, days[stage] - day);
        for (int i = stage + 1; i < days.Length; i++)
            left += days[i];
        return left;
    }

    /// <summary>How often it will be picked before its season ends. (With no end in sight, once is as good as any number.)</summary>
    public static int Pickings(CropOutlook crop, float speed)
    {
        int ripe = DaysToRipe(crop.Stages, crop.Stage, crop.Day, crop.Hurry + speed);
        if (crop.DaysLeft < 0)
            return 1;
        if (ripe > crop.DaysLeft)
            return 0;
        return crop.Regrow > 0 ? 1 + (crop.DaysLeft - ripe) / crop.Regrow : 1;
    }

    /// <summary>The fertilizer to use, or null if none of them would do any good.</summary>
    /// <param name="stock">What there is to choose from, by ID.</param>
    public static string? Choose(IReadOnlyList<string> stock, CropOutlook crop, FertilizerFirst first)
    {
        string? Strongest(FertilizerFamily family)
        {
            string? best = null;
            int level = 0;
            foreach (string id in stock)
            {
                (FertilizerFamily kind, int strength, float speed) = Known(id);
                if (kind != family || strength <= level || !Helps(kind, strength, speed, crop))
                    continue;
                best = id;
                level = strength;
            }
            return best;
        }

        // The mildest Speed-Gro that brings the most pickings, if that's more than without.
        string? ForMorePickings()
        {
            string? best = null;
            int most = Pickings(crop, 0f), level = 0;
            foreach (string id in stock)
            {
                (FertilizerFamily kind, int strength, float speed) = Known(id);
                if (kind != FertilizerFamily.Speed)
                    continue;
                int pickings = Pickings(crop, speed);
                if (pickings > most || (best is not null && pickings == most && strength < level))
                {
                    best = id;
                    most = pickings;
                    level = strength;
                }
            }
            return best;
        }

        string? better = Strongest(FertilizerFamily.Quality), faster = Strongest(FertilizerFamily.Speed), wetter = Strongest(FertilizerFamily.Water);
        string? chosen = first switch
        {
            FertilizerFirst.Quality => better ?? ForMorePickings() ?? faster ?? wetter,
            FertilizerFirst.Speed => faster ?? better ?? wetter,
            FertilizerFirst.Water => wetter ?? ForMorePickings() ?? better ?? faster,
            _ => ForMorePickings() ?? better ?? faster ?? wetter,
        };
        if (chosen is null && !crop.Growing)
        {
            // (Whatever another mod's fertilizer does, it's put down before planting.)
            foreach (string id in stock)
            {
                if (Known(id).Family == FertilizerFamily.Unknown)
                    return id;
            }
        }
        return chosen;
    }

    private static bool Helps(FertilizerFamily family, int strength, float speed, CropOutlook crop) => family switch
    {
        // (The game takes Basic and Quality Fertilizer only until the seed sprouts, and Deluxe at any time.)
        FertilizerFamily.Quality => !crop.Growing || crop.Stage == 0 || strength >= 3,
        FertilizerFamily.Speed => DaysToRipe(crop.Stages, crop.Stage, crop.Day, crop.Hurry + speed) < DaysToRipe(crop.Stages, crop.Stage, crop.Day, crop.Hurry),
        FertilizerFamily.Water => !crop.Sprinkled,
        _ => false,
    };
}
