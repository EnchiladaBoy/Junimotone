using System.Collections.Generic;
using System.Linq;
using Junimotone;
using StardewValley;
using StardewValley.Menus;

namespace JunimotoneTestSave;

/// <summary>The tabs this add-on puts in Junimotone's menu.</summary>
internal static class TestPages
{
    public static void Register()
    {
        // In a test save the tools get a tab each, so neither set is hidden below the other.
        Addons.AddTab(new AddonTab("test-fishing", "Fishing tests", "(O)166", title => !title && TestSave.IsActive, Fishing));
        Addons.AddTab(new AddonTab("test-combat", "Combat tests", "(O)766", title => !title && TestSave.IsActive, Combat));
        Addons.AddTab(new AddonTab("test-farming", "Farming tests", "(O)472", title => !title && TestSave.IsActive, Farming));
        Addons.AddTab(new AddonTab("test-festivals", "Festival tests", "(O)176", title => !title && TestSave.IsActive, Festivals));
        // Anywhere else: how to get a test save.
        Addons.AddTab(new AddonTab("test", "Test save", "(O)166", title => title || !TestSave.IsActive, page =>
        {
            if (page.TitleMode)
                FromTitle(page);
            else
                Elsewhere(page);
        }));
    }

    private static void FromTitle(IAddonPage page)
    {
        page.Header("Test save");
        page.Note("Makes a throwaway farm called Assist Test, and starts you at a test pond and fighting meadow with every rod, tackle, bait and weapon, Fishing and Combat at level 10, and test tools on this page.");
        page.Note("Test tools only work in a test save. Your real farms and co-op saves are never changed.");
        page.Button("Create test save", () =>
        {
            if (Game1.activeClickableMenu is TitleMenu title)
            {
                TestAddon.Save();
                TestSave.Create(title);
            }
        }, "Starts the new farm right away (it saves the next time you sleep, like any farm).");
    }

    /// <summary>In a save that isn't a test save: how to get one.</summary>
    private static void Elsewhere(IAddonPage page)
    {
        page.Header("Test tools");
        page.Note($"These only work in a test save. To make one, go back to the title screen and press {Addons.MenuKey}, then pick Create test save on this page.");
    }

    private static void Fishing(IAddonPage page)
    {
        TestSettings t = TestAddon.Settings;
        TestTools tools = TestAddon.Tools;

        page.Header("Fishing tests");
        page.Button("Go to the test pond", () => { page.CloseMenu(); tools.GoToPond(); },
            "Warps you to the bank of the test pond, facing the water.");
        var fish = new List<(string, string)> { ("", "Normal fish") };
        fish.AddRange(TestTools.CatchableFish().Select(f => (f.Id, f.Label)));
        page.Selector("Fish", fish, () => t.Fish, v => { t.Fish = v; TestAddon.Changed(); },
            "Which fish bites, anywhere in this save (the number is its difficulty). Normal fish: whatever lives there (random fish at the test pond).");
        page.Checkbox("Every catch has a chest", () => t.AlwaysTreasure, v => { t.AlwaysTreasure = v; TestAddon.Changed(); });
        page.Checkbox("Golden chests", () => t.GoldenTreasure, v => { t.GoldenTreasure = v; TestAddon.Changed(); },
            "Chests are golden (better loot).");
        page.Checkbox("Fish bite fast", () => t.FastBites, v => { t.FastBites = v; TestAddon.Changed(); },
            "A fish bites about half a second after the bobber lands.");
        page.Slider("Fishing level", 0, 10, 1, () => TestTools.GetSkill(Farmer.fishingSkill), v => TestTools.SetSkill(Farmer.fishingSkill, v), v => v.ToString(),
            "Sets your Fishing skill. Higher levels make the green bar taller.");
        page.Note("For monsters, see the Combat tests page (the slime).");
    }

    private static void Farming(IAddonPage page)
    {
        TestTools tools = TestAddon.Tools;

        page.Header("Farming tests");
        page.Button("Go to the farm", () => { page.CloseMenu(); tools.GoToFarm(); },
            "Warps you to the front of the farmhouse.");
        page.Button("Farm kit", () =>
        {
            TestSave.GiveFarmKit();
            Game1.playSound("coin");
            Game1.addHUDMessage(new HUDMessage("Backpack swapped for the farm kit") { noIcon = true });
        }, "Empties your backpack and gives you what the farm chores use: a watering can, a hoe, a scythe, a steel pickaxe and a steel axe, 40 Parsnip Seeds, 10 Bean Starters (a trellis crop), 20 Basic Fertilizer and 20 Field Snacks. Also a plain pickaxe and axe: throw the steel ones away to see a field with a boulder or a large stump turned down.");
        page.Button("Plant a test field", () =>
        {
            page.CloseMenu();
            int built = tools.BuildPlot(TestTools.PlantedPlot);
            Game1.addHUDMessage(new HUDMessage(built > 0 ? $"A test field, {built} tiles, to your right" : "No ground here that can be dug") { noIcon = true });
        }, $"Puts a field on the open ground to your right: two rows of thirsty parsnips, a row of ripe ones, ripe blueberries (which grow back) and ripe wheat (which needs the scythe), and two rows of empty soil. Then press {Addons.FarmKey}.");
        page.Button("Make an overgrown plot", () =>
        {
            page.CloseMenu();
            int built = tools.BuildPlot(TestTools.OvergrownPlot);
            Game1.addHUDMessage(new HUDMessage(built > 0 ? $"Overgrown ground, {built} tiles, to your right" : "No ground here that can be dug") { noIcon = true });
        }, $"Puts weeds, stones, twigs, grass, saplings and two trees on the open ground to your right. Mark a field over it (Farming page), then press {Addons.FarmKey} with seeds in your backpack: it clears the field, digs it, plants and waters.");
        page.Button("Heal", tools.Heal, "Refill health and energy.");
        page.Note("Both plots only use ground that can be dug and has nothing on it, so stand somewhere open.");
    }

    private static void Festivals(IAddonPage page)
    {
        TestTools tools = TestAddon.Tools;

        page.Header("Festival tests");
        page.Note("Each button turns the calendar to the festival's day and takes you there, so the festival helper (the Festivals page) can be tried without waiting for the date.");
        page.Button("Hold the Egg Festival", () => { page.CloseMenu(); tools.HoldFestival("spring13"); },
            "Spring 13, in town. Talk to Lewis and say yes to start the egg hunt: the helper hunts the eggs for you. Nine wins it.");
        page.Button("Hold Spirit's Eve", () => { page.CloseMenu(); tools.HoldFestival("fall27", 1); },
            "Fall 27 of year 1, in town at night. The bar at the top of the screen has a button that walks you through the maze to the Golden Pumpkin.");
        page.Button("Hold Spirit's Eve, an even year", () => { page.CloseMenu(); tools.HoldFestival("fall27", 2); },
            "The same in year 2, when the maze's chest is somewhere else and holds a Prize Ticket.");
        page.Button("Hold the Festival of Ice", () => { page.CloseMenu(); tools.HoldFestival("winter8"); },
            "Winter 8, in the forest. Talk to Lewis and say yes to start the fishing contest: the helper walks to a hole in the ice and fishes. Five fish wins it.");
        page.Button("Hold the Stardew Valley Fair", () => { page.CloseMenu(); tools.HoldFestival("fall16"); },
            "Fall 16, in town, with at least 1,000g in your pocket. The fishing booth (50g a play) is in the bottom left of the square, and the strength test at its far right: start either as usual and the helper plays it.");
        page.Note("A festival ends the way it always does: the game sends you home that evening. The date stays where the button put it.");
    }

    private static void Combat(IAddonPage page)
    {
        TestSettings t = TestAddon.Settings;
        TestTools tools = TestAddon.Tools;

        page.Header("Combat tests");
        page.Button("Go to the meadow", () => { page.CloseMenu(); tools.GoToArena(); },
            "Warps you to the open meadow in the test area, away from the pond. Monsters turn up around you a moment later.");
        page.Checkbox("Monsters in the meadow", () => t.StockMeadow, v => { t.StockMeadow = v; TestAddon.Changed(); },
            "While you're in the meadow (anywhere in the test area well away from the pond), monsters of the kind below keep coming: some as you arrive, and more a couple of seconds after the last one falls.\n\nThey vanish when you walk back to the pond, so nothing bothers you while you fish.");
        page.Selector("Monster", TestTools.MonsterKinds.Select(k => (k.Name, k.Name)).ToList(), () => t.Monster, v => { t.Monster = v; TestAddon.Changed(); },
            "The kind that turns up in the meadow, and that the button below spawns.");
        page.Slider("How many", 1, 10, 1, () => t.MonsterCount, v => { t.MonsterCount = v; TestAddon.Changed(); }, v => v.ToString());
        page.Button("Spawn around me", () =>
        {
            page.CloseMenu();
            int placed = tools.SpawnMonsters(t.Monster, t.MonsterCount);
            Game1.addHUDMessage(new HUDMessage(placed > 0 ? $"{placed} × {t.Monster}" : "No room here to spawn monsters") { noIcon = true });
        }, "Spawns them in a ring 4 to 6 tiles from you. Works anywhere in this save.");
        page.Button("Remove monsters here", () =>
        {
            int removed = tools.RemoveMonsters();
            Game1.playSound("drumkit6");
            Game1.addHUDMessage(new HUDMessage($"Removed {removed} monster{(removed == 1 ? "" : "s")}") { noIcon = true });
        });
        page.Checkbox("You can't die", () => t.NoDeath, v => { t.NoDeath = v; TestAddon.Changed(); },
            "Your health never drops below 1, so you can test blocking without being sent to the clinic.");
        page.Button("Heal", tools.Heal, "Refill health and energy.");
        page.Slider("Combat level", 0, 10, 1, () => TestTools.GetSkill(Farmer.combatSkill), v => TestTools.SetSkill(Farmer.combatSkill, v), v => v.ToString());
        page.Slider("Mine floor", 1, 320, 1, () => t.MineLevel, v => { t.MineLevel = v; TestAddon.Changed(); }, v => v > 120 ? $"Skull Cavern {v - 120}" : v.ToString(),
            "Floor for the button below. Slimes and bugs early on, frost monsters from 40, lava ones from 80. Past 120 is the Skull Cavern.");
        page.Button("Go to the mines", () => { page.CloseMenu(); tools.GoToMines(t.MineLevel); },
            $"Warps you to that floor. To try the mine descent there, take the mining kit below first, then press {Addons.MineKey}.");
        page.Button("Mining kit", () =>
        {
            TestSave.GiveMiningKit();
            Game1.playSound("coin");
            Game1.addHUDMessage(new HUDMessage("Backpack swapped for the mining kit") { noIcon = true });
        }, "Empties your backpack and gives you what a mine descent uses: the Galaxy Sword, a Rusty Sword, an iridium pickaxe, a plain pickaxe, 20 Field Snacks and 10 Salads. (Put the pickaxe you want it to use in; it takes the best one.)");
        page.Button("Fishing and combat gear", () =>
        {
            TestSave.GiveTestGear();
            Game1.playSound("coin");
            Game1.addHUDMessage(new HUDMessage("Backpack swapped for the test gear") { noIcon = true });
        }, "Empties your backpack and gives you the rods, tackle, bait and weapons the test save starts with.");
    }
}
