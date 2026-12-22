using System;
using System.Collections.Generic;

namespace Junimotone.Core;

/// <summary>What kind of thing a line of a <see cref="FetchList"/> is.</summary>
public enum FetchKind
{
    /// <summary>A tool the work needs and the backpack doesn't have (one is enough).</summary>
    Tool,

    /// <summary>A kind of seed that would grow here.</summary>
    Seed,

    /// <summary>A kind of fertilizer.</summary>
    Fertilizer,

    /// <summary>Sprinklers and scarecrows to put down in the fields.</summary>
    Placed,
}

/// <summary>One thing the chests have that the farm work could use.</summary>
public sealed class FetchRow
{
    /// <summary>The item's ID.</summary>
    public string Id = "";

    /// <summary>What it's called.</summary>
    public string Name = "";

    public FetchKind Kind;

    /// <summary>How many the chests have between them.</summary>
    public int Available;

    /// <summary>How many of the same are in the backpack already.</summary>
    public int Held;

    /// <summary>For something to put down: how many more of it there's a place for than are in the backpack.</summary>
    public int Need;

    /// <summary>It grows on a trellis, which only goes on every other row.</summary>
    public bool Raised;

    /// <summary>Planted today, it may not be ripe before the season that kills it.</summary>
    public bool Late;

    /// <summary>The player has already said no to it today.</summary>
    public bool TurnedDown;

    /// <summary>The player wants it.</summary>
    public bool Ticked;

    /// <summary>How many to take (worked out by <see cref="FetchList.Recount"/>).</summary>
    public int Take;

    /// <summary>It's ticked, but there's no slot left in the backpack for it.</summary>
    public bool NoSlot;
}

/// <summary>
/// What to offer to take out of the chests before the farm work starts, and how many of each: never more
/// than the work has a use for. Seeds share the soil that would otherwise stay empty; fertilizer is
/// counted by the tiles that will be planted; sprinklers and scarecrows by the places there are for them; a
/// tool is one. No game types, so it can be tested on its own.
/// </summary>
public sealed class FetchList
{
    public readonly List<FetchRow> Rows = new();

    /// <summary>Tiles that could take a seed, now or once they've been cleared and dug.</summary>
    public int Soil;

    /// <summary>How many of those tiles could take a trellis crop.</summary>
    public int TrellisSoil;

    /// <summary>Seeds in the backpack that will go into that soil anyway.</summary>
    public int SeedsHeld;

    /// <summary>How many of those tiles have fertilizer in them already.</summary>
    public int Fertilized;

    /// <summary>Fertilizer in the backpack.</summary>
    public int FertilizerHeld;

    /// <summary>Empty slots in the backpack.</summary>
    public int FreeSlots;

    /// <summary>
    /// For a run over several places: what each is short of, in the order they'll be come to. The rows here
    /// are then theirs put together, and how many to take is worked out place by place: what one has taken
    /// isn't there for the next, and a seed is only counted for soil it would grow in.
    /// </summary>
    private readonly List<FetchList> places = new();

    /// <summary>One list out of what several places are short of. (Each has its rows as if it were the only one.)</summary>
    public static FetchList Together(IReadOnlyList<FetchList> places)
    {
        if (places.Count == 1)
            return places[0];
        var whole = new FetchList();
        foreach (FetchList place in places)
        {
            whole.places.Add(place);
            whole.FreeSlots = Math.Max(whole.FreeSlots, place.FreeSlots);
            whole.FertilizerHeld = Math.Max(whole.FertilizerHeld, place.FertilizerHeld);
            whole.Soil += place.Soil;
            whole.TrellisSoil += place.TrellisSoil;
            whole.SeedsHeld += place.SeedsHeld;
            whole.Fertilized += place.Fertilized;
            foreach (FetchRow row in place.Rows)
            {
                FetchRow? same = whole.Rows.Find(other => other.Id == row.Id);
                if (same is null)
                {
                    whole.Rows.Add(new FetchRow
                    {
                        Id = row.Id, Name = row.Name, Kind = row.Kind, Available = row.Available, Held = row.Held, Need = row.Need,
                        Raised = row.Raised, Late = row.Late, TurnedDown = row.TurnedDown,
                    });
                    continue;
                }
                same.Available = Math.Max(same.Available, row.Available);
                same.Held = Math.Max(same.Held, row.Held);
                same.Need += row.Need;
                same.Late &= row.Late;      // (it has time to ripen in one of them)
                same.TurnedDown |= row.TurnedDown;
            }
        }
        whole.Sort();
        return whole;
    }

    /// <summary>The order the rows are shown in: by kind, what may not ripen last, then what there's most of.</summary>
    public void Sort() => Rows.Sort((a, b) => a.Kind != b.Kind ? a.Kind.CompareTo(b.Kind) : a.Late != b.Late ? a.Late.CompareTo(b.Late)
        : a.Available != b.Available ? b.Available.CompareTo(a.Available) : string.Compare(a.Name, b.Name, StringComparison.CurrentCulture));

    /// <summary>Whether anything at all would be taken.</summary>
    public bool TakesAnything
    {
        get
        {
            foreach (FetchRow row in Rows)
            {
                if (row.Take > 0)
                    return true;
            }
            return false;
        }
    }

    /// <summary>
    /// Tick what to suggest: every tool that's missing, every sprinkler and scarecrow there's a place for, and as few kinds of seed and fertilizer as cover
    /// what's needed (what the backpack already has some of first, then what there's most of). Nothing
    /// that was turned down today, and no seed that may not ripen in time.
    /// </summary>
    public void Suggest()
    {
        foreach (FetchRow row in Rows)
            row.Ticked = row.Kind is FetchKind.Tool or FetchKind.Placed && !row.TurnedDown;
        TickUntilCovered(FetchKind.Seed);
        // (How much fertilizer is needed depends on how much gets planted.)
        TickUntilCovered(FetchKind.Fertilizer);
        Recount();
    }

    private void TickUntilCovered(FetchKind kind)
    {
        var order = new List<FetchRow>();
        foreach (FetchRow row in Rows)
        {
            if (row.Kind == kind && !row.TurnedDown && !row.Late)
                order.Add(row);
        }
        order.Sort((a, b) =>
        {
            if (a.Held > 0 != b.Held > 0)
                return a.Held > 0 ? -1 : 1;
            return a.Available != b.Available ? b.Available.CompareTo(a.Available) : string.CompareOrdinal(a.Name, b.Name);
        });
        int before = Total(kind);
        foreach (FetchRow row in order)
        {
            row.Ticked = true;
            Recount();
            int now = Total(kind);
            if (now <= before)
            {
                // Everything's covered already, or there's no room for it: this one adds nothing.
                row.Ticked = false;
                Recount();
                if (Wanting(kind) <= 0)
                    break;
                continue;
            }
            before = now;
        }
    }

    private int Total(FetchKind kind)
    {
        int total = 0;
        foreach (FetchRow row in Rows)
        {
            if (row.Kind == kind)
                total += row.Take;
        }
        return total;
    }

    /// <summary>How many of a kind are still wanted, with what's being taken.</summary>
    private int Wanting(FetchKind kind)
    {
        if (places.Count == 0)
            return WantingHere(kind);
        int wanting = 0;
        foreach (FetchList place in places)
            wanting += Math.Max(0, place.WantingHere(kind));
        return wanting;
    }

    private int WantingHere(FetchKind kind) => kind switch
    {
        FetchKind.Seed => Soil - SeedsHeld - Total(FetchKind.Seed),
        FetchKind.Fertilizer => FertilizerNeed() - Total(FetchKind.Fertilizer),
        _ => 0,
    };

    private int FertilizerNeed() =>
        Math.Max(0, Math.Min(Soil, SeedsHeld + Total(FetchKind.Seed)) - Fertilized - FertilizerHeld);

    /// <summary>Work out how many of each ticked thing to take.</summary>
    public void Recount()
    {
        if (places.Count > 0)
        {
            RecountPlaces();
            return;
        }
        int slots = FreeSlots;
        foreach (FetchKind kind in new[] { FetchKind.Tool, FetchKind.Seed, FetchKind.Fertilizer, FetchKind.Placed })
        {
            var ticked = new List<FetchRow>();
            foreach (FetchRow row in Rows)
            {
                if (row.Kind != kind)
                    continue;
                row.Take = 0;
                row.NoSlot = false;
                if (!row.Ticked || row.Available <= 0)
                    continue;
                // (What the backpack has some of already goes on that pile. A tool never does.)
                if (row.Held <= 0 || kind == FetchKind.Tool)
                {
                    if (slots <= 0)
                    {
                        row.NoSlot = true;
                        continue;
                    }
                    slots--;
                }
                ticked.Add(row);
            }
            switch (kind)
            {
                case FetchKind.Tool:
                    foreach (FetchRow row in ticked)
                        row.Take = 1;
                    break;
                case FetchKind.Seed:
                    ShareOut(Math.Max(0, Soil - SeedsHeld), Math.Max(0, TrellisSoil), ticked);
                    break;
                case FetchKind.Placed:
                    foreach (FetchRow row in ticked)
                        row.Take = Math.Min(row.Need, row.Available);
                    break;
                case FetchKind.Fertilizer:
                    ShareOut(FertilizerNeed(), int.MaxValue, ticked);
                    break;
            }
        }
    }

    private void RecountPlaces()
    {
        int slots = FreeSlots, fertilizer = FertilizerHeld;
        foreach (FetchRow row in Rows)
        {
            row.Take = 0;
            row.NoSlot = false;
        }
        foreach (FetchList place in places)
        {
            place.FreeSlots = slots;
            place.FertilizerHeld = fertilizer;
            foreach (FetchRow row in place.Rows)
            {
                FetchRow whole = Rows.Find(other => other.Id == row.Id)!;
                // (One that's in time in the greenhouse and too late outdoors is only taken for the greenhouse.)
                row.Ticked = whole.Ticked && (!row.Late || whole.Late);
                row.Available = whole.Available - whole.Take;
                row.Held = whole.Held + whole.Take;
            }
            place.Recount();
            foreach (FetchRow row in place.Rows)
            {
                FetchRow whole = Rows.Find(other => other.Id == row.Id)!;
                if (row.Take > 0 && (row.Held <= 0 || row.Kind == FetchKind.Tool))
                    slots--;
                whole.Take += row.Take;
                whole.NoSlot |= row.NoSlot;
            }
            int planted = Math.Min(place.Soil, place.SeedsHeld + place.Total(FetchKind.Seed));
            fertilizer = Math.Max(0, fertilizer - Math.Max(0, planted - place.Fertilized));
        }
        foreach (FetchRow row in Rows)
            row.NoSlot &= row.Take == 0;
    }

    /// <summary>Share a number out evenly between the ticked kinds; what one is short of goes to the others.</summary>
    private static void ShareOut(int room, int trellisRoom, List<FetchRow> rows)
    {
        while (room > 0)
        {
            var open = new List<FetchRow>();
            foreach (FetchRow row in rows)
            {
                if (row.Take < row.Available && !(row.Raised && trellisRoom <= 0))
                    open.Add(row);
            }
            if (open.Count == 0)
                return;
            int each = Math.Max(1, room / open.Count);
            foreach (FetchRow row in open)
            {
                int more = Math.Min(Math.Min(each, room), row.Available - row.Take);
                if (row.Raised)
                {
                    more = Math.Min(more, trellisRoom);
                    trellisRoom -= more;
                }
                row.Take += more;
                room -= more;
            }
        }
    }

    /// <summary>
    /// Which chest to go to next: the one that finishes off the most of what's still wanted, then the one
    /// with the most kinds of it, then the nearest. -1 when no chest has any of it.
    /// </summary>
    /// <param name="wanted">How many of each thing are still wanted.</param>
    /// <param name="stock">For each chest, how many it has of each thing.</param>
    /// <param name="distance">The walk to each chest (infinity = can't be got to).</param>
    public static int NextChest(IReadOnlyList<int> wanted, IReadOnlyList<int[]> stock, IReadOnlyList<float> distance)
    {
        int best = -1, bestFull = 0, bestSome = 0;
        for (int chest = 0; chest < stock.Count; chest++)
        {
            if (float.IsInfinity(distance[chest]))
                continue;
            int full = 0, some = 0;
            for (int i = 0; i < wanted.Count; i++)
            {
                if (wanted[i] <= 0 || stock[chest][i] <= 0)
                    continue;
                some++;
                if (stock[chest][i] >= wanted[i])
                    full++;
            }
            if (some == 0)
                continue;
            if (best < 0 || full > bestFull || (full == bestFull && some > bestSome)
                || (full == bestFull && some == bestSome && distance[chest] < distance[best]))
            {
                best = chest;
                bestFull = full;
                bestSome = some;
            }
        }
        return best;
    }

    /// <summary>
    /// Whether a crop planted today can't be counted on to ripen before a season it can't live through.
    /// (Counted from the seed's own growing days, watered every day, with no fertilizer to hurry it.)
    /// </summary>
    /// <param name="growDays">Days from planting to ripe.</param>
    /// <param name="dayOfMonth">Today, 1 to 28.</param>
    /// <param name="seasonsAhead">How many seasons right after this one it also grows in.</param>
    public static bool MayNotRipen(int growDays, int dayOfMonth, int seasonsAhead) =>
        dayOfMonth + growDays > 28 * (1 + Math.Max(0, seasonsAhead));
}
