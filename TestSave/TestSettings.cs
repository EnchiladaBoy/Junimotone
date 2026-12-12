using System;

namespace JunimotoneTestSave;

/// <summary>Settings for the test tools (this add-on's <c>config.json</c>). They only do anything in a test save.</summary>
internal sealed class TestSettings
{
    /// <summary>Qualified item ID of the fish that bites, or empty for the normal fish.</summary>
    public string Fish { get; set; } = "";

    /// <summary>Every fishing minigame has a treasure chest.</summary>
    public bool AlwaysTreasure { get; set; } = true;

    /// <summary>Make the chests golden.</summary>
    public bool GoldenTreasure { get; set; }

    /// <summary>Fish bite within a second of the bobber landing.</summary>
    public bool FastBites { get; set; } = true;

    /// <summary>Your health never drops below 1.</summary>
    public bool NoDeath { get; set; } = true;

    /// <summary>While you're in the test area's meadow, keep monsters there (a new wave after each one is cleared).</summary>
    public bool StockMeadow { get; set; } = true;

    /// <summary>Monster to spawn (one of the names in <see cref="TestTools.MonsterKinds"/>).</summary>
    public string Monster { get; set; } = "Green Slime";

    /// <summary>How many monsters to spawn at once.</summary>
    public int MonsterCount { get; set; } = 3;

    /// <summary>Mine floor for the "go to the mines" button.</summary>
    public int MineLevel { get; set; } = 1;

    /// <summary>Keep values in range. Returns true if anything changed.</summary>
    public bool Normalize()
    {
        int count = Math.Clamp(MonsterCount, 1, 10);
        int level = Math.Clamp(MineLevel, 1, 320);
        bool changed = count != MonsterCount || level != MineLevel || Fish is null || Monster is null;
        MonsterCount = count;
        MineLevel = level;
        Fish ??= "";
        Monster ??= "Green Slime";
        return changed;
    }
}
