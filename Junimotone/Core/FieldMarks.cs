using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Junimotone.Core;

/// <summary>A rectangle of tiles.</summary>
public readonly record struct TileRect(int X, int Y, int Width, int Height)
{
    /// <summary>The first column to the right of it.</summary>
    public int Right => X + Width;

    /// <summary>The first row below it.</summary>
    public int Bottom => Y + Height;

    public bool Contains(int x, int y) => x >= X && y >= Y && x < Right && y < Bottom;

    public bool Contains(TileRect other) => other.X >= X && other.Y >= Y && other.Right <= Right && other.Bottom <= Bottom;

    /// <summary>The rectangle with these two tiles at opposite corners (both included).</summary>
    public static TileRect FromCorners(int x1, int y1, int x2, int y2) =>
        new(Math.Min(x1, x2), Math.Min(y1, y2), Math.Abs(x1 - x2) + 1, Math.Abs(y1 - y2) + 1);
}

/// <summary>
/// The fields a player has marked: rectangles of tiles, per place (the farm, the greenhouse). Farming
/// clears and tills only inside these, so what the player has built or set aside elsewhere is never
/// touched. No game types, so it can be tested on its own; the game side saves <see cref="Save"/>'s text
/// with the player.
/// </summary>
public sealed class FieldMarks
{
    /// <summary>The longest side a field can have (a guard against nonsense in a saved file, not a limit a player meets).</summary>
    public const int MaxSide = 300;

    private readonly Dictionary<string, List<TileRect>> places = new(StringComparer.Ordinal);

    /// <summary>The fields marked in a place, oldest first.</summary>
    public IReadOnlyList<TileRect> In(string place) =>
        places.TryGetValue(place, out List<TileRect>? fields) ? fields : Array.Empty<TileRect>();

    /// <summary>Whether any place has a field.</summary>
    public bool IsEmpty => places.Count == 0;

    /// <summary>
    /// Mark a field. A field that lies wholly inside one that's there adds nothing; fields that lie wholly
    /// inside the new one are replaced by it. Returns whether anything changed.
    /// </summary>
    public bool Add(string place, TileRect field)
    {
        if (string.IsNullOrEmpty(place) || field.Width < 1 || field.Height < 1 || field.Width > MaxSide || field.Height > MaxSide)
            return false;
        if (!places.TryGetValue(place, out List<TileRect>? fields))
            places[place] = fields = new List<TileRect>();
        foreach (TileRect old in fields)
        {
            if (old.Contains(field))
                return false;
        }
        fields.RemoveAll(field.Contains);
        fields.Add(field);
        return true;
    }

    /// <summary>Unmark the field under a tile (the newest, if they overlap there). Returns whether there was one.</summary>
    public bool RemoveAt(string place, int x, int y)
    {
        if (!places.TryGetValue(place, out List<TileRect>? fields))
            return false;
        for (int i = fields.Count - 1; i >= 0; i--)
        {
            if (!fields[i].Contains(x, y))
                continue;
            fields.RemoveAt(i);
            if (fields.Count == 0)
                places.Remove(place);
            return true;
        }
        return false;
    }

    /// <summary>Unmark this very field (not another that overlaps it). Returns whether it was there.</summary>
    public bool Remove(string place, TileRect field)
    {
        if (!places.TryGetValue(place, out List<TileRect>? fields) || !fields.Remove(field))
            return false;
        if (fields.Count == 0)
            places.Remove(place);
        return true;
    }

    /// <summary>The field under a tile (the newest, if they overlap there), or null.</summary>
    public TileRect? At(string place, int x, int y)
    {
        IReadOnlyList<TileRect> fields = In(place);
        for (int i = fields.Count - 1; i >= 0; i--)
        {
            if (fields[i].Contains(x, y))
                return fields[i];
        }
        return null;
    }

    /// <summary>Unmark every field in a place. Returns whether there were any.</summary>
    public bool Clear(string place) => places.Remove(place);

    /// <summary>Whether a tile is inside a marked field.</summary>
    public bool Contains(string place, int x, int y)
    {
        foreach (TileRect field in In(place))
        {
            if (field.Contains(x, y))
                return true;
        }
        return false;
    }

    /// <summary>The marks as one line of text: <c>place=x,y,w,h;x,y,w,h|place=...</c>, with place names escaped.</summary>
    public string Save()
    {
        var text = new StringBuilder();
        foreach (KeyValuePair<string, List<TileRect>> place in places)
        {
            if (place.Value.Count == 0)
                continue;
            if (text.Length > 0)
                text.Append('|');
            text.Append(Uri.EscapeDataString(place.Key)).Append('=');
            for (int i = 0; i < place.Value.Count; i++)
            {
                TileRect field = place.Value[i];
                if (i > 0)
                    text.Append(';');
                text.Append(CultureInfo.InvariantCulture, $"{field.X},{field.Y},{field.Width},{field.Height}");
            }
        }
        return text.ToString();
    }

    /// <summary>Read marks back. Anything that doesn't make sense is skipped, so a damaged save costs a field, not the game.</summary>
    public static FieldMarks Load(string? text)
    {
        var marks = new FieldMarks();
        if (string.IsNullOrWhiteSpace(text))
            return marks;
        foreach (string part in text.Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            int equals = part.IndexOf('=');
            if (equals <= 0)
                continue;
            string place;
            try
            {
                place = Uri.UnescapeDataString(part.Substring(0, equals));
            }
            catch (UriFormatException)
            {
                continue;
            }
            foreach (string field in part.Substring(equals + 1).Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] numbers = field.Split(',');
                if (numbers.Length == 4
                    && int.TryParse(numbers[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int x)
                    && int.TryParse(numbers[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int y)
                    && int.TryParse(numbers[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int width)
                    && int.TryParse(numbers[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int height))
                    marks.Add(place, new TileRect(x, y, width, height));
            }
        }
        return marks;
    }
}
