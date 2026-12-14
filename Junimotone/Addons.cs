using System;
using System.Collections.Generic;

namespace Junimotone;

/// <summary>
/// What an add-on mod can do with Junimotone: put its own tabs in the settings menu. An add-on lists
/// Junimotone as a dependency in its manifest, references <c>Junimotone.dll</c>, and calls
/// <see cref="AddTab"/> from its <c>Entry</c>.
/// </summary>
public static class Addons
{
    private static readonly List<AddonTab> tabs = new();

    /// <summary>Whether Junimotone is running. False if it switched itself off; an add-on should then do nothing.</summary>
    public static bool Ready => Assist.Ready;

    /// <summary>The key that opens the menu, as text ("F7"), for messages.</summary>
    public static string MenuKey => Ready ? KeyText(Assist.Config.MenuKey) : "";

    /// <summary>The key that starts a mine descent, as text.</summary>
    public static string MineKey => Ready ? KeyText(Assist.Config.MineKey) : "";

    /// <summary>The key that starts the farm chores, as text.</summary>
    public static string FarmKey => Ready ? KeyText(Assist.Config.FarmKey) : "";

    /// <summary>Add a tab after Junimotone's own. A tab with the same name replaces the earlier one.</summary>
    public static void AddTab(AddonTab tab)
    {
        if (tab is null)
            throw new ArgumentNullException(nameof(tab));
        tabs.RemoveAll(t => t.Name == tab.Name);
        tabs.Add(tab);
    }

    /// <summary>The tabs add-ons have added, in the order they were added.</summary>
    internal static IReadOnlyList<AddonTab> Tabs => tabs;

    private static string KeyText(StardewModdingAPI.Utilities.KeybindList keys) => keys.IsBound ? keys.ToString() : "(no key)";
}

/// <summary>A tab an add-on puts in the menu.</summary>
public sealed class AddonTab
{
    /// <param name="name">Internal name; unique among all tabs.</param>
    /// <param name="label">Shown when hovering the tab.</param>
    /// <param name="iconItemId">Qualified ID of the item drawn on the tab, like <c>(O)166</c>.</param>
    /// <param name="isShown">Whether to show the tab; the argument is true when the menu is opened from the title screen (no save loaded).</param>
    /// <param name="build">Add the tab's rows. Called each time the tab is opened.</param>
    public AddonTab(string name, string label, string iconItemId, Func<bool, bool> isShown, Action<IAddonPage> build)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
        Label = label ?? throw new ArgumentNullException(nameof(label));
        IconItemId = iconItemId ?? throw new ArgumentNullException(nameof(iconItemId));
        IsShown = isShown ?? throw new ArgumentNullException(nameof(isShown));
        Build = build ?? throw new ArgumentNullException(nameof(build));
    }

    public string Name { get; }
    public string Label { get; }
    public string IconItemId { get; }
    public Func<bool, bool> IsShown { get; }
    public Action<IAddonPage> Build { get; }
}

/// <summary>A tab being filled in: rows are added top to bottom. A tooltip shows when a row is hovered.</summary>
public interface IAddonPage
{
    /// <summary>Whether the menu was opened from the title screen (no save is loaded).</summary>
    bool TitleMode { get; }

    /// <summary>A section title, drawn in the game's header lettering.</summary>
    void Header(string text);

    /// <summary>A paragraph, wrapped to the menu's width.</summary>
    void Note(string text);

    /// <summary>A button that runs an action.</summary>
    void Button(string label, Action action, string? tooltip = null);

    /// <summary>A check box.</summary>
    void Checkbox(string label, Func<bool> get, Action<bool> set, string? tooltip = null);

    /// <summary>A slider over whole numbers; <paramref name="format"/> turns the value into the text beside it.</summary>
    void Slider(string label, int min, int max, int step, Func<int> get, Action<int> set, Func<int, string> format, string? tooltip = null);

    /// <summary>A choice stepped through with plus and minus buttons.</summary>
    void Selector(string label, IReadOnlyList<(string Value, string Label)> choices, Func<string> get, Action<string> set, string? tooltip = null);

    /// <summary>Close the menu without the closing sound (for a button that sends the player somewhere).</summary>
    void CloseMenu();
}
