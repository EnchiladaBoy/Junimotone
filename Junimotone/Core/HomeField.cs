using System;
using System.Collections.Generic;

namespace Junimotone.Core;

/// <summary>
/// How long it takes to get home from every tile of every place, and so which way is the quickest.
/// <para>
/// <see cref="PlaceGraph.Route"/> guesses the length of a route from straight lines, which is good enough to
/// find a person by. Being home by 2am needs the real thing. This works backwards from the bed: tile by tile
/// through the house, out of its door, across the farm and on through every way that leads there, always the
/// nearest tile next (Dijkstra's method). The first time a tile is reached is then the shortest time there
/// is, with every wall, fence, river and locked way on it counted.
/// </para>
/// <para>
/// It goes by the same rules of walking as <see cref="MineRoute"/>, which the walker follows, so what's
/// promised here is what's walked. No game types. It can be worked out a little at a time
/// (<see cref="Grow"/>), since a whole valley is a few hundred thousand tiles.
/// </para>
/// </summary>
public sealed class HomeField
{
    private const float Diagonal = 1.41421356f;

    /// <summary>How many tiles are done between two looks at the clock.</summary>
    private const int Batch = 256;

    private const int TileBits = 18;
    private const int TileMask = (1 << TileBits) - 1;

    private sealed class Area
    {
        public MineGrid Grid = null!;
        public float[] Ticks = Array.Empty<float>();
        public float Tile;

        /// <summary>The ways that land on each tile here.</summary>
        public readonly Dictionary<int, List<Way>> Landings = new();
    }

    private readonly Func<string, MineGrid?> ground;
    private readonly Func<Way, float> hop;
    private readonly Func<string, float>? pace;
    private readonly Dictionary<string, List<Way>> into = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> known = new(StringComparer.Ordinal);
    private readonly List<Area?> areas = new();
    private readonly PriorityQueue<int, float> queue = new();

    /// <param name="graph">The places and the ways between them.</param>
    /// <param name="ground">What can be walked on in a place, or null if that can't be told. Asked once for each place, when the way home first leads through it.</param>
    /// <param name="hop">How long taking a way lasts, in ticks: the fade, the bus ride. (The steps to it are counted here.)</param>
    /// <param name="tile">How long one tile of walking takes, in ticks.</param>
    /// <param name="shut">Ways that can't be taken, or null.</param>
    /// <param name="pace">How many times as long a tile takes in a place where the farmer can't run, or null.</param>
    public HomeField(PlaceGraph graph, Func<string, MineGrid?> ground, Func<Way, float> hop, float tile, Func<Way, bool>? shut = null, Func<string, float>? pace = null)
    {
        this.pace = pace;
        this.ground = ground;
        this.hop = hop;
        TileTicks = tile;
        foreach (Way way in graph.All)
        {
            if (shut?.Invoke(way) == true)
                continue;
            if (!into.TryGetValue(way.To, out List<Way>? list))
                into[way.To] = list = new List<Way>();
            list.Add(way);
        }
    }

    /// <summary>How long one tile of walking takes, in ticks, where the farmer can run.</summary>
    public float TileTicks { get; }

    /// <summary>Whether every tile there's a way home from has been reached.</summary>
    public bool Done => queue.Count == 0;

    /// <summary>How many places the way home has been worked out through.</summary>
    public int Places
    {
        get
        {
            int count = 0;
            foreach (Area? area in areas)
                count += area is null ? 0 : 1;
            return count;
        }
    }

    /// <summary>A tile to get to, and how long it still takes from there (0 = that's home).</summary>
    public void Seed(string place, int x, int y, float ticks = 0f)
    {
        int id = Find(place);
        if (areas[id] is { } area && area.Grid.IsOpen(x, y))
            Lower(id, area, y * area.Grid.Width + x, ticks);
    }

    /// <summary>Work outwards from home until everything is reached, or until told to pause. True once it's all done.</summary>
    /// <param name="pause">Asked every few hundred tiles, and after each place is read.</param>
    public bool Grow(Func<bool>? pause = null)
    {
        int done = 0;
        while (queue.TryDequeue(out int node, out float ticks))
        {
            int id = node >> TileBits, tile = node & TileMask;
            Area area = areas[id]!;
            if (ticks > area.Ticks[tile])
                continue;
            int before = areas.Count;
            Settle(id, area, tile, ticks);
            if (pause is not null && (++done % Batch == 0 || areas.Count != before) && pause())
                return Done;
        }
        return true;
    }

    /// <summary>
    /// How long it takes to get home from a tile, in ticks; infinity if there's no way (or none has been
    /// found yet). A tile that can't be stood on counts as where you are: from there you step off it.
    /// </summary>
    public float Ticks(string place, int x, int y)
    {
        if (!known.TryGetValue(place, out int id) || areas[id] is not { } area)
            return float.PositiveInfinity;
        MineGrid grid = area.Grid;
        (x, y) = OntoMap(grid, x, y);
        if (!grid.IsClosed(x, y))
            return area.Ticks[y * grid.Width + x];
        float best = float.PositiveInfinity;
        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                int nx = x + dx, ny = y + dy;
                if ((dx == 0 && dy == 0) || grid.IsClosed(nx, ny) || !MayStep(grid, x, y, dx, dy))
                    continue;
                best = Math.Min(best, area.Ticks[ny * grid.Width + nx] + Step(area, nx, ny, dx, dy));
            }
        }
        return best;
    }

    /// <summary>
    /// How long it takes to get home from where something on a tile can be picked up: the best of the tiles round it that can
    /// be stood on. A corner will do, also one that nobody could step across; not for a tool, which is swung straight ahead.
    /// </summary>
    public float Beside(string place, int x, int y, bool straight)
    {
        float best = float.PositiveInfinity;
        if (!known.TryGetValue(place, out int id) || areas[id] is not { } area)
            return best;
        MineGrid grid = area.Grid;
        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                int nx = x + dx, ny = y + dy;
                if ((dx == 0 && dy == 0) || (straight && dx != 0 && dy != 0) || !grid.Inside(nx, ny) || grid.IsClosed(nx, ny))
                    continue;
                best = Math.Min(best, area.Ticks[ny * grid.Width + nx]);
            }
        }
        return best;
    }

    /// <summary>The game lets some roads end a tile off the edge of the next map: the farmer's first step is onto it.</summary>
    private static (int X, int Y) OntoMap(MineGrid grid, int x, int y) => (Math.Clamp(x, 0, grid.Width - 1), Math.Clamp(y, 0, grid.Height - 1));

    /// <summary>How long it takes to get home once a way has been taken, that included.</summary>
    public float After(Way way) => hop(way) + Ticks(way.To, way.ArriveX, way.ArriveY);

    /// <summary>A tile's shortest time home is known: pass it on to the tiles beside it, and to the far side of every way that lands on it.</summary>
    private void Settle(int id, Area area, int tile, float ticks)
    {
        MineGrid grid = area.Grid;
        int x = tile % grid.Width, y = tile / grid.Width;
        if (area.Landings.TryGetValue(tile, out List<Way>? landings))
        {
            foreach (Way way in landings)
                Cross(way, ticks);
        }
        // (Somewhere a way lands that can't be stood on is stepped off, never walked onto.)
        if (grid.IsClosed(x, y))
            return;

        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                // From that tile (fromX, fromY) onto this one.
                int fromX = x - dx, fromY = y - dy;
                if ((dx == 0 && dy == 0) || !grid.Inside(fromX, fromY))
                    continue;
                int from = fromY * grid.Width + fromX;
                if (grid.IsClosed(fromX, fromY) && !area.Landings.ContainsKey(from))
                    continue;
                if (MayStep(grid, fromX, fromY, dx, dy))
                    Lower(id, area, from, ticks + Step(area, x, y, dx, dy));
            }
        }
    }

    /// <summary>Whether the farmer can step from a tile in a direction: diagonally only over open ground with both sides open.</summary>
    private static bool MayStep(MineGrid grid, int x, int y, int dx, int dy) =>
        dx == 0 || dy == 0 || (grid.IsOpen(x + dx, y + dy) && grid.IsOpen(x + dx, y) && grid.IsOpen(x, y + dy));

    /// <summary>How long it takes to step onto a tile: the step, and opening what's in the way there.</summary>
    private static float Step(Area area, int x, int y, int dx, int dy) => ((dx != 0 && dy != 0 ? Diagonal : 1f) + area.Grid[x, y]) * area.Tile;

    /// <summary>Where a way lands is this far from home: so is where it's taken from, plus the taking.</summary>
    private void Cross(Way way, float ticks)
    {
        int id = Find(way.From);
        if (areas[id] is not { } area)
            return;
        float before = ticks + hop(way);
        MineGrid grid = area.Grid;
        if (way.Kind == WayKind.Ride)
        {
            // Stood on.
            if (grid.IsOpen(way.X, way.Y))
                Lower(id, area, way.Y * grid.Width + way.X, before);
            return;
        }
        // Stood in front of, or at a corner of if there's no room in front.
        if (way.Kind == WayKind.Step)
            before += area.Tile;
        bool front = false;
        for (int pass = 0; pass < 2 && !front; pass++)
        {
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    bool corner = dx != 0 && dy != 0;
                    if ((dx == 0 && dy == 0) || corner != (pass == 1) || !grid.IsOpen(way.X + dx, way.Y + dy))
                        continue;
                    front = true;
                    Lower(id, area, (way.Y + dy) * grid.Width + way.X + dx, before);
                }
            }
        }
    }

    private void Lower(int id, Area area, int tile, float ticks)
    {
        if (ticks >= area.Ticks[tile])
            return;
        area.Ticks[tile] = ticks;
        queue.Enqueue((id << TileBits) | tile, ticks);
    }

    /// <summary>A place's number, read the first time it's asked for.</summary>
    private int Find(string place)
    {
        if (known.TryGetValue(place, out int id))
            return id;
        known[place] = id = areas.Count;
        MineGrid? grid = ground(place);
        int count = grid is null ? 0 : grid.Width * grid.Height;
        if (grid is null || count == 0 || count > TileMask)
        {
            areas.Add(null);
            return id;
        }
        var area = new Area { Grid = grid, Ticks = new float[count], Tile = TileTicks * (pace?.Invoke(place) ?? 1f) };
        Array.Fill(area.Ticks, float.PositiveInfinity);
        if (into.TryGetValue(place, out List<Way>? ways))
        {
            foreach (Way way in ways)
            {
                (int landX, int landY) = OntoMap(grid, way.ArriveX, way.ArriveY);
                int tile = landY * grid.Width + landX;
                if (!area.Landings.TryGetValue(tile, out List<Way>? list))
                    area.Landings[tile] = list = new List<Way>();
                list.Add(way);
            }
        }
        areas.Add(area);
        return id;
    }
}
