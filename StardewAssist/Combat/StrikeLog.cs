using System;
using System.Collections.Generic;
using StardewValley.Monsters;

namespace StardewAssist.Combat;

/// <summary>
/// Notices monsters that swings land on but don't hurt (a crab in its shell, an armoured bug, a mummy that's
/// down), so the assist stops wasting swings on them and stops walking you into them. They're left alone for
/// a while, longer each time, and picked up again the moment a hit does hurt.
/// </summary>
internal sealed class StrikeLog
{
    /// <summary>How many swings in a row may do nothing before the monster is left alone.</summary>
    private const int MaxFails = 3;

    /// <summary>How long after a swing starts its hits have all landed (ticks).</summary>
    private const int SwingTicks = 16;

    /// <summary>How long a monster is left alone the first time (ticks); doubles each time, up to the cap.</summary>
    private const int FirstRest = 300;
    private const int LongestRest = 3600;

    private sealed class Record
    {
        public int Fails;
        public int Rests;
        public int RestUntil;
        public int CheckAt = -1;
        public int HealthBefore;
    }

    private readonly Dictionary<Monster, Record> records = new(ReferenceEqualityComparer.Instance);
    private readonly List<Monster> gone = new();

    public void Clear() => records.Clear();

    /// <summary>A swing that should reach this monster has just started.</summary>
    public void SwungAt(Monster monster, int tick)
    {
        if (!records.TryGetValue(monster, out Record? record))
            records[monster] = record = new Record();
        if (record.CheckAt >= 0)
            return;
        record.CheckAt = tick + SwingTicks;
        record.HealthBefore = monster.Health;
    }

    /// <summary>Whether this monster is being left alone right now.</summary>
    public bool IsResting(Monster monster, int tick) => records.TryGetValue(monster, out Record? record) && tick < record.RestUntil;

    /// <summary>Look at how the swings that have finished turned out. Call once per tick.</summary>
    public void Update(int tick)
    {
        if (records.Count == 0)
            return;
        gone.Clear();
        foreach ((Monster monster, Record record) in records)
        {
            if (monster.Health <= 0 || monster.currentLocation is null)
            {
                gone.Add(monster);
                continue;
            }
            if (record.CheckAt < 0 || tick < record.CheckAt)
                continue;

            record.CheckAt = -1;
            if (monster.Health < record.HealthBefore)
            {
                record.Fails = 0;
                record.Rests = 0;
                record.RestUntil = 0;
            }
            else if (++record.Fails >= MaxFails)
            {
                record.Fails = 0;
                record.RestUntil = tick + Math.Min(LongestRest, FirstRest << Math.Min(record.Rests, 8));
                record.Rests++;
            }
        }
        foreach (Monster monster in gone)
            records.Remove(monster);
    }
}
