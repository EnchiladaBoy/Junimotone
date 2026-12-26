using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;

namespace JunimotoneLab;

/// <summary>
/// Cases on a save that has just been loaded (<see cref="Scenario.Loaded"/>), the way everybody plays. Until somebody walks
/// into a place, the game has it as it was made: the landslide of the first days lies on the mountain's road, the bridge to
/// the quarry is broken, whatever the year. A lab that makes its own save and has been everywhere never sees that. So:
/// the date is set, the farmer sleeps (which saves), the game goes back to the title, and the save is loaded again.
/// </summary>
internal sealed partial class LabEntry
{
    private enum LoadStep { GoHome, Sleep, Quit, Load, Wait }

    private LoadStep loadStep;
    private int loadSince;
    private string loadSave = "";

    private void BeginLoading()
    {
        phase = Phase.Reloading;
        loadStep = LoadStep.GoHome;
        loadSince = Game1.ticks;
        loadSave = Constants.SaveFolderName ?? throw new InvalidOperationException("This game has no save");
        SkipEveryEvent();
        foreach (string line in scenario.Set)
        {
            // (The night adds the day.)
            string[] words = line.Split(' ');
            if (words[0] == "date")
                SetItemDate(words[1], int.Parse(words[2]) - 1, words.Length > 3 ? int.Parse(words[3]) : 1);
        }
        // (What's been mended is as the case says. It's in the save, so an earlier case's bridge would still be there.)
        foreach (string mail in new[] { "ccBoilerRoom", "ccCraftsRoom", "landslideDone" })
            Game1.player.mailReceived.Remove(mail);
        foreach (string mail in scenario.Mail)
            Game1.player.mailReceived.Add(mail);
        Game1.warpHome();
    }

    /// <summary>One step of it. True once the save has been loaded and the farmer is up.</summary>
    private bool StepLoading()
    {
        if (Game1.ticks - loadSince > TravelLimit)
        {
            Monitor.Log($"Lab: '{scenario.Name}' never got its save loaded (at {loadStep}, menu {Game1.activeClickableMenu?.GetType().Name}).", LogLevel.Error);
            phase = Phase.Between;
            waitUntil = Game1.ticks + 90;
            return false;
        }
        switch (loadStep)
        {
            case LoadStep.GoHome:
                if (Context.IsPlayerFree && !Game1.fadeToBlack && Game1.currentLocation is StardewValley.Locations.FarmHouse && Game1.ticks - loadSince > 30)
                {
                    // (Nothing to ship and no level to gain: the night goes straight to saving.)
                    Game1.player.newLevels.Clear();
                    Game1.getFarm().getShippingBin(Game1.player).Clear();
                    Game1.player.isInBed.Value = true;
                    saved = false;
                    Game1.NewDay(0f);
                    loadStep = LoadStep.Sleep;
                }
                else if (Game1.eventUp)
                    Game1.CurrentEvent?.skipEvent();
                else if (Game1.activeClickableMenu is not null)
                    Game1.exitActiveMenu();
                break;

            case LoadStep.Sleep:
                if (saved && Context.IsPlayerFree && !Game1.fadeToBlack && !Game1.newDay && Game1.activeClickableMenu is null)
                {
                    Game1.ExitToTitle();
                    loadStep = LoadStep.Quit;
                }
                else if (Game1.activeClickableMenu is LevelUpMenu level)
                {
                    // (The skills the test save starts with are shown the first night, two professions to pick between and all.)
                    level.isProfessionChooser = false;
                    level.isActive = false;
                    level.exitThisMenu(playSound: false);
                }
                else if (saved && Game1.eventUp)
                    Game1.CurrentEvent?.skipEvent();
                break;

            case LoadStep.Quit:
                if (!Context.IsWorldReady && Game1.activeClickableMenu is TitleMenu title && !Game1.fadeToBlack)
                {
                    title.skipToTitleButtons();
                    loadStep = LoadStep.Load;
                }
                break;

            case LoadStep.Load:
                SaveGame.Load(loadSave);
                Game1.exitActiveMenu();
                loadStep = LoadStep.Wait;
                break;

            case LoadStep.Wait:
                if (Context.IsWorldReady && Game1.eventUp)
                    Game1.CurrentEvent?.skipEvent();
                if (Context.IsWorldReady && Context.IsPlayerFree && !Game1.fadeToBlack)
                {
                    Monitor.Log($"Lab: loaded {loadSave}: day {Game1.stats.DaysPlayed}, standing in {Game1.currentLocation?.NameOrUniqueName}.", LogLevel.Info);
                    return true;
                }
                break;
        }
        return false;
    }

    /// <summary>Where the last case started from, and with what mail, if nobody has gone anywhere since the save was loaded for it.</summary>
    private string loadedFor = "";

    /// <summary>The night is over and the game has saved.</summary>
    private bool saved;
}
