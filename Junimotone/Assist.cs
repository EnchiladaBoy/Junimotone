using System;
using StardewModdingAPI;

namespace Junimotone;

/// <summary>Shared services for the menu (set up once in <see cref="ModEntry"/>).</summary>
internal static class Assist
{
    private static Func<ModConfig> getConfig = null!;
    private static Action saveConfig = null!;

    /// <summary>The current settings.</summary>
    public static ModConfig Config => getConfig();

    public static IMonitor Monitor { get; private set; } = null!;

    /// <summary>Settings changed and should be written to <c>config.json</c> soon.</summary>
    public static bool Dirty { get; private set; }

    /// <summary>When the last change was made (game ticks).</summary>
    public static int LastChangeTick { get; private set; }

    /// <summary>Whether the mod is running (false until it has started, and if it switched itself off).</summary>
    public static bool Ready { get; private set; }

    public static void Init(Func<ModConfig> getConfig, Action saveConfig, IMonitor monitor)
    {
        Assist.getConfig = getConfig;
        Assist.saveConfig = saveConfig;
        Monitor = monitor;
        Ready = true;
    }

    /// <summary>Record that a setting changed (saved after a short pause, or when the menu closes).</summary>
    public static void Changed()
    {
        Dirty = true;
        LastChangeTick = StardewValley.Game1.ticks;
    }

    /// <summary>Write the settings now if anything changed.</summary>
    public static void SaveConfig()
    {
        if (!Dirty)
            return;
        Dirty = false;
        saveConfig();
    }
}
