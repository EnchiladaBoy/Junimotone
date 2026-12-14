using System;
using System.Collections.Generic;

namespace Junimotone.Core;

/// <summary>
/// Which bare ground to hoe, when there are more seeds than tilled soil to put them in. Only inside the
/// fields the player has marked, and only as many tiles as asked for. Where a sprinkler reaches comes
/// first. After that the soil that's already there is grown outwards, the nearest ground first and each
/// ring row by row; a field with no soil in it yet is started from its corner nearest the player and
/// filled row by row. No game types, so it can be tested on its own.
/// </summary>
public static class TillPlan
{
    /// <summary>The tiles to hoe, in the order to prefer them. Never more than <paramref name="count"/>.</summary>
    /// <param name="fields">The fields marked in this place.</param>
    /// <param name="canTill">Whether a tile is bare ground that can be dug and got to.</param>
    /// <param name="isSoil">Whether a tile is tilled already.</param>
    /// <param name="sprinkled">Whether a sprinkler reaches a tile.</param>
    /// <param name="count">How many tiles are wanted.</param>
    public static List<(int X, int Y)> Choose(IReadOnlyList<TileRect> fields, Func<int, int, bool> canTill, Func<int, int, bool> isSoil,
        Func<int, int, bool> sprinkled, int count, int playerX, int playerY)
    {
        var chosen = new List<(int X, int Y)>();
        if (count <= 0 || fields.Count == 0)
            return chosen;

        // Fields with soil in them first (the most first), then the nearest to the player.
        var order = new List<(TileRect Field, int Soil, int Far)>();
        foreach (TileRect field in fields)
        {
            int soil = 0;
            for (int y = field.Y; y < field.Bottom; y++)
            {
                for (int x = field.X; x < field.Right; x++)
                {
                    if (isSoil(x, y))
                        soil++;
                }
            }
            int nearX = Math.Clamp(playerX, field.X, field.Right - 1), nearY = Math.Clamp(playerY, field.Y, field.Bottom - 1);
            order.Add((field, soil, FieldPlan.Steps(playerX, playerY, nearX, nearY)));
        }
        order.Sort((a, b) => a.Soil != b.Soil ? b.Soil.CompareTo(a.Soil) : a.Far.CompareTo(b.Far));

        var ranked = new List<(int X, int Y)>();
        var seen = new HashSet<(int X, int Y)>();
        foreach ((TileRect field, int soil, _) in order)
        {
            foreach ((int X, int Y) tile in soil > 0 ? Outwards(field, canTill, isSoil) : FromCorner(field, canTill, playerX, playerY))
            {
                if (seen.Add(tile))
                    ranked.Add(tile);
            }
        }

        // Where a sprinkler reaches, then the rest; each in the order worked out above.
        foreach ((int X, int Y) tile in ranked)
        {
            if (chosen.Count < count && sprinkled(tile.X, tile.Y))
                chosen.Add(tile);
        }
        foreach ((int X, int Y) tile in ranked)
        {
            if (chosen.Count < count && !sprinkled(tile.X, tile.Y))
                chosen.Add(tile);
        }
        return chosen;
    }

    /// <summary>The field's diggable tiles by how far they are from its soil (one tile, then two...), each ring top row first.</summary>
    private static List<(int X, int Y)> Outwards(TileRect field, Func<int, int, bool> canTill, Func<int, int, bool> isSoil)
    {
        int width = field.Width, height = field.Height;
        int[] far = new int[width * height];
        Array.Fill(far, int.MaxValue);
        var queue = new Queue<(int X, int Y)>();
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (!isSoil(field.X + x, field.Y + y))
                    continue;
                far[y * width + x] = 0;
                queue.Enqueue((x, y));
            }
        }
        while (queue.Count > 0)
        {
            (int x, int y) = queue.Dequeue();
            int next = far[y * width + x] + 1;
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= width || ny >= height || far[ny * width + nx] <= next)
                        continue;
                    far[ny * width + nx] = next;
                    queue.Enqueue((nx, ny));
                }
            }
        }

        var tiles = new List<(int X, int Y, int Far)>();
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (far[y * width + x] > 0 && canTill(field.X + x, field.Y + y))
                    tiles.Add((field.X + x, field.Y + y, far[y * width + x]));
            }
        }
        tiles.Sort((a, b) => a.Far != b.Far ? a.Far.CompareTo(b.Far) : a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));
        var ordered = new List<(int X, int Y)>(tiles.Count);
        foreach ((int x, int y, _) in tiles)
            ordered.Add((x, y));
        return ordered;
    }

    /// <summary>The field's diggable tiles row by row, starting from its corner nearest the player.</summary>
    private static List<(int X, int Y)> FromCorner(TileRect field, Func<int, int, bool> canTill, int playerX, int playerY)
    {
        int cornerX = Math.Abs(playerX - field.X) <= Math.Abs(playerX - (field.Right - 1)) ? field.X : field.Right - 1;
        int cornerY = Math.Abs(playerY - field.Y) <= Math.Abs(playerY - (field.Bottom - 1)) ? field.Y : field.Bottom - 1;
        var tiles = new List<(int X, int Y)>();
        for (int y = field.Y; y < field.Bottom; y++)
        {
            for (int x = field.X; x < field.Right; x++)
            {
                if (canTill(x, y))
                    tiles.Add((x, y));
            }
        }
        tiles.Sort((a, b) =>
        {
            int rowA = Math.Abs(a.Y - cornerY), rowB = Math.Abs(b.Y - cornerY);
            return rowA != rowB ? rowA.CompareTo(rowB) : Math.Abs(a.X - cornerX).CompareTo(Math.Abs(b.X - cornerX));
        });
        return tiles;
    }
}
