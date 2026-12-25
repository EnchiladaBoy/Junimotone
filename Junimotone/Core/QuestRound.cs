using System.Collections.Generic;

namespace Junimotone.Core;

/// <summary>What there is to do next for a quest, from the quickest kind of thing to the longest.</summary>
public enum JobKind
{
    /// <summary>It's all there: hand it over, or go and say so.</summary>
    HandIn,

    /// <summary>Being somewhere is all it takes.</summary>
    Visit,

    /// <summary>Something to pick up, or in a chest.</summary>
    Fetch,

    /// <summary>Something to buy.</summary>
    Shop,

    /// <summary>People to talk to.</summary>
    Greet,

    /// <summary>Something to catch.</summary>
    Fish,

    /// <summary>Something in the mines, or something to kill there.</summary>
    Mine,
}

/// <summary>One quest's next step, as far as choosing goes.</summary>
/// <param name="Distance">How far away it begins, in tiles.</param>
/// <param name="DaysLeft">How many days the quest has left, or -1 if it can wait.</param>
/// <param name="Usable">Whether it can be done right now.</param>
public readonly record struct Job(JobKind Kind, float Distance, int DaysLeft = -1, bool Usable = true);

/// <summary>
/// The order a round of quests is done in. Not planned out beforehand: people move and shops shut, so after
/// every step the next is chosen again. What runs out today goes first; otherwise it's whatever is done
/// soonest, the way there and the work together. So things are handed over in passing, and the mines, which
/// take the rest of the day, come last.
/// </summary>
public static class QuestRound
{
    /// <summary>About how long each kind of thing takes once there, in tiles of walking.</summary>
    public static float Work(JobKind kind) => kind switch
    {
        JobKind.HandIn => 5,
        JobKind.Visit => 5,
        JobKind.Fetch => 30,
        JobKind.Shop => 40,
        JobKind.Greet => 60,
        JobKind.Fish => 600,
        _ => 2000,
    };

    /// <summary>Which to do next, or -1 if none of them can be done now.</summary>
    public static int Next(IReadOnlyList<Job> jobs)
    {
        int best = -1;
        bool bestLast = false;
        float bestCost = float.PositiveInfinity;
        for (int i = 0; i < jobs.Count; i++)
        {
            Job job = jobs[i];
            if (!job.Usable || !float.IsFinite(job.Distance))
                continue;
            // (A quest with one day left is gone tomorrow.)
            bool last = job.DaysLeft is 0 or 1;
            float cost = job.Distance + Work(job.Kind);
            if (best >= 0 && (last == bestLast ? cost >= bestCost : bestLast))
                continue;
            best = i;
            bestLast = last;
            bestCost = cost;
        }
        return best;
    }
}
