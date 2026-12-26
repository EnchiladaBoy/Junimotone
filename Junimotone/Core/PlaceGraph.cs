using System;
using System.Collections.Generic;

namespace Junimotone.Core;

/// <summary>How a way from one place to another is taken.</summary>
public enum WayKind
{
    /// <summary>Walked into: the edge of a map, a cave mouth, a staircase.</summary>
    Step,

    /// <summary>A door: stood in front of, and opened with the action button.</summary>
    Door,

    /// <summary>The bus back from the desert, the boat back from the island: stood on, and the game asks whether to go.</summary>
    Ride,

    /// <summary>A minecart: stood in front of, pressed, and the game asks where to.</summary>
    Cart,
}

/// <summary>One way out of a place: where it is there, where it leads, and where it lands.</summary>
public readonly record struct Way(string From, string To, WayKind Kind, int X, int Y, int ArriveX, int ArriveY);

/// <summary>
/// The places of the valley and the ways between them, and the shortest way on foot from one place to
/// another. No game types: the game side fills it from the maps' warps and doors.
/// <para>
/// How long a route is can only be estimated here, since what stands in the way inside each place isn't
/// known: it's the distance as the crow flies from where one way lands to where the next one leaves, plus
/// a fixed cost for each change of place. The walker then measures the legs of the route it gets, on the ground
/// itself, and asks again with those: an estimate is never longer than the walk, so the first route that comes
/// back with nothing left to measure is the shortest there is.
/// </para>
/// </summary>
public sealed class PlaceGraph
{
    /// <summary>What a change of place costs, in tiles: the fade out and in, and a nudge towards routes through fewer places.</summary>
    public const int ChangeCost = 12;

    /// <summary>What a ride on a minecart costs, in tiles: a change of place, and first picking the stop from the list.</summary>
    public const int CartCost = 17;

    private static int CostOf(Way way) => way.Kind == WayKind.Cart ? CartCost : ChangeCost;

    private readonly Dictionary<string, List<Way>> ways = new(StringComparer.Ordinal);
    private readonly HashSet<Way> known = new();

    /// <summary>How many ways there are in all.</summary>
    public int Count => known.Count;

    /// <summary>Every way there is.</summary>
    public IEnumerable<Way> All => known;

    /// <summary>Add a way. The same one twice counts once; one that leads back into its own place is left out.</summary>
    public void Add(Way way)
    {
        if (string.IsNullOrEmpty(way.From) || string.IsNullOrEmpty(way.To) || way.From == way.To || !known.Add(way))
            return;
        if (!ways.TryGetValue(way.From, out List<Way>? list))
            ways[way.From] = list = new List<Way>();
        list.Add(way);
    }

    /// <summary>The ways out of a place.</summary>
    public IReadOnlyList<Way> From(string place) =>
        ways.TryGetValue(place, out List<Way>? list) ? list : Array.Empty<Way>();

    /// <summary>
    /// The shortest route from a tile in one place to another place: the ways to take, in order. Empty if
    /// it's the same place; null if there's no way on foot.
    /// </summary>
    /// <param name="shut">Ways not to use (doors found locked on this walk), or null.</param>
    /// <param name="toX">The tile to end at in the last place, if it's known: the route that lands nearest it wins between equals.</param>
    /// <param name="walked">
    /// How far it really is on foot from where one way lands to where the next leaves: from the start if the first is null, to
    /// the end if the second is. Infinite if it can't be walked, null if it hasn't been measured. Or null, to go by the estimate.
    /// </param>
    public List<Way>? Route(string from, int fromX, int fromY, string to, Func<Way, bool>? shut = null, int? toX = null, int? toY = null, Func<Way?, Way?, float?>? walked = null)
    {
        if (from == to)
            return new List<Way>();

        // Dijkstra over the ways: "having just come through this one". There are a few hundred at most.
        var cost = new Dictionary<Way, float>();
        var cameBy = new Dictionary<Way, Way?>();
        var done = new HashSet<Way>();
        var open = new List<Way>();
        foreach (Way way in From(from))
        {
            if (shut?.Invoke(way) == true)
                continue;
            float leg = walked?.Invoke(null, way) ?? Steps(fromX, fromY, way.X, way.Y);
            if (float.IsInfinity(leg))
                continue;
            cost[way] = leg + CostOf(way);
            cameBy[way] = null;
            open.Add(way);
        }

        Way? best = null;
        float bestCost = float.PositiveInfinity;
        while (open.Count > 0)
        {
            int pick = 0;
            for (int i = 1; i < open.Count; i++)
            {
                if (cost[open[i]] < cost[open[pick]])
                    pick = i;
            }
            Way current = open[pick];
            open.RemoveAt(pick);
            if (!done.Add(current))
                continue;
            float soFar = cost[current];
            if (soFar >= bestCost)
                break;   // nothing left can beat the route already found

            if (current.To == to)
            {
                float total = soFar + (walked?.Invoke(current, null) ?? (toX is int x && toY is int y ? Steps(current.ArriveX, current.ArriveY, x, y) : 0));
                if (total < bestCost)
                {
                    bestCost = total;
                    best = current;
                }
                continue;
            }
            foreach (Way next in From(current.To))
            {
                if (done.Contains(next) || shut?.Invoke(next) == true)
                    continue;
                float through = soFar + (walked?.Invoke(current, next) ?? Steps(current.ArriveX, current.ArriveY, next.X, next.Y)) + CostOf(next);
                if (float.IsInfinity(through))
                    continue;
                if (!cost.TryGetValue(next, out float old) || through < old)
                {
                    cost[next] = through;
                    cameBy[next] = current;
                    open.Add(next);
                }
            }
        }
        if (best is not Way last)
            return null;

        var route = new List<Way>();
        for (Way? at = last; at is Way step; at = cameBy[step])
            route.Add(step);
        route.Reverse();
        return route;
    }

    /// <summary>
    /// Every place that can be walked to from a tile, with how long the way there is (by the same estimate
    /// that picks a route) and where it comes in. The place it starts from isn't in it.
    /// </summary>
    /// <param name="shut">Ways not to use, or null.</param>
    public Dictionary<string, (int Length, Way By)> Reach(string from, int fromX, int fromY, Func<Way, bool>? shut = null)
    {
        var reached = new Dictionary<string, (int Length, Way By)>(StringComparer.Ordinal);
        var cost = new Dictionary<Way, int>();
        var queue = new PriorityQueue<Way, int>();
        void Offer(Way way, int length)
        {
            if (way.To == from || shut?.Invoke(way) == true || (cost.TryGetValue(way, out int old) && old <= length))
                return;
            cost[way] = length;
            queue.Enqueue(way, length);
        }
        foreach (Way way in From(from))
            Offer(way, Steps(fromX, fromY, way.X, way.Y) + CostOf(way));
        while (queue.TryDequeue(out Way current, out int soFar))
        {
            if (soFar > cost[current])
                continue;
            reached.TryAdd(current.To, (soFar, current));
            foreach (Way next in From(current.To))
                Offer(next, soFar + Steps(current.ArriveX, current.ArriveY, next.X, next.Y) + CostOf(next));
        }
        return reached;
    }

    /// <summary>How long a route is by the same estimate that picks it, from a tile in the place it starts in.</summary>
    public static int Length(IReadOnlyList<Way> route, int fromX, int fromY)
    {
        int length = 0;
        foreach (Way way in route)
        {
            length += Steps(fromX, fromY, way.X, way.Y) + CostOf(way);
            fromX = way.ArriveX;
            fromY = way.ArriveY;
        }
        return length;
    }

    /// <summary>The distance between two tiles walking straight and diagonally with nothing in the way.</summary>
    private static int Steps(int x1, int y1, int x2, int y2) => Math.Max(Math.Abs(x1 - x2), Math.Abs(y1 - y2));
}
