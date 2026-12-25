using System;
using System.IO;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Junimotone.Combat;
using Junimotone.Farming;
using Junimotone.Festivals;
using Junimotone.Walking;
using Junimotone.Fishing;
using Junimotone.Foraging;
using Junimotone.Homing;
using Junimotone.Items;
using Junimotone.Menu;
using Junimotone.Mining;
using Junimotone.Quests;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Menus;

namespace Junimotone;

/// <summary>Assisted play: auto-fishing and combat help, done by pressing the game's own buttons for you.</summary>
internal sealed class ModEntry : Mod
{
    private ModConfig config = null!;
    private MinePilot minePilot = null!;
    private FarmPilot farmPilot = null!;
    private FieldMarker fieldMarker = null!;
    private WalkPilot walkPilot = null!;
    private QuestPilot questPilot = null!;
    private ErrandPilot errandPilot = null!;
    private ForagePilot foragePilot = null!;
    private FestivalPilot festivalPilot = null!;
    private HomePilot homePilot = null!;

    /// <summary>The tick a key-binding row took a button (so that press doesn't also trigger a hotkey).</summary>
    private int bindingTick = -1;

    /// <summary>The mod's ID and folder before 1.7.0, when it was called Stardew Assist.</summary>
    private const string OldModId = "local.StardewAssist";
    private const string OldFolderName = "StardewAssist";

    public override void Entry(IModHelper helper)
    {
        // Settings made under the old name carry over (the installer does this too; this is for a zip install).
        try
        {
            string own = Path.Combine(helper.DirectoryPath, "config.json");
            string old = Path.Combine(helper.DirectoryPath, "..", OldFolderName, "config.json");
            if (!File.Exists(own) && File.Exists(old))
            {
                File.Copy(old, own);
                Monitor.Log("Copied your settings over from the mod's old folder (it was called Stardew Assist).", LogLevel.Info);
            }
        }
        catch (Exception ex)
        {
            Monitor.Log($"Couldn't copy the settings from the mod's old folder: {ex.Message}", LogLevel.Warn);
        }

        // Two copies would press every button twice. The old one has to go first.
        if (helper.ModRegistry.IsLoaded(OldModId))
        {
            Monitor.Log("This mod used to be called Stardew Assist, and that copy is still installed. Close the game, delete the StardewAssist folder in Mods, and start again. Junimotone is switched off until then.", LogLevel.Error);
            return;
        }

        config = helper.ReadConfig<ModConfig>();
        if (config.Normalize())
            helper.WriteConfig(config);
        Assist.Init(() => config, () => Helper.WriteConfig(config), Monitor);

        var harmony = new Harmony(ModManifest.UniqueID);

        if (ReelPatch.Apply(harmony, Monitor, () => config))
            Monitor.Log($"Auto-fishing ready ({(config.AutoFishing ? "on" : "off")}, {config.FishingMode} mode; {config.FishingToggleKey} toggles).", LogLevel.Info);
        else
            Monitor.Log("This game version's fishing minigame doesn't match what the mod expects, so auto-fishing is disabled. Check for an update to the mod.", LogLevel.Error);

        // The way-home safeguard goes before the pilots it hands the farmer to.
        homePilot = new HomePilot(() => config, Monitor);
        helper.Events.GameLoop.UpdateTicking += (_, _) => homePilot.Update();
        helper.Events.Display.RenderedHud += (_, e) => homePilot.DrawHud(e.SpriteBatch);
        helper.Events.GameLoop.DayStarted += (_, _) => { homePilot.Reset(); homePilot.Warm(); };

        // The mine descent goes first of the rest each tick, so that the combat assist sees the weapon it took out.
        minePilot = new MinePilot(() => config, Monitor);
        helper.Events.GameLoop.UpdateTicking += (_, _) => minePilot.Update();
        if (!PilotInput.Available)
            Monitor.Log("This game version has no slot for held movement keys, so the mine descent, the farm chores, walking to people and the way home are disabled. The rest still works.", LogLevel.Warn);

        // Tools the mod swings for the player land where they're aimed, pointer or no pointer.
        if (!MineActions.KeepAim(harmony))
            Monitor.Log("Couldn't find where this game version aims a tool. With a controller, the farm chores may miss tiles that aren't straight in front of the farmer.", LogLevel.Warn);

        // Farm chores, and the fields the player marks for them.
        if (!ActionPress.Apply(harmony))
            Monitor.Log("Couldn't find how this game version opens a chest, so the farm chores won't offer to fetch things from yours. The rest still works.", LogLevel.Warn);
        farmPilot = new FarmPilot(() => config, Monitor);
        fieldMarker = new FieldMarker(helper, () => config);
        helper.Events.GameLoop.UpdateTicking += (_, _) => farmPilot.Update();
        helper.Events.GameLoop.UpdateTicked += (_, _) => fieldMarker.Update();
        helper.Events.Display.RenderedWorld += (_, e) => fieldMarker.DrawWorld(e.SpriteBatch);
        helper.Events.Display.RenderedHud += (_, e) => fieldMarker.DrawHud(e.SpriteBatch);

        // The festivals' contests.
        festivalPilot = new FestivalPilot(helper, () => config, Monitor);
        helper.Events.GameLoop.UpdateTicking += (_, _) => festivalPilot.Update();
        helper.Events.Display.RenderedHud += (_, e) => festivalPilot.DrawHud(e.SpriteBatch);

        // Doing the quests in the journal. (Before the errand and the walk it hands the farmer to.)
        questPilot = new QuestPilot(() => config, Monitor);
        helper.Events.GameLoop.UpdateTicking += (_, _) => questPilot.Update();
        helper.Events.Display.RenderedHud += (_, e) => questPilot.DrawHud(e.SpriteBatch);
        helper.Events.GameLoop.DayEnding += (_, _) => questPilot.Reset();

        // Getting what's picked on the Items list. (Before the walk it hands the farmer to.)
        errandPilot = new ErrandPilot(() => config, Monitor);
        helper.Events.GameLoop.UpdateTicking += (_, _) => errandPilot.Update();
        helper.Events.Display.RenderedHud += (_, e) => errandPilot.DrawHud(e.SpriteBatch);
        helper.Events.GameLoop.DayEnding += (_, _) => errandPilot.Reset();

        // Gathering what grows wild. (Before the walk as well.)
        foragePilot = new ForagePilot(() => config, Monitor);
        helper.Events.GameLoop.UpdateTicking += (_, _) => foragePilot.Update();
        helper.Events.Display.RenderedHud += (_, e) => foragePilot.DrawHud(e.SpriteBatch);
        helper.Events.GameLoop.DayEnding += (_, _) => foragePilot.Reset();

        // The walk to someone picked on the People list.
        walkPilot = new WalkPilot(Monitor);
        helper.Events.GameLoop.UpdateTicking += (_, _) => walkPilot.Update();
        helper.Events.Display.RenderedHud += (_, e) => walkPilot.DrawHud(e.SpriteBatch);
        helper.Events.GameLoop.DayEnding += (_, _) => walkPilot.Reset();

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

        Monitor.Log($"Settings menu: {config.MenuKey} (in game or on the title screen).", LogLevel.Info);
        // A Mac laptop's top row is brightness, volume and the like unless fn is held.
        if (Constants.TargetPlatform == GamePlatform.Mac && UsesFunctionKeys(config.MenuKey, config.PeopleKey, config.ItemsKey, config.FishingToggleKey, config.CombatToggleKey, config.MineKey, config.FarmKey, config.HomeKey, config.ForageKey, config.QuestKey))
            Monitor.Log("On a Mac laptop's keyboard, hold fn while you press the F keys (unless they're set to act as standard function keys in System Settings > Keyboard).", LogLevel.Info);

        helper.Events.Input.ButtonsChanged += OnButtonsChanged;
        helper.Events.Input.ButtonPressed += OnButtonPressed;
        helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
        helper.Events.GameLoop.SaveLoaded += (_, _) => People.Whereabouts.Remember();
        helper.Events.GameLoop.DayStarted += (_, _) => People.Whereabouts.Remember();
        helper.Events.GameLoop.ReturnedToTitle += (_, _) => { FishingLoop.Reset(); minePilot.Reset(); farmPilot.Reset(); questPilot.Reset(); errandPilot.Reset(); foragePilot.Reset(); walkPilot.Reset(); homePilot.Reset(); festivalPilot.Reset(); fieldMarker.Forget(); People.Whereabouts.Reset(); WantList.Reset(); Hints.Reset(); Finder.ForgetShelves(); ItemsPage.Forget(); };
        helper.Events.Display.RenderedActiveMenu += OnRenderedActiveMenu;
    }

    /*********
    ** Input
    *********/
    private void OnButtonPressed(object? sender, ButtonPressedEventArgs e)
    {
        // Marking fields: the clicks and Esc are the marker's.
        if (fieldMarker.OnButtonPressed(e))
            return;
        // A click on the festival helper's button.
        if (festivalPilot.OnButtonPressed(e))
            return;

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
        if (bindingTick == Game1.ticks || (menu is not null && menu.IsListening) || ItemsPage.Typing)
            return;

        if (config.MenuKey.JustPressed())
        {
            ToggleMenu(menu);
            return;
        }
        if (config.ItemsKey.JustPressed() && Context.IsWorldReady)
        {
            if (menu is null)
                ToggleMenu(null, Pages.IndexOf(Pages.ItemsTab, titleMode: false));
            else if (menu.CurrentTabName == Pages.ItemsTab)
                ToggleMenu(menu);
            else
                menu.ShowTab(Pages.ItemsTab);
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
        if (config.HomeKey.JustPressed() && (menu is null || HomePilot.GoingHere))
        {
            homePilot.Toggle();
            return;
        }
        // (F5, F10, F2 and F1 or whatever they've been changed to. The first press of any of them stops what's walking the farmer.)
        bool start = config.MineKey.JustPressed() || config.FarmKey.JustPressed() || config.ForageKey.JustPressed() || config.QuestKey.JustPressed();
        if (HomePilot.GoingHere && start)
        {
            homePilot.CallOff();
            return;
        }
        if (QuestPilot.ActiveHere && start)
        {
            questPilot.Stop();
            return;
        }
        if (ErrandPilot.ActiveHere && start)
        {
            errandPilot.Stop();
            return;
        }
        if (ForagePilot.ActiveHere && start)
        {
            foragePilot.Stop();
            return;
        }
        if ((config.ForageKey.JustPressed() || config.QuestKey.JustPressed()) && menu is null && !fieldMarker.Marking)
        {
            if (FarmPilot.ActiveHere)
                farmPilot.Stop("Farming stopped");
            else if (MinePilot.ActiveHere)
                minePilot.Stop("Mine descent stopped");
            else if (WalkPilot.ActiveHere)
                walkPilot.Stop();
            else if (config.ForageKey.JustPressed())
                foragePilot.Toggle();
            else if (Game1.activeClickableMenu is null)
                questPilot.Toggle();
            return;
        }
        if (config.MineKey.JustPressed() && (menu is null || MinePilot.ActiveHere))
        {
            // One of the three at a time: they'd fight over the movement keys.
            // (The farm chores walk from building to building: that walk is theirs.)
            if (FarmPilot.ActiveHere)
                farmPilot.Stop("Farming stopped");
            else if (WalkPilot.ActiveHere)
                walkPilot.Stop();
            else
                minePilot.Toggle();
        }
        if (config.FarmKey.JustPressed() && (menu is null || FarmPilot.ActiveHere))
        {
            // While marking fields, the farming key is "done, now start".
            if (WalkPilot.ActiveHere && !FarmPilot.ActiveHere)
                walkPilot.Stop();
            else if (fieldMarker.Marking)
                fieldMarker.FinishAndStart();
            else if (MinePilot.ActiveHere)
                minePilot.Stop("Mine descent stopped");
            else
                farmPilot.Toggle();
        }
    }

    /// <summary>Whether any of these key bindings has one of the F keys in it.</summary>
    private static bool UsesFunctionKeys(params KeybindList?[] lists)
    {
        foreach (KeybindList? list in lists)
        {
            if (list is null)
                continue;
            foreach (Keybind keybind in list.Keybinds)
            {
                foreach (SButton button in keybind.Buttons)
                {
                    if (button >= SButton.F1 && button <= SButton.F24)
                        return true;
                }
            }
        }
        return false;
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
        FishingLoop.Update();
    }

    /// <summary>On the title screen, show which key opens the menu.</summary>
    private void OnRenderedActiveMenu(object? sender, RenderedActiveMenuEventArgs e)
    {
        if (Game1.activeClickableMenu is not TitleMenu || TitleMenu.subMenu is not null || !config.MenuKey.IsBound)
            return;
        Utility.drawTextWithShadow(e.SpriteBatch, $"{config.MenuKey}: Junimotone", Game1.smallFont, new Vector2(16f, 16f), Game1.textColor);
    }
}
