using System.Collections.Generic;
using System.Text;

namespace Junimotone.Core;

/// <summary>One kind of thing a clearing left standing, how many, and the tool that would have taken it.</summary>
/// <param name="Name">What it is, as one of them ("boulder", "large stump", "weeds").</param>
/// <param name="Count">How many.</param>
/// <param name="Tool">The tool it takes ("pickaxe").</param>
/// <param name="Grade">The least grade of that tool that breaks it ("steel"), or empty if any will do and there's none in the backpack.</param>
public readonly record struct LeftItem(string Name, int Count, string Tool, string Grade);

/// <summary>
/// Says what a clearing left behind and why: "left: 2 boulders (need a steel pickaxe), 1 large stump
/// (needs a copper axe)". Words only, so it's tested without the game.
/// </summary>
public static class LeftBehind
{
    /// <summary>The sentence, or an empty string if nothing was left.</summary>
    public static string Describe(IReadOnlyList<LeftItem> items)
    {
        var text = new StringBuilder();
        foreach (LeftItem item in items)
        {
            if (item.Count <= 0)
                continue;
            text.Append(text.Length == 0 ? "left: " : ", ");
            text.Append(item.Count).Append(' ').Append(item.Count == 1 ? One(item.Name) : Many(item.Name));
            string tool = item.Grade.Length > 0 ? $"{item.Grade} {item.Tool}" : item.Tool;
            text.Append(" (").Append(item.Count == 1 ? "needs " : "need ").Append(Article(tool)).Append(' ').Append(tool).Append(')');
        }
        return text.ToString();
    }

    /// <summary>The name for one of them. (Weeds and grass don't come in ones.)</summary>
    private static string One(string name) => name switch
    {
        "weeds" => "clump of weeds",
        "grass" => "patch of grass",
        _ => name,
    };

    private static string Many(string name) => name switch
    {
        "weeds" => "clumps of weeds",
        "grass" => "patches of grass",
        "bush" => "bushes",
        _ => name + "s",
    };

    private static string Article(string word) => word.Length > 0 && "aeiou".IndexOf(char.ToLowerInvariant(word[0])) >= 0 ? "an" : "a";
}
