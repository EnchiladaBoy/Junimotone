using System;
using StardewModdingAPI;
using StardewValley;

namespace JunimotoneTestSave;

/// <summary>Shared state for the add-on's tabs and tools (set up once in <see cref="ModEntry"/>).</summary>
internal static class TestAddon
{
    private static Action save = null!;

    /// <summary>The add-on's settings.</summary>
    public static TestSettings Settings { get; private set; } = null!;

    public static TestTools Tools { get; private set; } = null!;

    public static IMonitor Monitor { get; private set; } = null!;

    /// <summary>Settings changed and should be written to the add-on's <c>config.json</c> soon.</summary>
    public static bool Dirty { get; private set; }

    /// <summary>When the last change was made (game ticks).</summary>
    public static int LastChangeTick { get; private set; }

    public static void Init(TestSettings settings, TestTools tools, IMonitor monitor, Action save)
    {
        Settings = settings;
        Tools = tools;
        Monitor = monitor;
        TestAddon.save = save;
    }

    /// <summary>Record that a setting changed (saved a second later).</summary>
    public static void Changed()
    {
        Dirty = true;
        LastChangeTick = Game1.ticks;
    }

    /// <summary>Write the settings now if anything changed.</summary>
    public static void Save()
    {
        if (!Dirty)
            return;
        Dirty = false;
        save();
    }
}
