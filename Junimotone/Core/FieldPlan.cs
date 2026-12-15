using System;
using System.Collections.Generic;

namespace Junimotone.Core;

/// <summary>A tile with farm work to do on it.</summary>
/// <param name="FromBeside">
/// The work can't be done standing on the tile itself: a hoe and a scythe only reach the tiles around the
/// farmer. (The watering can, a seed and a picking hand reach the tile underfoot as well.)
/// </param>
public readonly record struct WorkTile(int X, int Y, bool FromBeside = false);

/// <summary>A place to stand, and the tiles to work on from there.</summary>
public sealed class Station
{
    public int X, Y;
    public readonly List<(int X, int Y)> Tiles = new();
}

/// <summary>
/// The trip over a field: where to stand, and in what order. The farmer reaches the tile underfoot and
/// the eight around it, so one spot can serve nine tiles and a field needs far fewer stops than it has
/// tiles. The spots are picked greedily (the one that serves the most tiles not yet served, top row
/// first), which on a block of crops gives a regular grid of spots three apart. They are then visited
/// patch by patch, the nearest patch first and back and forth along the rows inside one, unless always
/// walking to the nearest spot would be shorter; a small trip is put through <see cref="SweepPlan"/> as
/// well. No game types, so it can be tested on its own.
/// </summary>
public sealed class FieldPlan
{
    /// <summary>Spots further apart than this (in tiles, either way) belong to different patches.</summary>
    private const int PatchGap = 4;

    /// <summary>A trip of up to this many stops is also tried through <see cref="SweepPlan"/>.</summary>
    private const int SweepUpTo = 40;

    /// <summary>Where to stand, in the order to go there.</summary>
    public List<Station> Stations { get; } = new();

    /// <summary>Tiles with work on them that no standing place serves.</summary>
    public List<(int X, int Y)> OutOfReach { get; } = new();

    /// <summary>How long the trip is, in tiles walked from the start through every stop (as the crow flies).</summary>
    public float Walk { get; private set; }

    /// <summary>The distance between two tiles for someone who can also walk diagonally.</summary>
    public static int Steps(int x1, int y1, int x2, int y2) => Math.Max(Math.Abs(x1 - x2), Math.Abs(y1 - y2));

    /// <summary>Plan the trip.</summary>
    /// <param name="work">The tiles with work on them.</param>
    /// <param name="canStand">Whether the farmer can get to a tile and stand on it.</param>
    /// <param name="clearedOnArrival">
    /// Whether a tile is one that's cleared to get onto it (a weed in a field being cleared, on the way to
    /// a spot on it): a spot there takes care of its own tile as well as the eight around it.
    /// </param>
    public static FieldPlan Make(IReadOnlyList<WorkTile> work, Func<int, int, bool> canStand, int startX, int startY, Func<int, int, bool>? clearedOnArrival = null)
    {
        var plan = new FieldPlan();
        List<Station> stations = Cover(work, canStand, clearedOnArrival, plan.OutOfReach);
        if (stations.Count == 0)
            return plan;

        List<Station> best = Serpentine(stations, startX, startY);
        float bestLength = Length(best, startX, startY);
        Consider(NearestNext(stations, startX, startY));
        if (stations.Count <= SweepUpTo)
            Consider(Swept(stations, startX, startY));

        plan.Stations.AddRange(best);
        plan.Walk = bestLength;
        return plan;

        void Consider(List<Station> other)
        {
            float length = Length(other, startX, startY);
            if (length < bestLength - 0.001f)
            {
                best = other;
                bestLength = length;
            }
        }
    }

    /// <summary>The length of a trip through these stops, from a start.</summary>
    public static float Length(IReadOnlyList<Station> stations, int startX, int startY)
    {
        float total = 0f;
        int x = startX, y = startY;
        foreach (Station station in stations)
        {
            total += Steps(x, y, station.X, station.Y);
            x = station.X;
            y = station.Y;
        }
        return total;
    }

    /*********
    ** Where to stand
    *********/
    private static List<Station> Cover(IReadOnlyList<WorkTile> work, Func<int, int, bool> canStand, Func<int, int, bool>? clearedOnArrival, List<(int X, int Y)> outOfReach)
    {
        // Every place to stand that reaches a work tile, with the tiles it reaches.
        var reach = new Dictionary<(int X, int Y), List<int>>();
        var standable = new Dictionary<(int X, int Y), bool>();
        var seen = new HashSet<(int X, int Y)>();
        var tiles = new List<WorkTile>();
        foreach (WorkTile tile in work)
        {
            if (seen.Add((tile.X, tile.Y)))
                tiles.Add(tile);
        }
        var served = new bool[tiles.Count];
        for (int i = 0; i < tiles.Count; i++)
        {
            WorkTile tile = tiles[i];
            bool any = false;
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0 && tile.FromBeside)
                        continue;
                    var spot = (tile.X + dx, tile.Y + dy);
                    if (!standable.TryGetValue(spot, out bool ok))
                        standable[spot] = ok = canStand(spot.Item1, spot.Item2);
                    if (!ok)
                        continue;
                    if (!reach.TryGetValue(spot, out List<int>? list))
                        reach[spot] = list = new List<int>();
                    list.Add(i);
                    any = true;
                }
            }
            if (!any)
            {
                served[i] = true;
                outOfReach.Add((tile.X, tile.Y));
            }
        }

        // A spot on a tile that's cleared to get onto it serves that tile too, by standing there.
        var selfAt = new Dictionary<(int X, int Y), int>();
        if (clearedOnArrival is not null)
        {
            for (int i = 0; i < tiles.Count; i++)
            {
                WorkTile tile = tiles[i];
                var spot = (tile.X, tile.Y);
                if (served[i] || !tile.FromBeside || !clearedOnArrival(tile.X, tile.Y))
                    continue;
                if (!standable.TryGetValue(spot, out bool ok))
                    standable[spot] = ok = canStand(tile.X, tile.Y);
                if (!ok)
                    continue;
                selfAt[spot] = i;
                if (!reach.ContainsKey(spot))
                    reach[spot] = new List<int>();
            }
        }
        bool Reaches((int X, int Y) spot, int index, int dx, int dy) =>
            !(dx == 0 && dy == 0 && tiles[index].FromBeside) || (selfAt.TryGetValue(spot, out int self) && self == index);

        // The spot that serves the most tiles still unserved, again and again. Between equals: the top row,
        // then the leftmost, which lays the spots out in rows.
        var stations = new List<Station>();
        var counts = new Dictionary<(int X, int Y), int>(reach.Count);
        foreach (KeyValuePair<(int X, int Y), List<int>> pair in reach)
            counts[pair.Key] = pair.Value.Count + (selfAt.ContainsKey(pair.Key) ? 1 : 0);
        var touched = new List<(int X, int Y)>();
        while (true)
        {
            (int X, int Y) pick = default;
            int most = 0;
            foreach (KeyValuePair<(int X, int Y), int> pair in counts)
            {
                if (pair.Value > most || (pair.Value == most && most > 0 && (pair.Key.Y < pick.Y || (pair.Key.Y == pick.Y && pair.Key.X < pick.X))))
                {
                    most = pair.Value;
                    pick = pair.Key;
                }
            }
            if (most == 0)
                break;

            var station = new Station { X = pick.X, Y = pick.Y };
            // (The tile it stands on, if that's cleared on the way in, isn't listed: it's done by then.)
            if (selfAt.TryGetValue(pick, out int own) && !served[own])
                Serve(own, listed: false);
            foreach (int index in reach[pick])
            {
                if (!served[index])
                    Serve(index, listed: true);
            }
            foreach ((int X, int Y) spot in touched)
                counts[spot]--;
            touched.Clear();
            counts.Remove(pick);
            stations.Add(station);

            void Serve(int index, bool listed)
            {
                served[index] = true;
                WorkTile tile = tiles[index];
                if (listed)
                    station.Tiles.Add((tile.X, tile.Y));
                // Every other spot that reached this tile now has one tile fewer to offer.
                for (int dy = -1; dy <= 1; dy++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        var spot = (tile.X + dx, tile.Y + dy);
                        if (spot != pick && counts.ContainsKey(spot) && Reaches(spot, index, dx, dy))
                            touched.Add(spot);
                    }
                }
            }
        }
        return stations;
    }

    /*********
    ** In what order
    *********/
    /// <summary>Patch by patch, the nearest first; inside a patch, along one row and back along the next.</summary>
    private static List<Station> Serpentine(List<Station> stations, int startX, int startY)
    {
        // Spots close together make a patch.
        int[] patchOf = new int[stations.Count];
        for (int i = 0; i < patchOf.Length; i++)
            patchOf[i] = i;
        int Find(int i)
        {
            while (patchOf[i] != i)
                i = patchOf[i] = patchOf[patchOf[i]];
            return i;
        }
        for (int i = 0; i < stations.Count; i++)
        {
            for (int j = i + 1; j < stations.Count; j++)
            {
                if (Steps(stations[i].X, stations[i].Y, stations[j].X, stations[j].Y) <= PatchGap)
                    patchOf[Find(i)] = Find(j);
            }
        }
        var patches = new Dictionary<int, List<Station>>();
        for (int i = 0; i < stations.Count; i++)
        {
            int root = Find(i);
            if (!patches.TryGetValue(root, out List<Station>? members))
                patches[root] = members = new List<Station>();
            members.Add(stations[i]);
        }

        // The four ways to walk each patch: from the top or the bottom row, starting left or right.
        var ways = new List<List<Station>[]>();
        foreach (List<Station> members in patches.Values)
        {
            members.Sort((a, b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));
            var rows = new List<List<Station>>();
            foreach (Station station in members)
            {
                if (rows.Count == 0 || rows[^1][0].Y != station.Y)
                    rows.Add(new List<Station>());
                rows[^1].Add(station);
            }
            var four = new List<Station>[4];
            for (int way = 0; way < 4; way++)
            {
                bool fromBottom = (way & 1) != 0, fromRight = (way & 2) != 0;
                var order = new List<Station>(members.Count);
                for (int r = 0; r < rows.Count; r++)
                {
                    List<Station> row = rows[fromBottom ? rows.Count - 1 - r : r];
                    bool rightToLeft = fromRight ^ (r % 2 == 1);
                    for (int i = 0; i < row.Count; i++)
                        order.Add(row[rightToLeft ? row.Count - 1 - i : i]);
                }
                four[way] = order;
            }
            ways.Add(four);
        }

        var trip = new List<Station>(stations.Count);
        int x = startX, y = startY;
        while (ways.Count > 0)
        {
            int pickPatch = 0, pickWay = 0, nearest = int.MaxValue;
            for (int p = 0; p < ways.Count; p++)
            {
                for (int way = 0; way < 4; way++)
                {
                    Station first = ways[p][way][0];
                    int steps = Steps(x, y, first.X, first.Y);
                    if (steps < nearest)
                    {
                        nearest = steps;
                        pickPatch = p;
                        pickWay = way;
                    }
                }
            }
            List<Station> order = ways[pickPatch][pickWay];
            trip.AddRange(order);
            x = order[^1].X;
            y = order[^1].Y;
            ways.RemoveAt(pickPatch);
        }
        return trip;
    }

    /// <summary>Always to the nearest spot not yet visited (of two as near: the upper, then the one further left).</summary>
    private static List<Station> NearestNext(List<Station> stations, int startX, int startY)
    {
        var left = new List<Station>(stations);
        var trip = new List<Station>(stations.Count);
        int x = startX, y = startY;
        while (left.Count > 0)
        {
            int pick = 0, nearest = int.MaxValue;
            for (int i = 0; i < left.Count; i++)
            {
                int steps = Steps(x, y, left[i].X, left[i].Y);
                if (steps < nearest || (steps == nearest && (left[i].Y < left[pick].Y || (left[i].Y == left[pick].Y && left[i].X < left[pick].X))))
                {
                    nearest = steps;
                    pick = i;
                }
            }
            trip.Add(left[pick]);
            x = left[pick].X;
            y = left[pick].Y;
            left.RemoveAt(pick);
        }
        return trip;
    }

    /// <summary>The order <see cref="SweepPlan"/> gives (the shortest there is for up to eight stops).</summary>
    private static List<Station> Swept(List<Station> stations, int startX, int startY)
    {
        int count = stations.Count;
        var fromStart = new float[count];
        var between = new float[count, count];
        for (int i = 0; i < count; i++)
        {
            fromStart[i] = Steps(startX, startY, stations[i].X, stations[i].Y);
            for (int j = 0; j < count; j++)
                between[i, j] = Steps(stations[i].X, stations[i].Y, stations[j].X, stations[j].Y);
        }
        var order = new List<int>();
        SweepPlan.Order(fromStart, between, null, order);
        var trip = new List<Station>(count);
        foreach (int index in order)
            trip.Add(stations[index]);
        return trip;
    }
}
