using HarmonyLib;
using Junimotone;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;

namespace JunimotoneTestSave;

/// <summary>
/// The Test Save add-on for Junimotone: a throwaway farm with a test pond, a fighting meadow and test
/// tools, reached from a tab it adds to Junimotone's menu. Nothing here does anything outside a test save.
/// </summary>
internal sealed class ModEntry : Mod
{
    private TestSettings settings = null!;
    private readonly TestRange range = new();
    private TestTools tools = null!;

    /// <summary>Warp to the test pond once the player is free (after the test save's first morning).</summary>
    private bool warpToPond;

    public override void Entry(IModHelper helper)
    {
        if (!Addons.Ready)
        {
            Monitor.Log("Junimotone is switched off (its own message above says why), so the Test Save add-on is off too.", LogLevel.Warn);
            return;
        }

        settings = helper.ReadConfig<TestSettings>();
        if (settings.Normalize())
            helper.WriteConfig(settings);
        tools = new TestTools(range);
        TestAddon.Init(settings, tools, Monitor, () => Helper.WriteConfig(settings));

        string missing = TestPatches.Apply(new Harmony(ModManifest.UniqueID), () => settings, tools);
        if (missing.Length > 0)
            Monitor.Log($"Couldn't find {missing} in this game version, so some test-save tools won't work.", LogLevel.Warn);

        TestPages.Register();
        Monitor.Log($"Test save add-on ready: {Addons.MenuKey} on the title screen, then the Test save tab.", LogLevel.Info);

        helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
        helper.Events.GameLoop.SaveLoaded += (_, _) => AttachRange();
        helper.Events.GameLoop.DayStarted += OnDayStarted;
        // The test area is never saved: it's taken out while the game writes the save (the first save of a new farm too).
        helper.Events.GameLoop.Saving += (_, _) => range.Detach();
        helper.Events.GameLoop.Saved += (_, _) => AttachRange();
        helper.Events.GameLoop.SaveCreating += (_, _) => range.Detach();
        helper.Events.GameLoop.SaveCreated += (_, _) => AttachRange();
        helper.Events.GameLoop.ReturnedToTitle += (_, _) => { range.Reset(); warpToPond = false; };
    }

    /// <summary>Once a tick, ahead of Junimotone's own tick, as when this was part of it.</summary>
    [EventPriority(EventPriority.High)]
    private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        // Settings from the tabs are saved a second after the last change.
        if (TestAddon.Dirty && Game1.ticks - TestAddon.LastChangeTick > 60)
            TestAddon.Save();

        if (!Context.IsWorldReady)
            return;
        TestPatches.OnUpdateTicked();
        tools.UpdateMeadow(settings);
        if (warpToPond && Context.IsPlayerFree && !Game1.fadeToBlack)
        {
            warpToPond = false;
            tools.GoToPond();
            Game1.addHUDMessage(new HUDMessage($"Test save ready. {Addons.MenuKey}: test tools") { noIcon = true });
            Game1.addHUDMessage(new HUDMessage("Monsters appear when you walk away from the pond") { noIcon = true });
        }
    }

    private void OnDayStarted(object? sender, DayStartedEventArgs e)
    {
        if (!TestSave.IsActive)
            return;
        AttachRange();
        range.ClearMonsters();
        if (TestSave.SetUpIfNew())
        {
            warpToPond = true;
            Monitor.Log("Set up the test save: gear handed out, Fishing and Combat set to 10.", LogLevel.Info);
        }
    }

    private void AttachRange()
    {
        if (TestSave.IsActive)
            range.Attach();
    }
}
