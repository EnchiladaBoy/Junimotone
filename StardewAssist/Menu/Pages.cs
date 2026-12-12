using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewAssist.Core;
using StardewAssist.Mining;
using StardewAssist.People;
using StardewAssist.Testing;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Menus;

namespace StardewAssist.Menu;

/// <summary>One tab of the menu.</summary>
/// <param name="Name">Internal name.</param>
/// <param name="Label">Shown when hovering the tab.</param>
/// <param name="DrawIcon">Draw the tab at a position (already lifted if selected).</param>
/// <param name="Build">Add the tab's rows.</param>
internal sealed record PageInfo(string Name, string Label, Action<SpriteBatch, Vector2> DrawIcon, Action<PageBuilder> Build);

/// <summary>Collects a tab's rows and their hover descriptions.</summary>
internal sealed class PageBuilder
{
    private readonly List<OptionsElement> rows;
    private readonly Dictionary<OptionsElement, string> tooltips;

    public PageBuilder(List<OptionsElement> rows, Dictionary<OptionsElement, string> tooltips, int slotWidth, AssistMenu menu)
    {
        this.rows = rows;
        this.tooltips = tooltips;
        SlotWidth = slotWidth;
        Menu = menu;
    }

    public int SlotWidth { get; }

    public AssistMenu Menu { get; }

    /// <summary>A section title, drawn in the game's header lettering.</summary>
    public void Header(string text) => rows.Add(new OptionsElement(text));

    public T Add<T>(T row, string? tooltip = null) where T : OptionsElement
    {
        rows.Add(row);
        if (tooltip is not null)
            tooltips[row] = tooltip;
        return row;
    }

    /// <summary>A paragraph, wrapped to the menu's width (two lines per row).</summary>
    public void Note(string text)
    {
        string wrapped = Game1.parseText(text, Game1.smallFont, SlotWidth - 64);
        string[] lines = wrapped.Split('\n');
        for (int i = 0; i < lines.Length; i += 2)
            rows.Add(new NoteRow(string.Join("\n", lines.Skip(i).Take(2))));
    }
}

/// <summary>The menu's tabs and what's on them.</summary>
internal static class Pages
{
    public static IReadOnlyList<PageInfo> ForContext(bool titleMode)
    {
        var pages = new List<PageInfo>
        {
            new("fishing", "Fishing", (b, p) => ItemTab(b, p, "(T)IridiumRod"), Fishing),
            new("combat", "Combat", (b, p) => ItemTab(b, p, "(W)4"), Combat),
            new("mining", "Mining", (b, p) => ItemTab(b, p, "(T)Pickaxe"), Mine),
        };
        // The list of where everyone is needs a farm to be loaded.
        if (!titleMode)
            pages.Add(new(PeopleTab, "People", (b, p) => Tab(b, p, 2), Everyone));
        pages.Add(new("controls", "Controls", (b, p) => Tab(b, p, 6), Controls));
        if (!titleMode && TestSave.IsActive)
        {
            // In a test save the tools get a tab each, so neither set is hidden below the other.
            pages.Add(new("test-fishing", "Fishing tests", (b, p) => ItemTab(b, p, "(O)166"), TestFishing));
            pages.Add(new("test-combat", "Combat tests", (b, p) => ItemTab(b, p, "(O)766"), TestCombat));
        }
        else
            pages.Add(new("test", "Test save", (b, p) => ItemTab(b, p, "(O)166"), titleMode ? TestFromTitle : TestElsewhere));
        return pages;
    }

    /// <summary>The internal name of the tab that lists where everyone is.</summary>
    public const string PeopleTab = "people";

    /// <summary>The index of a tab by its internal name, or -1.</summary>
    public static int IndexOf(string name, bool titleMode)
    {
        IReadOnlyList<PageInfo> pages = ForContext(titleMode);
        for (int i = 0; i < pages.Count; i++)
        {
            if (pages[i].Name == name)
                return i;
        }
        return -1;
    }

    /*********
    ** Tabs
    *********/
    private static void Fishing(PageBuilder page)
    {
        ModConfig c = Assist.Config;
        bool On() => c.AutoFishing;
        bool Auto() => c.FishingMode == FishingMode.Auto;
        bool Custom() => c.AutoFishing && !Auto();

        page.Header("Fishing");
        page.Add(new CheckboxRow("Auto-fishing", () => c.AutoFishing, v => { c.AutoFishing = v; Assist.Changed(); }),
            $"Master switch for all the fishing help on this page. {Key(c.FishingToggleKey)} turns it on and off.");
        page.Add(new DropDownRow("Mode",
                new[]
                {
                    (nameof(FishingMode.Auto), "Auto"),
                    (nameof(FishingMode.Custom), "Custom"),
                },
                () => c.FishingMode.ToString(),
                v => { c.FishingMode = Enum.Parse<FishingMode>(v); Assist.Changed(); },
                On),
            "Auto: make one cast and it fishes by itself until you stop it. It turns you to face the best water, casts at the best power, hooks the fish, reels it in, takes the treasure and casts again. Landing the fish comes first, then the treasure chest, then a Perfect catch.\n\nTo stop, walk away after a catch or reel the line in yourself.\n\nCustom: pick what it does with the settings below.");

        // In Auto mode the rows below are locked and show what Auto does.
        page.Header("Custom mode");
        page.Add(new CheckboxRow("Face the best water", () => Auto() || c.AimCast, v => { c.AimCast = v; Assist.Changed(); }, Custom),
            "As a cast starts, you turn to face the best water you can reach from where you're standing: bubbles first, then the water furthest from shore. If the way you're already facing is as good as any other, you stay as you are.\n\nTurn this off to pick the direction yourself.");
        page.Add(new CheckboxRow("Perfect casts", () => Auto() || c.PerfectCast, v => { c.PerfectCast = v; Assist.Changed(); }, Custom),
            "Hold the button to start a cast and it lets go for you at full power (the \"MAX\" cast). If full power would overshoot the water or land somewhere worse, it uses the power that reaches the best spot instead: bubbles first, then deep water.");
        page.Add(new CheckboxRow("Hook the fish", () => Auto() || c.AutoHook, v => { c.AutoHook = v; Assist.Changed(); }, Custom),
            "When a fish bites, it's hooked for you a moment after the \"!\" appears.");
        page.Add(new CheckboxRow("Reel it in", () => Auto() || c.AutoReel, v => { c.AutoReel = v; Assist.Changed(); }, Custom),
            "Plays the reeling minigame for you, moving the bar the way a very good player would.");
        page.Add(new DropDownRow("After the fish",
                new[]
                {
                    (nameof(TreasureMode.Always), "Treasure, then Perfect"),
                    (nameof(TreasureMode.KeepPerfect), "Perfect, then treasure"),
                    (nameof(TreasureMode.Off), "Ignore treasure"),
                },
                () => c.TreasureInUse.ToString(),
                v => { c.Treasure = Enum.Parse<TreasureMode>(v); Assist.Changed(); },
                () => Custom() && c.AutoReel),
            "What reeling goes for once the fish is safe. Landing the fish always comes first.\n\nTreasure, then Perfect: collect every chest it safely can, even if the catch stops being Perfect.\n\nPerfect, then treasure: only collect a chest when the fish can stay in the bar the whole time.\n\nIgnore treasure: just catch the fish.");
        page.Add(new CheckboxRow("Keep fishing", () => Auto() || c.KeepFishing, v => { c.KeepFishing = v; Assist.Changed(); }, Custom),
            "After your first cast it carries on by itself: it puts each catch away, takes the treasure and casts again, at the best power.\n\nIt stops when you walk away after a catch, reel the line in yourself, open a menu or put the rod away. It also stops when another cast would exhaust you, or your pack is full.");
        page.Note("Hard fish only get their chest when it's safe, so some chests are skipped. With a Treasure Hunter on the rod, the fish can't get away while the bar is on the chest.");
    }

    private static void Combat(PageBuilder page)
    {
        ModConfig c = Assist.Config;
        bool On() => c.CombatAssist;
        bool Auto() => c.CombatMode == CombatMode.Auto;
        bool Custom() => c.CombatAssist && !Auto();

        page.Header("Combat");
        page.Add(new CheckboxRow("Combat assist", () => c.CombatAssist, v => { c.CombatAssist = v; Assist.Changed(); }),
            $"Master switch for all the fighting help on this page. {Key(c.CombatToggleKey)} turns it on and off.");
        page.Add(new DropDownRow("Mode",
                new[]
                {
                    (nameof(CombatMode.Auto), "Auto"),
                    (nameof(CombatMode.Custom), "Custom"),
                },
                () => c.CombatMode.ToString(),
                v => { c.CombatMode = Enum.Parse<CombatMode>(v); Assist.Changed(); },
                On),
            "Auto: hold a sword, dagger or club and it blocks, swings and knocks shots out of the air for you. You do the walking.\n\nCustom: pick what it does with the settings below.");

        // In Auto mode the rows below are locked and show what Auto does.
        page.Header("Custom mode");
        page.Add(new CheckboxRow("Block", () => Auto() || c.AutoBlock, v => { c.AutoBlock = v; Assist.Changed(); }, Custom),
            "With a sword, block the moment a monster touches you (the sword's right-click move). The block is never early, so it's never wasted. Blocks stop monsters, not shots.");
        page.Add(new CheckboxRow("Attack", () => Auto() || c.AutoAttack, v => { c.AutoAttack = v; Assist.Changed(); }, Custom),
            "With a sword, dagger or club, swing when the swing is sure to land, and only when nothing else can reach you before it ends. When a monster touches you and no block is ready, it swings at that monster: one that has just been hit can't hurt you.\n\nIt doesn't swing at monsters behind rocks or walls.");
        page.Add(new CheckboxRow("Hit shots away", () => Auto() || (c.AutoAttack && c.SwatShots), v => { c.SwatShots = v; Assist.Changed(); }, () => Custom() && c.AutoAttack),
            "Also swing at fireballs and other shots that are about to hit you. A swing destroys them.");
        page.Add(new CheckboxRow("Aim my swings", () => Auto() || c.MeleeAimbot, v => { c.MeleeAimbot = v; Assist.Changed(); }, Custom),
            "When you swing yourself, turn toward the monster the swing can hit.");
        page.Add(new CheckboxRow("Aim the slingshot", () => Auto() || c.SlingshotAimbot, v => { c.SlingshotAimbot = v; Assist.Changed(); }, Custom),
            "While you draw the slingshot, aim at the monster nearest your aim, leading moving targets.");

        page.Header("Slingshot aim");
        page.Add(new SliderRow("Slingshot range", 3, 20, 1, () => c.SlingshotRange, v => { c.SlingshotRange = v; Assist.Changed(); }, v => $"{v} tiles", () => c.AimsSlingshotForYou),
            "How far away a monster can be for the slingshot to lock on. Default 10.");
        page.Add(new SliderRow("Slingshot lock angle", 15, 180, 5, () => c.SlingshotLockAngle, v => { c.SlingshotLockAngle = v; Assist.Changed(); }, v => $"{v}°", () => c.AimsSlingshotForYou),
            "How far off your aim a monster can be and still be locked on to. Default 60.");
        page.Add(new ButtonRow("Reset slingshot aim", () =>
        {
            var defaults = new ModConfig();
            c.SlingshotRange = defaults.SlingshotRange;
            c.SlingshotLockAngle = defaults.SlingshotLockAngle;
            Assist.Changed();
            Game1.playSound("drumkit6");
        }), "Put the two settings above back to their defaults.");
    }

    private static void Mine(PageBuilder page)
    {
        ModConfig c = Assist.Config;
        MiningSettings m = c.Mining;
        AssistMenu menu = page.Menu;
        void Changed() => Assist.Changed();

        page.Header("Mine descent");
        if (!page.Menu.IsTitleMode)
        {
            page.Add(new ButtonRow(MinePilot.ActiveHere ? "Stop the descent" : "Start the descent", () =>
            {
                menu.Close(playSound: false);
                MinePilot.Instance?.Toggle();
            }), $"Goes down the Mines or the Skull Cavern for you, from the floor you're standing on. {Key(c.MineKey)} does the same as this button.\n\nIt walks, breaks rocks, fights, eats and takes ladders by itself. Your own movement keys take over while you hold them. {Key(c.MineKey)}, Esc or opening a menu stops it.\n\nYou need a pickaxe in your backpack, and a weapon if it's to fight. It can still get you knocked out: keep an eye on it.");
        }
        page.Add(new SliderRow("Stop at floor", 0, 300, 5, () => m.StopAtFloor, v => { m.StopAtFloor = v; Changed(); }, v => v == 0 ? "The bottom" : $"Floor {v}"),
            "It stops when it gets to this floor. \"The bottom\" is floor 120 in the Mines; the Skull Cavern has no bottom, so there it goes on until one of the rules below sends it home.");
        page.Add(new CheckboxRow("Know which rock hides the ladder", () => m.KnowLadderRock, v => { m.KnowLadderRock = v; Changed(); }),
            "The game decides at the start of the day which rocks will uncover a ladder. With this on, it works that out and goes for the quickest one. With it off, it breaks the nearest rocks until a ladder turns up, as you would.\n\nEither way nothing about the game is changed: it only chooses which rock to hit.");

        page.Header("What to collect");
        page.Add(new CheckboxRow("Ore and coal", () => m.MineOre, v => { m.MineOre = v; Changed(); }),
            "Copper, iron, gold, iridium and radioactive nodes, and coal.");
        page.Add(new CheckboxRow("Gems", () => m.MineGems, v => { m.MineGems = v; Changed(); }),
            "Gem nodes (diamond, ruby, emerald and the rest) and mystic stones.");
        page.Add(new CheckboxRow("Geodes", () => m.MineGeodes, v => { m.MineGeodes = v; Changed(); }));
        page.Add(new CheckboxRow("Barrels and crates", () => m.MineBarrels, v => { m.MineBarrels = v; Changed(); }));
        page.Add(new CheckboxRow("Pick things up", () => m.PickUpItems, v => { m.PickUpItems = v; Changed(); }),
            "Walk over what rocks and monsters drop, and pick up quartz, mushrooms and the like. Things your backpack has no room for are left.");
        page.Add(new SliderRow("How far out of the way", 0, 60, 5, () => m.DetourTiles, v => { m.DetourTiles = v; Changed(); }, v => v == 0 ? "Not at all" : $"{v} tiles"),
            "How much each thing may add to the trip down, counting walking and pickaxe swings. Higher collects more and goes down slower. Default 30.");

        page.Header("Monsters and holes");
        page.Add(new DropDownRow("Monsters",
                new[]
                {
                    ("false", "Fight what comes at me"),
                    ("true", "Hunt everything"),
                },
                () => m.HuntMonsters ? "true" : "false",
                v => { m.HuntMonsters = v == "true"; Changed(); }),
            "Fight what comes at me: only monsters that get close. With a ladder in sight it keeps walking and lets the combat help deal with what follows.\n\nHunt everything: clear each floor before going down.\n\nOn floors where the game wants every monster dead before a ladder appears, it hunts them either way. Blocking and attacking are always on during a descent, whatever the Combat tab says.");
        page.Add(new CheckboxRow("Jump down holes", () => m.JumpDownHoles, v => { m.JumpDownHoles = v; Changed(); }),
            "In the Skull Cavern, take a hole rather than a ladder: several floors at once, at the cost of some health. It only jumps when the fall can't take you below the health you leave at.");

        page.Header("Staying alive");
        page.Add(new CheckboxRow("Eat when low", () => m.EatFood, v => { m.EatFood = v; Changed(); }),
            "Eats from your backpack when health or energy runs low: the cheapest food that helps, first.");
        page.Add(new SliderRow("Dearest food to eat", 0, 2000, 25, () => m.FoodPriceCap, v => { m.FoodPriceCap = v; Changed(); }, v => $"{v}g", () => m.EatFood),
            "Food that sells for more than this is never eaten. Default 300g.");
        page.Add(new SliderRow("Eat below health", 10, 90, 5, () => m.EatHealthPercent, v => { m.EatHealthPercent = v; Changed(); }, v => $"{v}%", () => m.EatFood),
            "Default 50%.");
        page.Add(new SliderRow("Eat below energy", 5, 150, 5, () => m.EatEnergy, v => { m.EatEnergy = v; Changed(); }, v => v.ToString(), () => m.EatFood),
            "Default 30.");
        page.Add(new SliderRow("Leave below health", 5, 80, 5, () => m.LeaveHealthPercent, v => { m.LeaveHealthPercent = v; Changed(); }, v => $"{v}%"),
            "With nothing left to eat and health under this, it walks back to the ladder up and leaves. Default 30%.");
        page.Add(new SliderRow("Leave below energy", 0, 100, 5, () => m.LeaveEnergy, v => { m.LeaveEnergy = v; Changed(); }, v => v.ToString()),
            "With nothing left to eat and energy under this, it leaves. Default 15.");
        page.Add(new SliderRow("Leave by", 12, 26, 1, () => m.LeaveByTime <= 0 ? 26 : Math.Clamp(m.LeaveByTime / 100, 12, 25), v => { m.LeaveByTime = v >= 26 ? 0 : v * 100; Changed(); }, ClockLabel),
            "It leaves when the clock gets to this time, so you aren't caught in the mines at 2 am. Default midnight.");
        page.Add(new DropDownRow("Full backpack",
                new[]
                {
                    ("true", "Leave the mine"),
                    ("false", "Keep going down"),
                },
                () => m.LeaveWhenFull ? "true" : "false",
                v => { m.LeaveWhenFull = v == "true"; Changed(); }),
            "What it does when the backpack has no empty slot left. Keep going down: it carries on, picking up only what still stacks.");
        page.Note("Leaving means walking back to the ladder you came down and taking it out. It also leaves if it finds no way down for a minute.");
    }

    private static string ClockLabel(int hour) => hour switch
    {
        >= 26 => "Never",
        24 => "Midnight",
        12 => "Noon",
        > 24 => $"{hour - 24} am",
        > 12 => $"{hour - 12} pm",
        _ => $"{hour} am",
    };

    private static void Everyone(PageBuilder page)
    {
        ModConfig c = Assist.Config;
        page.Add(new DropDownRow("Order",
                new[]
                {
                    (nameof(PeopleOrder.Name), "By name"),
                    (nameof(PeopleOrder.Place), "By place"),
                },
                () => c.PeopleOrder.ToString(),
                v => { c.PeopleOrder = Enum.Parse<PeopleOrder>(v); Assist.Changed(); page.Menu.Refresh(); }),
            "Other players are always listed first.");
        if (Whereabouts.Guesses)
            page.Note("As a farmhand your game is only told about the area you're in. Everyone else is placed by today's schedule, which can be wrong.");

        List<Person> people = Whereabouts.Find(c.PeopleOrder);
        foreach (Person person in people)
            page.Add(new PeopleRow(person, page.SlotWidth));
        if (people.Count == 0)
            page.Note("Nobody to list yet.");
    }

    private static void Controls(PageBuilder page)
    {
        ModConfig c = Assist.Config;
        page.Header("Controls");
        page.Add(new KeybindRow("Open this menu", page.SlotWidth, () => c.MenuKey, v => { c.MenuKey = v; Assist.Changed(); }, b => Bound(b, c.FishingToggleKey, c.CombatToggleKey, c.MineKey, c.PeopleKey)),
            "Works in game and on the title screen.");
        page.Add(new KeybindRow("Auto-fishing on/off", page.SlotWidth, () => c.FishingToggleKey, v => { c.FishingToggleKey = v; Assist.Changed(); }, b => Bound(b, c.MenuKey, c.CombatToggleKey, c.MineKey, c.PeopleKey)));
        page.Add(new KeybindRow("Combat assist on/off", page.SlotWidth, () => c.CombatToggleKey, v => { c.CombatToggleKey = v; Assist.Changed(); }, b => Bound(b, c.MenuKey, c.FishingToggleKey, c.MineKey, c.PeopleKey)));
        page.Add(new KeybindRow("Mine descent start/stop", page.SlotWidth, () => c.MineKey, v => { c.MineKey = v; Assist.Changed(); }, b => Bound(b, c.MenuKey, c.FishingToggleKey, c.CombatToggleKey, c.PeopleKey)),
            "Starts a descent from the mine floor you're on, or stops the one that's running.");
        page.Add(new KeybindRow("Where is everyone", page.SlotWidth, () => c.PeopleKey, v => { c.PeopleKey = v; Assist.Changed(); }, b => Bound(b, c.MenuKey, c.FishingToggleKey, c.CombatToggleKey, c.MineKey)),
            "Opens this menu on the People tab.");
        page.Note("Click Set, then press any key or controller button. Esc cancels. Key combinations (like Shift + F) can be set in config.json.");
    }

    private static void TestFromTitle(PageBuilder page)
    {
        page.Header("Test save");
        page.Note("Makes a throwaway farm called Assist Test, and starts you at a test pond and fighting meadow with every rod, tackle, bait and weapon, Fishing and Combat at level 10, and test tools on this tab.");
        page.Note("Test tools only work in a test save. Your real farms and co-op saves are never changed.");
        page.Add(new ButtonRow("Create test save", () =>
        {
            if (Game1.activeClickableMenu is TitleMenu title)
            {
                Assist.SaveConfig();
                TestSave.Create(title);
            }
        }), "Starts the new farm right away (it saves the next time you sleep, like any farm).");
    }

    /// <summary>In a save that isn't a test save: how to get one.</summary>
    private static void TestElsewhere(PageBuilder page)
    {
        page.Header("Test tools");
        page.Note($"These only work in a test save. To make one, go back to the title screen and press {Key(Assist.Config.MenuKey)}, then pick Create test save on this tab.");
    }

    private static void TestFishing(PageBuilder page)
    {
        TestSettings t = Assist.Config.Test;
        TestTools tools = Assist.Tools;
        AssistMenu menu = page.Menu;

        page.Header("Fishing tests");
        page.Add(new ButtonRow("Go to the test pond", () => { menu.Close(playSound: false); tools.GoToPond(); }),
            "Warps you to the bank of the test pond, facing the water.");
        var fish = new List<(string, string)> { ("", "Normal fish") };
        fish.AddRange(TestTools.CatchableFish().Select(f => (f.Id, f.Label)));
        page.Add(new SelectorRow("Fish", fish, () => t.Fish, v => { t.Fish = v; Assist.Changed(); }),
            "Which fish bites, anywhere in this save (the number is its difficulty). Normal fish: whatever lives there (random fish at the test pond).");
        page.Add(new CheckboxRow("Every catch has a chest", () => t.AlwaysTreasure, v => { t.AlwaysTreasure = v; Assist.Changed(); }));
        page.Add(new CheckboxRow("Golden chests", () => t.GoldenTreasure, v => { t.GoldenTreasure = v; Assist.Changed(); }),
            "Chests are golden (better loot).");
        page.Add(new CheckboxRow("Fish bite fast", () => t.FastBites, v => { t.FastBites = v; Assist.Changed(); }),
            "A fish bites about half a second after the bobber lands.");
        page.Add(new SliderRow("Fishing level", 0, 10, 1, () => TestTools.GetSkill(Farmer.fishingSkill), v => TestTools.SetSkill(Farmer.fishingSkill, v), v => v.ToString()),
            "Sets your Fishing skill. Higher levels make the green bar taller.");
        page.Note("For monsters, see the Combat tests tab (the slime).");
    }

    private static void TestCombat(PageBuilder page)
    {
        TestSettings t = Assist.Config.Test;
        TestTools tools = Assist.Tools;
        AssistMenu menu = page.Menu;

        page.Header("Combat tests");
        page.Add(new ButtonRow("Go to the meadow", () => { menu.Close(playSound: false); tools.GoToArena(); }),
            "Warps you to the open meadow in the test area, away from the pond. Monsters turn up around you a moment later.");
        page.Add(new CheckboxRow("Monsters in the meadow", () => t.StockMeadow, v => { t.StockMeadow = v; Assist.Changed(); }),
            "While you're in the meadow (anywhere in the test area well away from the pond), monsters of the kind below keep coming: some as you arrive, and more a couple of seconds after the last one falls.\n\nThey vanish when you walk back to the pond, so nothing bothers you while you fish.");
        page.Add(new SelectorRow("Monster", TestTools.MonsterKinds.Select(k => (k.Name, k.Name)).ToList(), () => t.Monster, v => { t.Monster = v; Assist.Changed(); }),
            "The kind that turns up in the meadow, and that the button below spawns.");
        page.Add(new SliderRow("How many", 1, 10, 1, () => t.MonsterCount, v => { t.MonsterCount = v; Assist.Changed(); }, v => v.ToString()));
        page.Add(new ButtonRow("Spawn around me", () =>
        {
            menu.Close(playSound: false);
            int placed = tools.SpawnMonsters(t.Monster, t.MonsterCount);
            Game1.addHUDMessage(new HUDMessage(placed > 0 ? $"{placed} × {t.Monster}" : "No room here to spawn monsters") { noIcon = true });
        }), "Spawns them in a ring 4 to 6 tiles from you. Works anywhere in this save.");
        page.Add(new ButtonRow("Remove monsters here", () =>
        {
            int removed = tools.RemoveMonsters();
            Game1.playSound("drumkit6");
            Game1.addHUDMessage(new HUDMessage($"Removed {removed} monster{(removed == 1 ? "" : "s")}") { noIcon = true });
        }));
        page.Add(new CheckboxRow("You can't die", () => t.NoDeath, v => { t.NoDeath = v; Assist.Changed(); }),
            "Your health never drops below 1, so you can test blocking without being sent to the clinic.");
        page.Add(new ButtonRow("Heal", tools.Heal), "Refill health and energy.");
        page.Add(new SliderRow("Combat level", 0, 10, 1, () => TestTools.GetSkill(Farmer.combatSkill), v => TestTools.SetSkill(Farmer.combatSkill, v), v => v.ToString()));
        page.Add(new SliderRow("Mine floor", 1, 320, 1, () => t.MineLevel, v => { t.MineLevel = v; Assist.Changed(); }, v => v > 120 ? $"Skull Cavern {v - 120}" : v.ToString()),
            "Floor for the button below. Slimes and bugs early on, frost monsters from 40, lava ones from 80. Past 120 is the Skull Cavern.");
        page.Add(new ButtonRow("Go to the mines", () => { menu.Close(playSound: false); tools.GoToMines(t.MineLevel); }),
            $"Warps you to that floor. To try the mine descent there, take the mining kit below first, then press {Key(Assist.Config.MineKey)}.");
        page.Add(new ButtonRow("Mining kit", () =>
        {
            TestSave.GiveMiningKit();
            Game1.playSound("coin");
            Game1.addHUDMessage(new HUDMessage("Backpack swapped for the mining kit") { noIcon = true });
        }), "Empties your backpack and gives you what a mine descent uses: the Galaxy Sword, a Rusty Sword, an iridium pickaxe, a plain pickaxe, 20 Field Snacks and 10 Salads. (Put the pickaxe you want it to use in; it takes the best one.)");
        page.Add(new ButtonRow("Fishing and combat gear", () =>
        {
            TestSave.GiveTestGear();
            Game1.playSound("coin");
            Game1.addHUDMessage(new HUDMessage("Backpack swapped for the test gear") { noIcon = true });
        }), "Empties your backpack and gives you the rods, tackle, bait and weapons the test save starts with.");
    }

    /*********
    ** Helpers
    *********/
    private static string Key(KeybindList keys) => keys.IsBound ? keys.ToString() : "(no key)";

    private static bool Bound(SButton button, params KeybindList[] others)
    {
        foreach (KeybindList list in others)
        {
            foreach (Keybind keybind in list.Keybinds)
            {
                if (keybind.Buttons.Length == 1 && keybind.Buttons[0] == button)
                    return true;
            }
        }
        return false;
    }

    /// <summary>One of the game's own tab sprites.</summary>
    private static void Tab(SpriteBatch b, Vector2 position, int sprite)
    {
        b.Draw(Game1.mouseCursors, position, new Rectangle(sprite * 16, 368, 16, 16), Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, 0.0001f);
    }

    /// <summary>A blank tab with an item's sprite on it (like the Skills tab's portrait).</summary>
    private static void ItemTab(SpriteBatch b, Vector2 position, string itemId)
    {
        Tab(b, position, 1);
        var data = ItemRegistry.GetDataOrErrorItem(itemId);
        b.Draw(data.GetTexture(), position + new Vector2(8f, 10f), data.GetSourceRect(), Color.White, 0f, Vector2.Zero, 3f, SpriteEffects.None, 0.00011f);
    }
}
