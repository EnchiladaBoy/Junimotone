using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Junimotone.Core;
using Junimotone.Farming;
using Junimotone.Festivals;
using Junimotone.Homing;
using Junimotone.Mining;
using Junimotone.People;
using Junimotone.Walking;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Menus;

namespace Junimotone.Menu;

/// <summary>One tab of the menu.</summary>
/// <param name="Name">Internal name.</param>
/// <param name="Label">Shown when hovering the tab.</param>
/// <param name="DrawIcon">Draw the tab at a position (already lifted if selected).</param>
/// <param name="Build">Add the tab's rows.</param>
internal sealed record PageInfo(string Name, string Label, Action<SpriteBatch, Vector2> DrawIcon, Action<PageBuilder> Build);

/// <summary>Collects a tab's rows and their hover descriptions.</summary>
internal sealed class PageBuilder : IAddonPage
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

    /*********
    ** For add-ons: the same rows, without the row types
    *********/
    void IAddonPage.Button(string label, Action action, string? tooltip) => Add(new ButtonRow(label, action), tooltip);

    void IAddonPage.Checkbox(string label, Func<bool> get, Action<bool> set, string? tooltip) => Add(new CheckboxRow(label, get, set), tooltip);

    void IAddonPage.Slider(string label, int min, int max, int step, Func<int> get, Action<int> set, Func<int, string> format, string? tooltip)
        => Add(new SliderRow(label, min, max, step, get, set, format), tooltip);

    void IAddonPage.Selector(string label, IReadOnlyList<(string Value, string Label)> choices, Func<string> get, Action<string> set, string? tooltip)
        => Add(new SelectorRow(label, choices, get, set), tooltip);

    void IAddonPage.CloseMenu() => Menu.Close(playSound: false);

    bool IAddonPage.TitleMode => Menu.IsTitleMode;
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
            new("farming", "Farming", (b, p) => ItemTab(b, p, "(T)WateringCan"), Farm),
            new("festivals", "Festivals", (b, p) => ItemTab(b, p, "(O)373"), Festivals),
            new("home", "Home in time", (b, p) => ItemTab(b, p, "(O)688"), Home),
        };
        // The lists of what's wanted and of where everyone is need a farm to be loaded.
        if (!titleMode)
        {
            pages.Add(new(ItemsTab, "Items", (b, p) => ItemTab(b, p, "(BC)130"), ItemsPage.Build));
            pages.Add(new(PeopleTab, "People", (b, p) => Tab(b, p, 2), Everyone));
        }
        pages.Add(new("controls", "Controls", (b, p) => Tab(b, p, 6), Controls));
        // Tabs from add-on mods (the Test Save add-on, for one) come last.
        foreach (AddonTab tab in Addons.Tabs)
        {
            bool shown;
            try
            {
                shown = tab.IsShown(titleMode);
            }
            catch (Exception ex)
            {
                Assist.Monitor.LogOnce($"An add-on's tab '{tab.Name}' failed and is hidden: {ex}", LogLevel.Error);
                shown = false;
            }
            if (shown)
                pages.Add(new(tab.Name, tab.Label, (b, p) => ItemTab(b, p, tab.IconItemId), page => tab.Build(page)));
        }
        return pages;
    }

    /// <summary>The internal name of the tab that lists where everyone is.</summary>
    public const string PeopleTab = "people";

    /// <summary>The internal name of the tab that finds items and gets them.</summary>
    public const string ItemsTab = "items";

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
                HomePilot.Instance?.CallOff();
                FarmPilot.Instance?.Stop("Farming stopped");
                WalkPilot.Instance?.Stop();
                MinePilot.Instance?.Toggle();
            }), $"Goes down the Mines or the Skull Cavern for you, from the floor you're standing on. {Key(c.MineKey)} does the same as this button.\n\nIt walks, breaks rocks, fights, eats and takes ladders by itself. Your own movement keys take over while you hold them. {Key(c.MineKey)}, Esc or opening a menu stops it.\n\nYou need a pickaxe in your backpack, and a weapon if it's to fight. It can still get you knocked out: keep an eye on it.");
        }
        page.Add(new DropDownRow("On each floor",
                new[]
                {
                    (nameof(EachFloor.GoDown), "Go straight down"),
                    (nameof(EachFloor.ClearIt), "Clear it out first"),
                },
                () => m.EachFloor.ToString(),
                v => { m.EachFloor = Enum.Parse<EachFloor>(v); Changed(); }),
            "Go straight down: it heads for the ladder, and only collects what's near its route (see \"How far out of the way\" below).\n\nClear it out first: it collects everything you've ticked under \"What to collect\", wherever it is on the floor, in one planned trip that ends at the way down. Plain rocks are still only broken when they're in the way or needed to find the ladder. Slower, and it uses more energy.");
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
        page.Add(new CheckboxRow("Reward chests and coal carts", () => m.OpenChests, v => { m.OpenChests = v; Changed(); }),
            "Opens the chests on floors 10, 20, 40 and so on and in the Skull Cavern's treasure rooms, and empties the coal carts, however far out of the way they are. The chest on the last floor is opened before it stops.\n\nA chest is left shut when your backpack has no room for what's in it, so nothing is lost: the game keeps it for the next visit.");
        page.Add(new CheckboxRow("Pick things up", () => m.PickUpItems, v => { m.PickUpItems = v; Changed(); }),
            "Walk over what rocks and monsters drop, and pick up quartz, mushrooms and the like. Things your backpack has no room for are left.");
        page.Add(new SliderRow("How far out of the way", 0, 60, 5, () => m.DetourTiles, v => { m.DetourTiles = v; Changed(); }, v => v == 0 ? "Not at all" : $"{v} tiles", () => m.EachFloor == EachFloor.GoDown),
            "How much each thing may add to the trip down, counting walking and pickaxe swings. Higher collects more and goes down slower. Default 30.\n\nNot used when each floor is cleared out first: then everything is collected.");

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

        AssistMenu menu = page.Menu;
        page.Note("Go walks you to them: along the roads, through doors, and up to where they stand. Esc stops it.");

        List<Person> people = Whereabouts.Find(c.PeopleOrder);
        foreach (Person person in people)
        {
            page.Add(new PeopleRow(person, page.SlotWidth, () => menu.Close(playSound: false)),
                "Go closes this list and walks you to them, by the roads and doors the game has, keeping track of them if they move on. It stops beside them.\n\nIf a door on the way is shut (a shop before it opens, a room that needs friendship), it stops there and tells you what the game said. It can't take the bus, the boat or a minecart.\n\nYour own movement keys take over while you hold them. Esc, or opening a menu, stops it.");
        }
        if (people.Count == 0)
            page.Note("Nobody to list yet.");
    }

    private static void Farm(PageBuilder page)
    {
        ModConfig c = Assist.Config;
        FarmingSettings f = c.Farming;
        AssistMenu menu = page.Menu;
        void Changed() => Assist.Changed();

        page.Header("Farm chores");
        if (!page.Menu.IsTitleMode)
        {
            page.Add(new ButtonRow(FarmPilot.ActiveHere ? "Stop farming" : "Start farming", () =>
            {
                menu.Close(playSound: false);
                HomePilot.Instance?.CallOff();
                MinePilot.Instance?.Stop("Mine descent stopped");
                FarmPilot.Instance?.Toggle();
            }), $"Does the chores of your whole farm, starting where you're standing (or, with \"The whole farm\" below switched off, only there). {Key(c.FarmKey)} does the same as this button.\n\nIt makes one trip over each field, and at each place it stands it picks what's ripe, clears, digs, plants and waters, with your own tools and seeds. Your own movement keys take over while you hold them. {Key(c.FarmKey)}, Esc or opening a menu stops it.");
            int marked = FieldMarker.Instance?.Here.Count ?? 0;
            page.Add(new ButtonRow("Mark a field", () =>
            {
                menu.Close(playSound: false);
                HomePilot.Instance?.CallOff();
                FarmPilot.Instance?.Stop("Farming stopped");
                FieldMarker.Instance?.Begin();
            }), $"Closes this menu and lets you mark where to farm. Drag over the ground to add a field, or click one corner and then the opposite one, or hold Control and slide the pointer without clicking at all. Right-click a field to remove it. A bar at the top of the screen says how, and has buttons for what comes next: Start farming ({Key(c.FarmKey)} does the same), Done (Esc), and, for a field you've clicked on, Clear it now and Remove. With a controller, hold the tool button and walk from one corner to the other.\n\nClearing and digging only ever happen inside a field you've marked, so nothing you've built or set aside is touched. Soil that's already tilled is watered, picked and replanted wherever it is.\n\nFields are saved with your save file." + (marked == 0 ? "" : marked == 1 ? "\n\n1 field is marked here." : $"\n\n{marked} fields are marked here."));
            page.Add(new ButtonRow("Clear an area", () =>
            {
                menu.Close(playSound: false);
                HomePilot.Instance?.CallOff();
                MinePilot.Instance?.Stop("Mine descent stopped");
                FarmPilot.Instance?.Stop("Farming stopped");
                FieldMarker.Instance?.BeginClearing();
            }), "Closes this menu and lets you mark an area to clear, once: drag over it, or click two of its corners, and it starts clearing straight away. A bar at the top of the screen says how, and has a Cancel button.\n\nIt takes out weeds, stones, twigs, grass, saplings, trees and their stumps, large stumps, logs and boulders, and fetches what they drop. That's all it does: nothing is dug, planted, watered or picked, and crops and soil in the area are left as they are.\n\nWhat your tools can't break is left, and the message at the end lists it with the tool each thing needs. Nothing you placed, no building, fruit tree or tapped tree is touched. The area isn't kept as a field.");
            page.Add(new ButtonRow("Forget the fields here", () =>
            {
                FieldMarker.Instance?.ForgetHere();
                Game1.playSound("trashcan");
            }), "Unmarks every field in the place you're standing in. Nothing on the ground changes.");
        }

        page.Header("What to do");
        page.Add(new CheckboxRow("The whole farm", () => f.WholeFarm, v => { f.WholeFarm = v; Changed(); }),
            "When the place you're in is done, it goes on to the rest of your farm: barns, coops and sheds, the greenhouse, the farm cave, your house and its cellar. Everything ticked below is done in each of them.\n\nIt only goes where there's something to do, the nearest first, by the doors you'd use yourself. It opens the gates in your fences on the way and shuts them behind it.\n\nNot gone to: a slime hutch, and other players' homes. On the island it's the island farm and its house. Switched off, only the place you're standing in is done.");
        page.Add(new CheckboxRow("Pick what's ripe", () => f.Harvest, v => { f.Harvest = v; Changed(); }),
            "Every ripe crop, by hand or with the scythe for the ones that need it (wheat, for one), and dead crops are cleared away. It stops picking when the backpack has no room, so nothing is dropped.");
        page.Add(new CheckboxRow("Leave flowers", () => f.LeaveFlowers, v => { f.LeaveFlowers = v; Changed(); }, () => f.Harvest),
            "Ripe flowers stay standing, for the bees.");
        page.Add(new CheckboxRow("Clear the fields", () => f.Clear, v => { f.Clear = v; Changed(); }),
            "Inside a field you've marked: weeds, stones, twigs, grass, saplings, trees and their stumps, large stumps, logs and boulders, with whichever of your tools breaks each.\n\nIt's all of a field or none of it: if something in the field needs a tool you don't carry (a boulder needs a steel pickaxe, a large stump a copper axe), that field isn't started on, and the closing message says what's in the way.\n\nNever touched: anything you placed (chests, machines, sprinklers, scarecrows, fences, paths), buildings, fruit trees and trees with a tapper.");
        page.Add(new CheckboxRow("Dig new ground", () => f.Till, v => { f.Till = v; Changed(); }, () => f.Plant),
            "Inside a field you've marked, and only when there are more seeds than soil to put them in: it digs just as many tiles as the seeds left over need. Where a sprinkler reaches comes first, then next to the soil that's there, row by row.");
        page.Add(new CheckboxRow("Plant", () => f.Plant, v => { f.Plant = v; Changed(); }),
            "Seeds from your backpack go into empty tilled soil, one kind after another. Seeds the game won't plant here this season stay in the backpack. Trellis crops, which can't be walked through, go on every other row so each can still be reached.\n\nOnly the kinds of seed you're carrying when you start are planted: mixed seeds that weeds drop on the way are left for you.");
        page.Add(new CheckboxRow("Fertilize first", () => f.Fertilize, v => { f.Fertilize = v; Changed(); }, () => f.Plant),
            "If you carry fertilizer, it goes down before the seed, the kind that does the crop the most good.\n\nSpeed-Gro when it brings one more picking before the season ends, or gets a crop ripe that otherwise wouldn't be. If it doesn't, the best quality fertilizer you have. Retaining Soil only where no sprinkler reaches.");
        page.Add(new DropDownRow("Use first", new[]
                {
                    (nameof(FertilizerFirst.Best), "What's best"),
                    (nameof(FertilizerFirst.Quality), "Quality"),
                    (nameof(FertilizerFirst.Speed), "Speed-Gro"),
                    (nameof(FertilizerFirst.Water), "Retaining Soil"),
                },
                () => f.FertilizerFirst.ToString(),
                v => { f.FertilizerFirst = Enum.Parse<FertilizerFirst>(v); Changed(); }, () => f.Fertilize),
            "Which kind of fertilizer to use first when you carry more than one. \"What's best\" decides for each crop.");
        page.Add(new CheckboxRow("Also feed growing crops", () => f.FertilizeGrowing, v => { f.FertilizeGrowing = v; Changed(); }, () => f.Fertilize),
            "What planting leaves over goes on crops that are growing already, where the kind you carry still helps them: Speed-Gro if it saves at least a day, Retaining Soil where no sprinkler reaches, Basic and Quality Fertilizer only before the seed has sprouted (the game's own rule).");
        page.Add(new CheckboxRow("Place sprinklers", () => f.PlaceSprinklers, v => { f.PlaceSprinklers = v; Changed(); }),
            "Sprinklers in your backpack are put down inside the fields you've marked, laid out so they water the most ground with the fewest: crops first, then soil, then ground still to be dug. New ground is then dug and planted where they reach.\n\nOne that would water next to nothing stays in your backpack, and sprinklers that are there already are never moved.");
        page.Add(new CheckboxRow("Place scarecrows", () => f.PlaceScarecrows, v => { f.PlaceScarecrows = v; Changed(); }),
            "Scarecrows in your backpack are put down inside the fields you've marked, where they guard the most crops that no scarecrow guards yet, on ground that costs the least growing room. Only on the farm itself: crows go nowhere else.");
        page.Add(new CheckboxRow("Water", () => f.Water, v => { f.Water = v; Changed(); }),
            "Every crop and garden pot that needs it, skipping what sprinklers or rain have done. When the can is empty it walks to the nearest water and fills it.");
        page.Add(new CheckboxRow("Empty machines", () => f.Machines, v => { f.Machines = v; Changed(); }),
            "Takes what's finished out of kegs, jars, bee houses, tappers, crab pots and every other machine it can walk up to, anywhere it goes. It never puts anything in one.");
        page.Add(new CheckboxRow("Pick fruit and tea", () => f.FruitTrees, v => { f.FruitTrees = v; Changed(); }),
            "Shakes fruit trees that have fruit on them, picks tea bushes, and gathers what falls.");
        page.Add(new CheckboxRow("Pick things up", () => f.Gather, v => { f.Gather = v; Changed(); }),
            "Forage, truffles and eggs lying on your own ground (the farm, a barn or coop, the greenhouse, the farm's cave). With a hoe in your backpack it also digs up the spots where something's buried.");
        page.Add(new CheckboxRow("Look after animals", () => f.Animals, v => { f.Animals = v; Changed(); }),
            "In barns and coops, and for the animals out on the farm: pets each one (and your cat or dog), milks and shears with the pail and shears you carry, and fills the trough with hay from your backpack or the hopper.\n\nAnimals want to sleep from 7pm: after that they aren't petted.");
        page.Add(new CheckboxRow("Offer to fetch from chests", () => f.UseChests, v => { f.UseChests = v; Changed(); }),
            "Before it starts, it looks for what the work could use and you don't carry: a tool that's needed, seeds for soil that would stay empty, fertilizer for what will be planted, sprinklers and scarecrows there's a place for in your fields. If one of your chests has some, it asks, with a tick box for each thing and how many it would take. Nothing leaves a chest unless you say yes.\n\nThen it walks to the chest, opens it and takes them, and starts work. What you say no to isn't suggested again that day.\n\nIt asks once, for the whole farm, and looks in every chest there that it can walk up to: in a shed or the house as well. (With \"The whole farm\" switched off, only in the place you're standing in.)");
        page.Add(new CheckboxRow("Show the fields while it works", () => f.ShowFields, v => { f.ShowFields = v; Changed(); }),
            "Draws the outlines of the fields you've marked while the chores are being done.");

        page.Header("When to stop");
        page.Add(new CheckboxRow("Eat when energy is low", () => f.EatFood, v => { f.EatFood = v; Changed(); }),
            "Watering, digging and chopping cost energy. With this on it eats from your backpack when energy runs low: the cheapest food that helps, first.");
        page.Add(new SliderRow("Dearest food to eat", 0, 2000, 25, () => f.FoodPriceCap, v => { f.FoodPriceCap = v; Changed(); }, v => $"{v}g", () => f.EatFood),
            "Food that sells for more than this is never eaten. Default 300g.");
        page.Add(new SliderRow("Eat below energy", 5, 150, 5, () => f.EatEnergy, v => { f.EatEnergy = v; Changed(); }, v => v.ToString(), () => f.EatFood),
            "Default 30.");
        page.Add(new SliderRow("Stop below energy", 0, 100, 5, () => f.StopEnergy, v => { f.StopEnergy = v; Changed(); }, v => v.ToString()),
            "With nothing left to eat and energy under this, it stops. Default 15.");
        page.Add(new SliderRow("Stop by", 12, 26, 1, () => f.StopByTime <= 0 ? 26 : Math.Clamp(f.StopByTime / 100, 12, 25), v => { f.StopByTime = v >= 26 ? 0 : v * 100; Changed(); }, ClockLabel),
            "It stops when the clock gets to this time. Default midnight.");
        page.Note("It also stops if you're hurt, if you leave, and when there's nothing left to do.");
    }

    private static void Festivals(PageBuilder page)
    {
        ModConfig c = Assist.Config;
        FestivalSettings f = c.Festivals;
        AssistMenu menu = page.Menu;
        void Changed() => Assist.Changed();

        page.Header("Festival helper");
        page.Note("At a festival it plays the contests for you, with the game's own buttons.");
        if (!page.Menu.IsTitleMode)
        {
            if (FestivalPilot.ActiveHere)
            {
                page.Add(new ButtonRow("Stop playing for me", () =>
                {
                    FestivalPilot.Instance?.Stop();
                    menu.Refresh();
                }));
            }
            else
            {
                Contest offered = FestivalPilot.Instance?.OnOffer ?? Contest.None;
                string? label = offered switch
                {
                    Contest.Maze => "Walk me to the maze's prize",
                    Contest.EggHunt => "Hunt the eggs for me",
                    Contest.IceFishing => "Fish the contest for me",
                    _ => null,
                };
                if (label is not null)
                {
                    page.Add(new ButtonRow(label, () =>
                    {
                        menu.Close(playSound: false);
                        FestivalPilot.Instance?.Start();
                    }), "Closes this menu and starts. The same button is on the bar at the top of the screen.");
                }
            }
        }

        page.Header("Contests with a clock");
        page.Note("These start by themselves the moment the contest does, because the clock is running. Esc stops one.");
        page.Add(new CheckboxRow("Egg Festival: the egg hunt", () => f.EggHunt, v => { f.EggHunt = v; Changed(); }),
            "When Lewis says go, it works out the order that collects the most eggs in the 52 seconds, walks it, and picks each egg up with the action button. If someone else takes an egg it was going for, it plans again.\n\nYou start the hunt yourself, by talking to Lewis. Your movement keys take over while you hold them.");
        page.Add(new CheckboxRow("Festival of Ice: the fishing contest", () => f.IceFishing, v => { f.IceFishing = v; Changed(); }),
            "When the contest begins it walks to the nearest hole in the ice and casts, and the fishing helper hooks, reels and casts again until the two minutes are up. Only the number of fish counts, so every cast is the shortest that reaches the water.\n\nFive fish win it. How long a fish takes to bite is the game's dice, and there's time for five or six, so it isn't won every year.\n\nEvery part of the fishing help is on for the contest, whatever the Fishing tab says, and goes back to your settings afterwards.");
        page.Add(new CheckboxRow("Fair: the fishing booth", () => f.FairFishing, v => { f.FairFishing = v; Changed(); }),
            "Pay at the booth as usual, and it casts, hooks and reels until the game's time is up, going for Perfect catches, which the booth pays extra star tokens for.\n\nEvery part of the fishing help is on for the game, whatever the Fishing tab says.");
        page.Add(new CheckboxRow("Fair: the strength test", () => f.StrengthTest, v => { f.StrengthTest = v; Changed(); }),
            "Walk up to the strength test and start it as usual. It swings the hammer at the moment that has the bar at the top when the hammer lands, which rings the bell.");

        page.Header("Spirit's Eve");
        page.Note("The maze has no clock, so it waits for you: a bar at the top of the screen has a button, and so does this tab.");
        page.Add(new CheckboxRow("Show the bar when there's a contest to play", () => f.ShowButton, v => { f.ShowButton = v; Changed(); }),
            "At Spirit's Eve, while the maze's chest still has its prize in it: a bar with a button that walks you through the maze (the hidden way included) to the chest and opens it. A Golden Pumpkin, or in even years a Prize Ticket.\n\nThe same bar offers to carry on with an egg hunt or a fishing contest you've stopped, or one whose switch above is off.");
        page.Note("The Trout Derby, SquidFest and the Night Market are ordinary fishing: the Fishing tab's helper does those.");
    }

    private static void Home(PageBuilder page)
    {
        ModConfig c = Assist.Config;
        HomeSettings h = c.Home;
        AssistMenu menu = page.Menu;
        bool On() => h.Enabled;
        void Changed() => Assist.Changed();

        page.Header("Home in time");
        page.Add(new CheckboxRow("Take me home before 2:00am", () => h.Enabled, v => { h.Enabled = v; Changed(); }),
            $"From 6:00pm it keeps track of how long the quickest way home takes from where you are, at the speed you walk: the roads, the minecarts if they run, the bus out of the desert, the boat from the island, the way out of the mines.\n\nWhen only that and your spare time are left before 2:00am it tells you, gives you five seconds to say no, and walks you home. {Key(c.HomeKey)} says no, and then it leaves you be for the night. Esc or {Key(c.HomeKey)} stops it on the way.\n\nIt puts away the fishing rod, gets off the horse, and leaves a mine floor by its ladder, fighting and eating as the mine descent does. Cutscenes and menus only hold it up.");
        page.Add(new SliderRow("Time to spare", HomeSettings.LeastSpare, HomeSettings.MostSpare, 10, () => h.SpareMinutes, v => { h.SpareMinutes = v; Changed(); }, SpareLabel, On),
            "How long before 2:00am you want to be home, on the game's clock. Default 30 minutes.\n\nThis comes on top of what it already allows for things that get in the way: a bit more than the walk takes, and in the mines twice the walk to the ladder, for the monsters.");
        page.Add(new CheckboxRow("Use a warp totem if it's too late", () => h.UseTotem, v => { h.UseTotem = v; Changed(); }, On),
            "If walking can't get you home by 2:00am any more (you were called away, or stayed out and changed your mind) and there's a Warp Totem: Farm in your backpack, it uses one up. Never when walking still does it.\n\nA Return Scepter costs nothing to use, so that's used whenever it's quicker, whatever this says.");
        page.Add(new CheckboxRow("Go to bed as well", () => h.GoToBed, v => { h.GoToBed = v; Changed(); }),
            "Off, it stops beside your bed, and you decide when the day ends. On, it gets into bed and says yes to sleeping, so the day ends and the game saves.");
        if (!page.Menu.IsTitleMode)
        {
            page.Add(new ButtonRow(HomePilot.GoingHere ? "Stop going home" : "Go home now", () =>
            {
                menu.Close(playSound: false);
                HomePilot.Instance?.Toggle();
            }), $"Walks you home from where you are, whatever the time, by the quickest way. {Key(c.HomeKey)} does the same as this button.");
            string outlook = HomePilot.Instance?.Outlook() ?? "";
            if (outlook.Length > 0)
                page.Note(outlook);
        }
        page.Note("If there's no way home that it can walk (somewhere shut in, or a place added by another mod), it tells you while there's still time to do something about it.");
    }

    private static string SpareLabel(int minutes) => minutes < 60 ? $"{minutes} min" : minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes / 60} h {minutes % 60} min";

    private static void Controls(PageBuilder page)
    {
        ModConfig c = Assist.Config;
        page.Header("Controls");
        page.Add(new KeybindRow("Open this menu", page.SlotWidth, () => c.MenuKey, v => { c.MenuKey = v; Assist.Changed(); }, b => Bound(b, c.FishingToggleKey, c.CombatToggleKey, c.MineKey, c.PeopleKey, c.FarmKey, c.HomeKey, c.ItemsKey)),
            "Works in game and on the title screen.");
        page.Add(new KeybindRow("Auto-fishing on/off", page.SlotWidth, () => c.FishingToggleKey, v => { c.FishingToggleKey = v; Assist.Changed(); }, b => Bound(b, c.MenuKey, c.CombatToggleKey, c.MineKey, c.PeopleKey, c.FarmKey, c.HomeKey, c.ItemsKey)));
        page.Add(new KeybindRow("Combat assist on/off", page.SlotWidth, () => c.CombatToggleKey, v => { c.CombatToggleKey = v; Assist.Changed(); }, b => Bound(b, c.MenuKey, c.FishingToggleKey, c.MineKey, c.PeopleKey, c.FarmKey, c.HomeKey, c.ItemsKey)));
        page.Add(new KeybindRow("Mine descent start/stop", page.SlotWidth, () => c.MineKey, v => { c.MineKey = v; Assist.Changed(); }, b => Bound(b, c.MenuKey, c.FishingToggleKey, c.CombatToggleKey, c.PeopleKey, c.FarmKey, c.HomeKey, c.ItemsKey)),
            "Starts a descent from the mine floor you're on, or stops the one that's running.");
        page.Add(new KeybindRow("Farm chores start/stop", page.SlotWidth, () => c.FarmKey, v => { c.FarmKey = v; Assist.Changed(); }, b => Bound(b, c.MenuKey, c.FishingToggleKey, c.CombatToggleKey, c.MineKey, c.PeopleKey, c.HomeKey, c.ItemsKey)),
            "Starts the farm chores where you're standing, or stops them.");
        page.Add(new KeybindRow("Where is everyone", page.SlotWidth, () => c.PeopleKey, v => { c.PeopleKey = v; Assist.Changed(); }, b => Bound(b, c.MenuKey, c.FishingToggleKey, c.CombatToggleKey, c.MineKey, c.FarmKey, c.HomeKey, c.ItemsKey)),
            "Opens this menu on the People tab.");
        page.Add(new KeybindRow("Go home / stay out", page.SlotWidth, () => c.HomeKey, v => { c.HomeKey = v; Assist.Changed(); }, b => Bound(b, c.MenuKey, c.FishingToggleKey, c.CombatToggleKey, c.MineKey, c.PeopleKey, c.FarmKey, c.ItemsKey)),
            "Walks you home now. When you're about to be taken home, or are on the way, it stops that instead.");
        page.Add(new KeybindRow("Find items", page.SlotWidth, () => c.ItemsKey, v => { c.ItemsKey = v; Assist.Changed(); }, b => Bound(b, c.MenuKey, c.FishingToggleKey, c.CombatToggleKey, c.MineKey, c.PeopleKey, c.FarmKey, c.HomeKey)),
            "Opens this menu on the Items tab. No key is set to begin with.");
        page.Note("Click Set, then press any key or controller button. Esc cancels. Key combinations (like Shift + F) can be set in config.json.");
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
