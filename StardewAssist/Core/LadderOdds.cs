using System;
using System.Collections.Generic;

namespace StardewAssist.Core;

/// <summary>What decides whether a broken rock uncovers the ladder, apart from the rock's own roll.</summary>
/// <param name="StonesLeft">The floor's count of rocks still standing (the game's own number).</param>
/// <param name="LuckLevel">The player's luck level (from food and rings).</param>
/// <param name="DailyLuck">The day's luck, as the game counts it for this player.</param>
/// <param name="NoMonsters">No monsters are left on the floor.</param>
/// <param name="StatueBuff">The player has the dwarf statue's ladder blessing.</param>
public readonly record struct LadderLuck(int StonesLeft, int LuckLevel, double DailyLuck, bool NoMonsters, bool StatueBuff);

/// <summary>
/// The game's rule for ladders under rocks (<c>MineShaft.checkStoneForItems</c>). Every rock has a fixed
/// roll between 0 and 1 for the day. When a rock breaks, the floor's rock count drops by one, and the ladder
/// appears if that was the last rock or the roll is under a chance that grows as rocks run out. So a rock
/// that gives nothing now may give the ladder once enough others are gone.
/// </summary>
public static class LadderOdds
{
    /// <summary>The chance a rock is rolled against when <paramref name="stonesAfter"/> rocks will be left once it breaks.</summary>
    public static double Chance(int stonesAfter, in LadderLuck luck)
    {
        double chance = 0.02 + 1.0 / Math.Max(1, stonesAfter) + luck.LuckLevel / 100.0 + luck.DailyLuck / 5.0;
        if (luck.NoMonsters)
            chance += 0.04;
        if (luck.StatueBuff)
            chance *= 1.25;
        return chance;
    }

    /// <summary>Whether breaking a rock with this roll right now uncovers the ladder.</summary>
    public static bool Gives(double roll, in LadderLuck luck)
    {
        int after = luck.StonesLeft - 1;
        return after == 0 || roll < Chance(after, luck);
    }

    /// <summary>How many other rocks have to be broken first before this one uncovers the ladder (0 = it does now).</summary>
    public static int RocksFirst(double roll, in LadderLuck luck)
    {
        for (int first = 0; first < luck.StonesLeft; first++)
        {
            if (Gives(roll, luck with { StonesLeft = luck.StonesLeft - first }))
                return first;
        }
        // The count has run out (or was never right): from here every rock is rolled against more than 1.
        return Math.Max(0, luck.StonesLeft - 1);
    }
}

/// <summary>A rock that could be broken on the way to the ladder.</summary>
/// <param name="Cost">Walking there and breaking it, with everything cleared on the way (infinity if out of reach).</param>
/// <param name="Work">Breaking it alone, in the same unit.</param>
/// <param name="ClearedOnTheWay">How many other rocks get broken on the way to it.</param>
/// <param name="RocksFirst">How many other rocks must be gone before it uncovers the ladder.</param>
public readonly record struct RockOption(float Cost, float Work, int ClearedOnTheWay, int RocksFirst);

/// <summary>Which rock to break next to get a ladder for the least walking and swinging.</summary>
public static class LadderPlan
{
    /// <summary>Walking between rocks that are broken only to bring the count down, per rock, in tiles.</summary>
    private const float FillerWalk = 1.5f;

    /// <summary>
    /// Pick the next rock to break. <paramref name="goal"/> is the rock expected to uncover the ladder;
    /// the return value is the rock to break now, which is the goal itself once enough others are gone
    /// (or will be broken on the way to it), and otherwise the nearest other rock. Returns -1 when no rock
    /// can be reached.
    /// </summary>
    public static int Next(IReadOnlyList<RockOption> rocks, out int goal, out float estimate)
    {
        goal = -1;
        estimate = float.PositiveInfinity;
        if (rocks.Count == 0)
            return -1;

        // The work of the cheapest rocks, to price the ones broken only to bring the count down.
        works.Clear();
        for (int i = 0; i < rocks.Count; i++)
        {
            if (float.IsFinite(rocks[i].Cost))
                works.Add(rocks[i].Work);
        }
        if (works.Count == 0)
            return -1;
        works.Sort();

        for (int i = 0; i < rocks.Count; i++)
        {
            RockOption rock = rocks[i];
            if (!float.IsFinite(rock.Cost))
                continue;
            int extra = Math.Max(0, rock.RocksFirst - rock.ClearedOnTheWay);
            if (extra > works.Count - 1)
                continue;   // not enough other rocks in reach to bring the count down that far
            float total = rock.Cost;
            for (int n = 0; n < extra; n++)
                total += works[n] + FillerWalk;
            if (total < estimate)
            {
                estimate = total;
                goal = i;
            }
        }

        if (goal < 0)
        {
            // Nothing in reach can be made to give the ladder by the numbers: just break the nearest.
            return Nearest(rocks, except: -1);
        }
        if (rocks[goal].RocksFirst <= rocks[goal].ClearedOnTheWay)
            return goal;
        int filler = Nearest(rocks, except: goal);
        return filler >= 0 ? filler : goal;
    }

    private static readonly List<float> works = new();

    private static int Nearest(IReadOnlyList<RockOption> rocks, int except)
    {
        int pick = -1;
        float best = float.PositiveInfinity;
        for (int i = 0; i < rocks.Count; i++)
        {
            if (i != except && rocks[i].Cost < best)
            {
                best = rocks[i].Cost;
                pick = i;
            }
        }
        return pick;
    }
}
