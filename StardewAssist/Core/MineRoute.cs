using System;
using System.Collections.Generic;

namespace StardewAssist.Core;

/// <summary>
/// A mine floor as someone on foot sees it: for each tile, the work it takes before you can step onto it.
/// 0 is open ground, <see cref="Closed"/> is somewhere you can never stand (walls, water, things no tool
/// clears), and anything in between is the cost of clearing the tile first (a rock's pickaxe swings), in
/// the same unit as walking one tile.
/// </summary>
public sealed class MineGrid
{
    public const float Closed = float.PositiveInfinity;

    private float[] work = Array.Empty<float>();

    public int Width { get; private set; }

    public int Height { get; private set; }

    /// <summary>Make the grid this size, with every tile open.</summary>
    public void Reset(int width, int height)
    {
        Width = Math.Max(0, width);
        Height = Math.Max(0, height);
        int count = Width * Height;
        if (work.Length < count)
            work = new float[count];
        Array.Clear(work, 0, count);
    }

    public bool Inside(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

    /// <summary>The work to clear a tile (0 = open, <see cref="Closed"/> = never). Off the map is closed.</summary>
    public float this[int x, int y]
    {
        get => Inside(x, y) ? work[y * Width + x] : Closed;
        set
        {
            if (Inside(x, y))
                work[y * Width + x] = value;
        }
    }

    public bool IsOpen(int x, int y) => this[x, y] == 0f;

    public bool IsClosed(int x, int y) => float.IsPositiveInfinity(this[x, y]);
}

/// <summary>
/// The cheapest way from one tile to every other tile of a <see cref="MineGrid"/>, counting both walking and
/// the work of clearing what's in the way. Steps go to the eight neighbours. A diagonal step needs open
/// ground on both sides of it, so routes never cut corners, and a tile that needs clearing is only entered
/// straight on (you have to face a rock to hit it).
/// </summary>
public sealed class MineRoute
{
    private const float Diagonal = 1.41421356f;

    private float[] cost = Array.Empty<float>();
    private int[] parent = Array.Empty<int>();
    private readonly PriorityQueue<int, float> queue = new();
    private MineGrid? grid;
    private int width;
    private int height;

    public int StartX { get; private set; }

    public int StartY { get; private set; }

    /// <summary>Measure from a tile. The start tile counts as open whatever the grid says (you're standing on it).</summary>
    public void Build(MineGrid grid, int startX, int startY)
    {
        this.grid = grid;
        width = grid.Width;
        height = grid.Height;
        StartX = startX;
        StartY = startY;
        int count = width * height;
        if (cost.Length < count)
        {
            cost = new float[count];
            parent = new int[count];
        }
        Array.Fill(cost, float.PositiveInfinity, 0, count);
        Array.Fill(parent, -1, 0, count);
        queue.Clear();
        if (!grid.Inside(startX, startY))
            return;

        int start = startY * width + startX;
        cost[start] = 0f;
        queue.Enqueue(start, 0f);
        while (queue.TryDequeue(out int index, out float priority))
        {
            if (priority > cost[index])
                continue;
            int x = index % width;
            int y = index / width;
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0)
                        continue;
                    int nx = x + dx, ny = y + dy;
                    if (!grid.Inside(nx, ny))
                        continue;
                    float work = grid[nx, ny];
                    if (float.IsPositiveInfinity(work))
                        continue;
                    bool diagonal = dx != 0 && dy != 0;
                    if (diagonal && (work > 0f || !Passable(x + dx, y) || !Passable(x, y + dy)))
                        continue;
                    float next = cost[index] + (diagonal ? Diagonal : 1f) + work;
                    int neighbour = ny * width + nx;
                    if (next < cost[neighbour])
                    {
                        cost[neighbour] = next;
                        parent[neighbour] = index;
                        queue.Enqueue(neighbour, next);
                    }
                }
            }
        }
    }

    /// <summary>Open ground, or the tile being measured from.</summary>
    private bool Passable(int x, int y) => grid!.IsOpen(x, y) || (x == StartX && y == StartY);

    /// <summary>The cost of standing on a tile: the walk plus everything cleared on the way, the tile itself included. Infinity if it can't be done.</summary>
    public float CostTo(int x, int y) => grid is not null && grid.Inside(x, y) ? cost[y * width + x] : float.PositiveInfinity;

    public bool CanReach(int x, int y) => float.IsFinite(CostTo(x, y));

    /// <summary>The tiles from the start to a tile, both included. False (and an empty list) if it can't be reached.</summary>
    public bool PathTo(int x, int y, List<(int X, int Y)> path)
    {
        path.Clear();
        if (!CanReach(x, y))
            return false;
        for (int index = y * width + x; index >= 0; index = parent[index])
            path.Add((index % width, index / width));
        path.Reverse();
        return true;
    }

    /// <summary>How many tiles on the way to a tile need clearing, not counting the tile itself.</summary>
    public int ClearedOnTheWay(int x, int y)
    {
        if (!CanReach(x, y))
            return 0;
        int count = 0;
        for (int index = parent[y * width + x]; index >= 0; index = parent[index])
        {
            int px = index % width, py = index / width;
            if (!(px == StartX && py == StartY) && grid![px, py] > 0f)
                count++;
        }
        return count;
    }

    /// <summary>
    /// The cheapest tile to stand on next to a tile you can't stand on (a ladder, a chest, a rock you only
    /// want to reach). False if no tile beside it can be reached.
    /// </summary>
    /// <param name="straightOnly">Only the four tiles straight beside it, not the corners.</param>
    public bool BestSide(int x, int y, bool straightOnly, out int sideX, out int sideY)
    {
        sideX = x;
        sideY = y;
        float best = float.PositiveInfinity;
        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                if ((dx == 0 && dy == 0) || (straightOnly && dx != 0 && dy != 0))
                    continue;
                float there = CostTo(x + dx, y + dy);
                // A corner is a touch worse than a side at the same distance: easier to face from a side.
                if (dx != 0 && dy != 0)
                    there += 0.25f;
                if (there < best)
                {
                    best = there;
                    sideX = x + dx;
                    sideY = y + dy;
                }
            }
        }
        return float.IsFinite(best);
    }
}
