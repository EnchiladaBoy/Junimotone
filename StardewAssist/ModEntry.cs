using System;
using HarmonyLib;
using Microsoft.Xna.Framework;
using StardewAssist.Combat;
using StardewAssist.Fishing;
using StardewAssist.Menu;
using StardewAssist.Mining;
using StardewAssist.Testing;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Menus;

namespace StardewAssist;

/// <summary>Assisted play: auto-fishing and combat help, done by pressing the game's own buttons for you.</summary>
internal sealed class ModEntry : Mod
{
    private ModConfig config = null!;
    private readonly TestRange testRange = new();
    private TestTools testTools = null!;
    private MinePilot minePilot = null!;

    /// <summary>The tick a key-binding row took a button (so that press doesn't also trigger a hotkey).</summary>
    private int bindingTick = -1;

    /// <summary>Warp to the test pond once the player is free (after the test save's first morning).</summary>
    private bool warpToPond;

    public override void Entry(IModHelper helper)
    {
        config = helper.ReadConfig<ModConfig>();
        if (config.Normalize())
            helper.WriteConfig(config);
        testTools = new TestTools(testRange);
        Assist.Init(() => config, () => Helper.WriteConfig(config), Monitor, testTools);

        var harmony = new Harmony(ModManifest.UniqueID);

        if (ReelPatch.Apply(harmony, Monitor, () => config))
            Monitor.Log($"Auto-fishing ready ({(config.AutoFishing ? "on" : "off")}, {config.FishingMode} mode; {config.FishingToggleKey} toggles).", LogLevel.Info);
        else
            Monitor.Log("This game version's fishing minigame doesn't match what the mod expects, so auto-fishing is disabled. Check for an update to the mod.", LogLevel.Error);

        // The mine descent goes first each tick, so that the combat assist sees the weapon it took out.
        minePilot = new MinePilot(() => config, Monitor);
        helper.Events.GameLoop.UpdateTicking += (_, _) => minePilot.Update();
        if (!PilotInput.Available)
            Monitor.Log("This game version has no slot for held movement keys, so the mine descent is disabled. The rest still works.", LogLevel.Warn);

        new CombatAssist(() => config, Monitor).Register(helper.Events);
        FishingLoop.Init(() => config, Monitor);
        string missingRod = RodAssist.Apply(harmony, Monitor, () => config);
        if (missingRod.Length > 0)
            Monitor.Log($"Couldn't find {missingRod} in this game version, so aiming, casting, hooking and casting again are left to you. Reeling still works.", LogLevel.Warn);

        string missing = CombatPatches.Apply(harmony);
        if (missing.Length == 0)
            Monitor.Log($"Combat assist ready ({(config.CombatAssist ? "on" : "off")}; {config.CombatToggleKey} toggles).", LogLevel.Info);
        else
            Monitor.Log($"Couldn't find {missing} in this game version, so that part of combat assist is disabled. The rest still works.", LogLevel.Warn);

        string missingTest = TestPatches.Apply(harmony, () => config, testTools);
        if (missingTest.Length > 0)
            Monitor.Log($"Couldn't find {missingTest} in this game version, so some test-save tools won't work.", LogLevel.Warn);
        Monitor.Log($"Settings menu: {config.MenuKey} (in game or on the title screen).", LogLevel.Info);

        helper.Events.Input.ButtonsChanged += OnButtonsChanged;
        helper.Events.Input.ButtonPressed += OnButtonPressed;
        helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
        helper.Events.GameLoop.SaveLoaded += (_, _) => AttachTestRange();
        helper.Events.GameLoop.SaveLoaded += (_, _) => People.Whereabouts.Remember();
        helper.Events.GameLoop.DayStarted += (_, _) => People.Whereabouts.Remember();
        helper.Events.GameLoop.DayStarted += OnDayStarted;
        // The test area is never saved: it's taken out while the game writes the save (the first save of a new farm too).
        helper.Events.GameLoop.Saving += (_, _) => testRange.Detach();
        helper.Events.GameLoop.Saved += (_, _) => AttachTestRange();
        helper.Events.GameLoop.SaveCreating += (_, _) => testRange.Detach();
        helper.Events.GameLoop.SaveCreated += (_, _) => AttachTestRange();
        helper.Events.GameLoop.ReturnedToTitle += (_, _) => { testRange.Reset(); warpToPond = false; FishingLoop.Reset(); minePilot.Reset(); People.Whereabouts.Reset(); };
        helper.Events.Display.RenderedActiveMenu += OnRenderedActiveMenu;
    }

    /*********
    ** Input
    *********/
    private void OnButtonPressed(object? sender, ButtonPressedEventArgs e)
    {
        // A key-binding row is waiting: it gets the button, and the game doesn't.
        AssistMenu? menu = AssistMenu.Current;
        if (menu is not null && menu.IsListening && menu.TryReceiveBinding(e.Button))
        {
            Helper.Input.Suppress(e.Button);
            bindingTick = Game1.ticks;
            return;
        }

        // The title screen keeps Esc to itself, so close our menu there ourselves (in game the menu handles it).
        if (menu is { IsTitleMode: true } && e.Button == SButton.Escape && menu.readyToClose())
        {
            Helper.Input.Suppress(e.Button);
            menu.Close();
        }
    }

    private void OnButtonsChanged(object? sender, ButtonsChangedEventArgs e)
    {
        AssistMenu? menu = AssistMenu.Current;
        if (bindingTick == Game1.ticks || (menu is not null && menu.IsListening))
            return;

        if (config.MenuKey.JustPressed())
        {
            ToggleMenu(menu);
            return;
        }
        if (config.PeopleKey.JustPressed() && Context.IsWorldReady)
        {
            // Open on the list of where everyone is; from another tab, switch to it; from it, close.
            if (menu is null)
                ToggleMenu(null, Pages.IndexOf(Pages.PeopleTab, titleMode: false));
            else if (menu.CurrentTabName == Pages.PeopleTab)
                ToggleMenu(menu);
            else
                menu.ShowTab(Pages.PeopleTab);
            return;
        }

        if (!Context.IsWorldReady)
            return;
        if (config.FishingToggleKey.JustPressed())
        {
            config.AutoFishing = !config.AutoFishing;
            Announce(config.AutoFishing ? "Auto-fishing on" : "Auto-fishing off");
        }
        if (config.CombatToggleKey.JustPressed())
        {
            config.CombatAssist = !config.CombatAssist;
            Announce(config.CombatAssist ? "Combat assist on" : "Combat assist off");
        }
        if (config.MineKey.JustPressed() && (menu is null || MinePilot.ActiveHere))
            minePilot.Toggle();
    }

    private void ToggleMenu(AssistMenu? open, int startTab = 0)
    {
        if (open is not null)
        {
            if (open.readyToClose())
                open.Close();
            return;
        }

        if (Context.IsWorldReady)
        {
            // Like the game's own menu: not during events, dialogue, other menus or the fishing minigame.
            if (!Context.IsPlayerFree)
                return;
            Game1.activeClickableMenu = new AssistMenu(titleMode: false, Math.Max(0, startTab));
            Game1.playSound("bigSelect");
        }
        else if (Game1.activeClickableMenu is TitleMenu title && TitleMenu.subMenu is null && !Game1.fadeToBlack)
        {
            title.ForceSubmenu(new AssistMenu(titleMode: true));
            Game1.playSound("bigSelect");
        }
    }

    private void Announce(string message)
    {
        Helper.WriteConfig(config);
        Game1.addHUDMessage(new HUDMessage(message) { noIcon = true });
        Monitor.Log(message, LogLevel.Info);
    }

    /*********
    ** Game loop
    *********/
    private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        // Settings from the menu are saved a second after the last change, or when it closes.
        if (Assist.Dirty && (AssistMenu.Current is null || Game1.ticks - Assist.LastChangeTick > 60))
            Assist.SaveConfig();

        if (!Context.IsWorldReady)
            return;
        TestPatches.OnUpdateTicked();
        testTools.UpdateMeadow(config.Test);
        FishingLoop.Update();
        if (warpToPond && Context.IsPlayerFree && !Game1.fadeToBlack)
        {
            warpToPond = false;
            testTools.GoToPond();
            Game1.addHUDMessage(new HUDMessage($"Test save ready. {config.MenuKey}: test tools") { noIcon = true });
            Game1.addHUDMessage(new HUDMessage("Monsters appear when you walk away from the pond") { noIcon = true });
        }
    }

    private void OnDayStarted(object? sender, DayStartedEventArgs e)
    {
        if (!TestSave.IsActive)
            return;
        AttachTestRange();
        testRange.ClearMonsters();
        if (TestSave.SetUpIfNew())
        {
            warpToPond = true;
            Monitor.Log("Set up the test save: gear handed out, Fishing and Combat set to 10.", LogLevel.Info);
        }
    }

    private void AttachTestRange()
    {
        if (TestSave.IsActive)
            testRange.Attach();
    }

    /// <summary>On the title screen, show which key opens the menu (where you create a test save).</summary>
    private void OnRenderedActiveMenu(object? sender, RenderedActiveMenuEventArgs e)
    {
        if (Game1.activeClickableMenu is not TitleMenu || TitleMenu.subMenu is not null || !config.MenuKey.IsBound)
            return;
        Utility.drawTextWithShadow(e.SpriteBatch, $"{config.MenuKey}: Stardew Assist", Game1.smallFont, new Vector2(16f, 16f), Game1.textColor);
    }
}
