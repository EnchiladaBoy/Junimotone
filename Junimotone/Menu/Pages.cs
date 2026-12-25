using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Junimotone.Core;
using Junimotone.Farming;
using Junimotone.Festivals;
using Junimotone.Foraging;
using Junimotone.Homing;
using Junimotone.Mining;
using Junimotone.People;
using Junimotone.Walking;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;

namespace Junimotone.Menu;

/// <summary>One page of the menu.</summary>
/// <param name="Name">Internal name.</param>
/// <param name="Label">Its name in the list on the left, and its title.</param>
/// <param name="Group">Pages with the same number are listed together, with a line between them and the next.</param>
/// <param name="About">What the page is for: shown on the right while no row is pointed at.</param>
/// <param name="DrawIcon">Draw its picture in a square.</param>
/// <param name="Build">Add the page's rows.</param>
internal sealed record PageInfo(string Name, string Label, int Group, string About, Action<SpriteBatch, Rectangle> DrawIcon, Action<PageBuilder> Build);

/// <summary>Collects a page's rows and what's said about each.</summary>
internal sealed class PageBuilder : IAddonPage
{
    private readonly List<MenuRow> rows;
    private readonly string title;

    public PageBuilder(List<MenuRow> rows, int width, AssistMenu menu, string title)
    {
        this.rows = rows;
        this.title = title;
        Width = width;
        Menu = menu;
    }

    /// <summary>How wide a row is.</summary>
    public int Width { get; }

    public AssistMenu Menu { get; }

    /// <summary>The name of a group of settings. (Not one that only says the page's title again.)</summary>
    public void Header(string text)
    {
        if (rows.Count > 0 || text != title)
            rows.Add(new HeaderRow(text, Width));
    }

    /// <summary>Text, a row to a paragraph (so that a long one can still be scrolled through on a small screen).</summary>
    public void Note(string text)
    {
        foreach (string paragraph in text.Split("\n\n"))
            rows.Add(new NoteRow(paragraph, Width));
    }

    public T Add<T>(T row, string help = "") where T : MenuRow
    {
        row.Help = help;
        rows.Add(row);
        return row;
    }

    public void Checkbox(string label, Func<bool> get, Action<bool> set, string help, Func<bool>? enabled = null, bool sub = false) =>
        Add(new CheckboxRow(label, Width, get, set, enabled, sub), help);

    public void Slider(string label, int min, int max, int step, Func<int> get, Action<int> set, Func<int, string> format, string help, Func<bool>? enabled = null, bool sub = false) =>
        Add(new SliderRow(label, Width, min, max, step, get, set, format, enabled, sub), help);

    public void Choice(string label, IReadOnlyList<(string Value, string Label)> choices, Func<string> get, Action<string> set, string help, Func<bool>? enabled = null, bool sub = false) =>
        Add(new ChoiceRow(label, Width, choices, get, set, enabled, sub), help);

    /// <summary>A button. Buttons added one after the other share a row.</summary>
    public void Button(string label, Action action, string help)
    {
        if (rows.Count == 0 || rows[^1] is not ButtonsRow buttons)
            rows.Add(buttons = new ButtonsRow(Width));
        buttons.Add(label, action, help);
    }

    /*********
    ** For add-ons: the same rows, without the row types
    *********/
    void IAddonPage.Button(string label, Action action, string? tooltip) => Button(label, action, tooltip ?? "");

    void IAddonPage.Checkbox(string label, Func<bool> get, Action<bool> set, string? tooltip) => Checkbox(label, get, set, tooltip ?? "");

    void IAddonPage.Slider(string label, int min, int max, int step, Func<int> get, Action<int> set, Func<int, string> format, string? tooltip)
        => Slider(label, min, max, step, get, set, format, tooltip ?? "");

    void IAddonPage.Selector(string label, IReadOnlyList<(string Value, string Label)> choices, Func<string> get, Action<string> set, string? tooltip)
        => Choice(label, choices, get, set, tooltip ?? "");

    void IAddonPage.CloseMenu() => Menu.Close(playSound: false);

    bool IAddonPage.TitleMode => Menu.IsTitleMode;
}

/// <summary>The menu's pages and what's on them.</summary>
internal static class Pages
{
    /// <summary>The internal name of the page that lists where everyone is.</summary>
    public const string PeopleTab = "people";

    /// <summary>The internal name of the page that finds items and gets them.</summary>
    public const string ItemsTab = "items";

    /// <summary>The internal name of the page that lists the quests and does them.</summary>
    public const string QuestsTab = "quests";

    /// <summary>The game's own picture for the journal.</summary>
    public static readonly Rectangle JournalIcon = new(383, 493, 11, 14);

    public static IReadOnlyList<PageInfo> ForContext(bool titleMode)
    {
        var pages = new List<PageInfo>
        {
            new("overview", "Overview", 0, "Everything Junimotone does for you, and whether it's on.\n\nClick a line to go to its settings.",
                (b, at) => Look.Icon(b, at, Game1.mouseCursors, new Rectangle(294, 392, 16, 16)), OverviewPage.Build),
            new("fishing", "Fishing", 1, "Make one cast, and it fishes until you stop it.\n\nTo stop, walk away after a catch, or reel the line in yourself.",
                (b, at) => Look.Item(b, at, "(T)IridiumRod"), Fishing),
            new("combat", "Combat", 1, "Hold a weapon, and it blocks and swings for you. You do the walking.",
                (b, at) => Look.Item(b, at, "(W)4"), Combat),
            new("mining", "Mining", 1, "Goes down the Mines or the Skull Cavern for you, from the floor you're standing on.\n\nIt can still get you knocked out: keep an eye on it.",
                (b, at) => Look.Item(b, at, "(T)Pickaxe"), Mine),
            new("farming", "Farming", 1, "Does the day's work on your farm, with your own tools and seeds.\n\nIt only clears and digs inside fields you've marked. Nothing you've built or placed is touched.",
                (b, at) => Look.Item(b, at, "(T)WateringCan"), Farm),
            new("foraging", "Foraging", 1, "Goes round the valley and gathers what's growing wild today: flowers, mushrooms, shells, berries, and what's buried.\n\nIt works out the round first, and is done in time for the way home.",
                (b, at) => Look.Item(b, at, "(O)18"), Forage),
            new("festivals", "Festivals", 1, "Plays the festivals' contests for you, with the game's own buttons.\n\nThe Trout Derby, SquidFest and the Night Market are ordinary fishing: the Fishing page's helper does those.",
                (b, at) => Look.Item(b, at, "(O)373"), Festivals),
            new("home", "Home in time", 1, "Watches the clock in the evening, and walks you home while there's still time.",
                (b, at) => Look.Item(b, at, "(O)688"), Home),
        };
        // The lists of what's wanted and of where everyone is need a farm to be loaded.
        if (!titleMode)
        {
            pages.Add(new(QuestsTab, "Quests", 2, "Does the quests and special orders in your journal: gets what they ask for, hands it over, and collects the rewards.\n\nIt never takes on new ones.",
                (b, at) => Look.Icon(b, at, Game1.mouseCursors, JournalIcon), QuestsPage.Build));
            pages.Add(new(ItemsTab, "Find items", 2, "Where to get anything: type its name. And what the Community Center still needs.\n\nGet it walks you there and fetches it.",
                (b, at) => Look.Icon(b, at, Game1.mouseCursors, new Rectangle(80, 0, 16, 16)), ItemsPage.Build));
            pages.Add(new(PeopleTab, "People", 2, "Where everyone is right now.\n\nGo walks you to them, and stops beside them.",
                (b, at) => Look.Icon(b, at, Game1.mouseCursors, new Rectangle(211, 428, 7, 6)), Everyone));
        }
        pages.Add(new("controls", "Controls", 3, "Click a key to change it, then press the new one. Any key or controller button will do.\n\nKey combinations (Shift + F, say) can be set in config.json.",
            (b, at) => Look.Icon(b, at, Game1.mouseCursors, new Rectangle(99, 372, 10, 10)), Controls));
        // Pages from add-on mods (the Test Save add-on, for one) come last.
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
                pages.Add(new(tab.Name, tab.Label, 4, "Point at something to read what it does.\n\nThis page comes from an add-on, not from Junimotone itself.", (b, at) => Look.Item(b, at, tab.IconItemId), page => tab.Build(page)));
        }
        return pages;
    }

    /// <summary>The index of a page by its internal name, or -1.</summary>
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
    ** Pages
    *********/
    private static void Fishing(PageBuilder page)
    {
        ModConfig c = Assist.Config;
        bool On() => c.AutoFishing;

        page.Checkbox("Auto-fishing", () => c.AutoFishing, v => { c.AutoFishing = v; Assist.Changed(); },
            $"The master switch for all the fishing help. {Key(c.FishingToggleKey)} turns it on and off.");
        page.Choice("Mode", new[] { (nameof(FishingMode.Auto), "Auto"), (nameof(FishingMode.Custom), "Custom") },
            () => c.FishingMode.ToString(), v => { c.FishingMode = Enum.Parse<FishingMode>(v); Assist.Changed(); page.Menu.Refresh(); },
            "Auto does everything: you make one cast and it goes on by itself.\n\nCustom lets you pick what it does and what you do yourself.", On);
        if (c.FishingMode == FishingMode.Auto)
        {
            page.Note("Make one cast. It turns you to the best water, casts at the best power, hooks the fish, reels it in, takes the treasure and casts again.\n\nLanding the fish comes first, then the chest, then a Perfect catch. Hard fish only get their chest when it's safe, so some are skipped.\n\nIt stops when you walk away after a catch, reel in, open a menu or put the rod away, when your pack is full, or when you're too tired and there's nothing to eat.");
            Energy();
            return;
        }

        page.Header("What it does for you");
        page.Checkbox("Face the best water", () => c.AimCast, v => { c.AimCast = v; Assist.Changed(); },
            "As a cast starts, you turn to the best water in reach: bubbles first, then the water furthest from shore.\n\nTurn this off to pick the direction yourself.", On);
        page.Checkbox("Perfect casts", () => c.PerfectCast, v => { c.PerfectCast = v; Assist.Changed(); },
            "Hold the button to start a cast, and it lets go for you at full power.\n\nIf full power would overshoot the water or land somewhere worse, it uses the power that reaches the best spot instead.", On);
        page.Checkbox("Hook the fish", () => c.AutoHook, v => { c.AutoHook = v; Assist.Changed(); },
            "When a fish bites, it's hooked for you a moment after the \"!\" appears.", On);
        page.Checkbox("Reel it in", () => c.AutoReel, v => { c.AutoReel = v; Assist.Changed(); },
            "Plays the reeling minigame for you, moving the bar the way a very good player would.", On);
        page.Choice("After the fish", new[] { (nameof(TreasureMode.Always), "Treasure first"), (nameof(TreasureMode.KeepPerfect), "Perfect first"), (nameof(TreasureMode.Off), "Just the fish") },
            () => c.TreasureInUse.ToString(), v => { c.Treasure = Enum.Parse<TreasureMode>(v); Assist.Changed(); },
            "What reeling goes for once the fish is safe.\n\nTreasure first: every chest it safely can, even if the catch stops being Perfect.\n\nPerfect first: a chest only when the fish can stay in the bar all the while.\n\nJust the fish: chests are left.", () => On() && c.AutoReel, sub: true);
        page.Checkbox("Keep fishing", () => c.KeepFishing, v => { c.KeepFishing = v; Assist.Changed(); },
            "After your first cast it carries on: it puts the catch away, takes the treasure and casts again.\n\nIt stops when you walk away after a catch, reel in, open a menu or put the rod away, when your pack is full, or when you're too tired and there's nothing to eat.", On);
        Energy();

        // Only what keeps the casts coming eats: with each cast the player's own, so is the food.
        void Energy()
        {
            bool Eats() => On() && c.KeepsFishing;
            page.Header("Energy");
            page.Checkbox("Eat when energy is low", () => c.FishingEatFood, v => { c.FishingEatFood = v; Assist.Changed(); },
                "Every cast costs energy. Between casts it eats from your backpack when that runs low, the cheapest food that helps first, and takes the rod in hand again.\n\nNever fish, seaweed or algae: your catch stays yours.", Eats);
            page.Slider("Below energy", 5, 150, 5, () => c.FishingEatEnergy, v => { c.FishingEatEnergy = v; Assist.Changed(); }, v => v.ToString(), "It eats when your energy is under this. 30 to begin with.", () => Eats() && c.FishingEatFood, sub: true);
            page.Slider("Dearest food", 0, 2000, 25, () => c.FishingFoodPriceCap, v => { c.FishingFoodPriceCap = v; Assist.Changed(); }, v => $"{v}g", "Food that sells for more than this is never eaten. 300g to begin with.", () => Eats() && c.FishingEatFood, sub: true);
        }
    }

    private static void Combat(PageBuilder page)
    {
        ModConfig c = Assist.Config;
        bool On() => c.CombatAssist;

        page.Checkbox("Combat assist", () => c.CombatAssist, v => { c.CombatAssist = v; Assist.Changed(); },
            $"The master switch for all the fighting help. {Key(c.CombatToggleKey)} turns it on and off.");
        page.Choice("Mode", new[] { (nameof(CombatMode.Auto), "Auto"), (nameof(CombatMode.Custom), "Custom") },
            () => c.CombatMode.ToString(), v => { c.CombatMode = Enum.Parse<CombatMode>(v); Assist.Changed(); page.Menu.Refresh(); },
            "Auto does everything: it blocks, swings, and knocks shots out of the air.\n\nCustom lets you pick what it does and what you do yourself.", On);
        if (c.CombatMode == CombatMode.Auto)
            page.Note("Hold a sword, dagger or club, and walk. It blocks the moment a monster touches you, swings when the swing is sure to land, hits shots away, and aims the slingshot while you draw it.");
        else
        {
            page.Header("What it does for you");
            page.Checkbox("Block", () => c.AutoBlock, v => { c.AutoBlock = v; Assist.Changed(); },
                "With a sword, blocks the moment a monster touches you (the sword's right-click move). It's never early, so it's never wasted.\n\nBlocks stop monsters, not shots.", On);
            page.Checkbox("Attack", () => c.AutoAttack, v => { c.AutoAttack = v; Assist.Changed(); },
                "Swings when the swing is sure to land and nothing else can reach you before it ends.\n\nWhen a monster touches you and no block is ready, it hits that one: a monster that has just been hit can't hurt you.\n\nNot at monsters behind rocks or walls.", On);
            page.Checkbox("Hit shots away", () => c.AutoAttack && c.SwatShots, v => { c.SwatShots = v; Assist.Changed(); },
                "Also swings at fireballs and other shots that are about to hit you. A swing destroys them.", () => On() && c.AutoAttack, sub: true);
            page.Checkbox("Aim my swings", () => c.MeleeAimbot, v => { c.MeleeAimbot = v; Assist.Changed(); },
                "When you swing yourself, you turn toward the monster the swing can hit.", On);
            page.Checkbox("Aim the slingshot", () => c.SlingshotAimbot, v => { c.SlingshotAimbot = v; Assist.Changed(); },
                "While you draw the slingshot, it aims at the monster nearest your aim, leading moving ones.", On);
        }

        page.Header("Slingshot aim");
        page.Slider("Range", 3, 20, 1, () => c.SlingshotRange, v => { c.SlingshotRange = v; Assist.Changed(); }, v => $"{v} tiles",
            "How far away a monster can be for the slingshot to aim at it. 10 to begin with.", () => c.AimsSlingshotForYou);
        page.Slider("Lock angle", 15, 180, 5, () => c.SlingshotLockAngle, v => { c.SlingshotLockAngle = v; Assist.Changed(); }, v => $"{v}°",
            "How far off your own aim a monster can be and still be aimed at. 60 to begin with.", () => c.AimsSlingshotForYou);
        page.Button("Reset slingshot aim", () =>
        {
            var defaults = new ModConfig();
            c.SlingshotRange = defaults.SlingshotRange;
            c.SlingshotLockAngle = defaults.SlingshotLockAngle;
            Assist.Changed();
        }, "Puts the two settings above back to what they were to begin with.");
    }

    private static void Mine(PageBuilder page)
    {
        ModConfig c = Assist.Config;
        MiningSettings m = c.Mining;
        void Changed() => Assist.Changed();

        if (!page.Menu.IsTitleMode)
        {
            page.Button(MinePilot.ActiveHere ? "Stop the descent" : "Start the descent", () => Starts.Mine(page.Menu),
                $"{Key(c.MineKey)} does the same.\n\nIt walks, breaks rocks, fights, eats and takes ladders by itself. Your movement keys take over while you hold them. {Key(c.MineKey)}, Esc or opening a menu stops it.\n\nYou need a pickaxe in your backpack, and a weapon if it's to fight.");
        }
        page.Choice("On each floor", new[] { (nameof(EachFloor.GoDown), "Go down"), (nameof(EachFloor.ClearIt), "Clear it first") },
            () => m.EachFloor.ToString(), v => { m.EachFloor = Enum.Parse<EachFloor>(v); Changed(); },
            "Go down: it heads for the ladder, and collects what's near its route.\n\nClear it first: it collects everything ticked below, wherever it is on the floor, in one trip that ends at the way down. Plain rocks are still only broken when they're in the way. Slower, and it takes more energy.");
        page.Slider("Stop at floor", 0, 300, 5, () => m.StopAtFloor, v => { m.StopAtFloor = v; Changed(); }, v => v == 0 ? "The bottom" : $"Floor {v}",
            "The bottom is floor 120 in the Mines. The Skull Cavern has none: there it goes on until something under \"Staying alive\" sends it home.");
        page.Checkbox("Know where the ladder hides", () => m.KnowLadderRock, v => { m.KnowLadderRock = v; Changed(); },
            "The game decides at the start of the day which rocks uncover a ladder. On, it works that out and goes for the quickest one. Off, it breaks the nearest rocks until a ladder turns up, as you would.\n\nIt only chooses which rock to hit: the game isn't changed.");

        page.Header("What to collect");
        page.Checkbox("Ore and coal", () => m.MineOre, v => { m.MineOre = v; Changed(); }, "Copper, iron, gold, iridium and radioactive nodes, and coal.");
        page.Checkbox("Gems", () => m.MineGems, v => { m.MineGems = v; Changed(); }, "Gem nodes (diamond, ruby, emerald and the rest) and mystic stones.");
        page.Checkbox("Geodes", () => m.MineGeodes, v => { m.MineGeodes = v; Changed(); }, "The rocks with a geode in them.");
        page.Checkbox("Barrels and crates", () => m.MineBarrels, v => { m.MineBarrels = v; Changed(); }, "Broken open for what's inside.");
        page.Checkbox("Chests and coal carts", () => m.OpenChests, v => { m.OpenChests = v; Changed(); },
            "The reward chests on floors 10, 20, 40 and so on, the Skull Cavern's treasure rooms, and the coal carts, however far out of the way.\n\nA chest is left shut when your backpack has no room for what's in it: the game keeps it for next time.");
        page.Checkbox("Pick things up", () => m.PickUpItems, v => { m.PickUpItems = v; Changed(); },
            "What rocks and monsters drop, and quartz, mushrooms and the like. What your backpack has no room for is left.");
        page.Slider("Longest detour", 0, 60, 5, () => m.DetourTiles, v => { m.DetourTiles = v; Changed(); }, v => v == 0 ? "None" : $"{v} tiles",
            "How much one thing may add to the trip down, counting steps and swings of the pickaxe. More collects more and goes down slower. 30 to begin with.\n\nNot used with \"Clear it first\": then everything is collected.", () => m.EachFloor == EachFloor.GoDown);

        page.Header("Monsters and holes");
        page.Choice("Monsters", new[] { ("false", "Up close only"), ("true", "Hunt them all") }, () => m.HuntMonsters ? "true" : "false", v => { m.HuntMonsters = v == "true"; Changed(); },
            "Up close only: it fights what comes near, and walks on when there's a ladder in sight.\n\nHunt them all: every floor is cleared of monsters first. Where no ladder appears before they're dead, it always does that.\n\nIt blocks and attacks here whatever the Combat page says.");
        page.Checkbox("Jump down holes", () => m.JumpDownHoles, v => { m.JumpDownHoles = v; Changed(); },
            "In the Skull Cavern, takes a hole rather than a ladder: several floors at once, for some health.\n\nNever when the fall could take you below the health it leaves at.");

        page.Header("Staying alive");
        page.Checkbox("Eat when low", () => m.EatFood, v => { m.EatFood = v; Changed(); }, "Eats from your backpack when health or energy runs low: the cheapest food that helps, first.");
        page.Slider("Below health", 10, 90, 5, () => m.EatHealthPercent, v => { m.EatHealthPercent = v; Changed(); }, v => $"{v}%", "It eats when your health is under this. 50% to begin with.", () => m.EatFood, sub: true);
        page.Slider("Below energy", 5, 150, 5, () => m.EatEnergy, v => { m.EatEnergy = v; Changed(); }, v => v.ToString(), "It eats when your energy is under this. 30 to begin with.", () => m.EatFood, sub: true);
        page.Slider("Dearest food", 0, 2000, 25, () => m.FoodPriceCap, v => { m.FoodPriceCap = v; Changed(); }, v => $"{v}g", "Food that sells for more than this is never eaten. 300g to begin with.", () => m.EatFood, sub: true);
        page.Slider("Leave below health", 5, 80, 5, () => m.LeaveHealthPercent, v => { m.LeaveHealthPercent = v; Changed(); }, v => $"{v}%",
            "With nothing left to eat and health under this, it walks back to the ladder up and leaves. 30% to begin with.\n\nIt also leaves if it finds no way down for a minute.");
        page.Slider("Leave below energy", 0, 100, 5, () => m.LeaveEnergy, v => { m.LeaveEnergy = v; Changed(); }, v => v.ToString(), "With nothing left to eat and energy under this, it leaves. 15 to begin with.");
        page.Slider("Leave by", 12, 26, 1, () => m.LeaveByTime <= 0 ? 26 : Math.Clamp(m.LeaveByTime / 100, 12, 25), v => { m.LeaveByTime = v >= 26 ? 0 : v * 100; Changed(); }, ClockLabel,
            "It leaves when the clock gets to this, so that 2am doesn't find you in the mines. Midnight to begin with.");
        page.Choice("Full backpack", new[] { ("true", "Leave"), ("false", "Keep going") }, () => m.LeaveWhenFull ? "true" : "false", v => { m.LeaveWhenFull = v == "true"; Changed(); },
            "With no empty slot left it goes on collecting what still stacks: with a few gold ore in your backpack, gold nodes are still mined.\n\nThis is for when nothing it mines around here would stack either. Leave: it goes home. Keep going: it carries on down.");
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

    private static void Farm(PageBuilder page)
    {
        ModConfig c = Assist.Config;
        FarmingSettings f = c.Farming;
        AssistMenu menu = page.Menu;
        void Changed() => Assist.Changed();

        if (!menu.IsTitleMode)
        {
            page.Button(FarmPilot.ActiveHere ? "Stop farming" : "Start farming", () => Starts.Farm(menu),
                $"{Key(c.FarmKey)} does the same.\n\nAt each place it stands, it picks, clears, digs, plants and waters what's in reach. Your movement keys take over while you hold them. {Key(c.FarmKey)}, Esc or a menu stops it.\n\nIt also stops if you're hurt, and when there's nothing left to do.");
            int marked = FieldMarker.Instance?.Here.Count ?? 0;
            page.Button("Mark a field", () =>
            {
                menu.Close(playSound: false);
                HomePilot.Instance?.CallOff();
                FarmPilot.Instance?.Stop("Farming stopped");
                ForagePilot.Instance?.Stop();
                FieldMarker.Instance?.Begin();
            }, "Shows where to farm: drag over the ground, or click two opposite corners. Right-click a field to take it away. A bar at the top of the screen says how.\n\nClearing and digging only happen inside a field. Soil that's tilled already is looked after wherever it is.\n\n" + (marked == 0 ? "No field is marked here." : marked == 1 ? "1 field is marked here." : $"{marked} fields are marked here."));
            page.Button("Clear an area", () =>
            {
                menu.Close(playSound: false);
                HomePilot.Instance?.CallOff();
                MinePilot.Instance?.Stop("Mine descent stopped");
                FarmPilot.Instance?.Stop("Farming stopped");
                ForagePilot.Instance?.Stop();
                FieldMarker.Instance?.BeginClearing();
            }, "Drag over an area, and it's cleared once, straight away: weeds, stones, twigs, grass, trees, stumps, logs and boulders. What they drop is fetched.\n\nCrops, soil, buildings, fruit trees, tapped trees and anything you placed are left as they are. So is what your tools can't break: the message at the end lists it.");
            page.Button("Forget fields", () =>
            {
                FieldMarker.Instance?.ForgetHere();
                Game1.playSound("trashcan");
                menu.Refresh();
            }, "Unmarks every field in the place you're standing in. Nothing on the ground changes.");
        }
        page.Checkbox("The whole farm", () => f.WholeFarm, v => { f.WholeFarm = v; Changed(); },
            "When the place you're in is done, it goes on to the rest: barns, coops, sheds, the greenhouse, the farm cave, your house and cellar. Only where there's something to do, nearest first. It shuts gates behind it.\n\nNot to slime hutches or other players' homes.\n\nOff: only the place you're standing in.");

        page.Header("Crops");
        page.Checkbox("Water", () => f.Water, v => { f.Water = v; Changed(); },
            "Every crop and garden pot that needs it, except what sprinklers or rain have done. When the can is empty it walks to the nearest water and fills it.");
        page.Checkbox("Pick what's ripe", () => f.Harvest, v => { f.Harvest = v; Changed(); },
            "By hand, or with the scythe where it's needed (wheat, for one). Dead crops are cleared away.\n\nIt stops picking when the backpack has no room, so nothing is dropped.");
        page.Checkbox("Leave flowers", () => f.LeaveFlowers, v => { f.LeaveFlowers = v; Changed(); }, "Ripe flowers stay standing, for the bees.", () => f.Harvest, sub: true);
        page.Checkbox("Plant", () => f.Plant, v => { f.Plant = v; Changed(); },
            "Seeds from your backpack go into empty tilled soil. The ones that won't grow here this season stay in the backpack.\n\nTrellis crops go on every other row, so that each can still be reached.\n\nOnly the kinds you carry when you start: seeds that weeds drop are left for you.");
        page.Checkbox("Fertilize first", () => f.Fertilize, v => { f.Fertilize = v; Changed(); },
            "If you carry fertilizer, it goes down before the seed.\n\nSpeed-Gro when that brings one more picking this season, or gets a crop ripe in time. Otherwise the best quality fertilizer you have. Retaining Soil only where no sprinkler reaches.", () => f.Plant, sub: true);
        page.Choice("Which kind first", new[] { (nameof(FertilizerFirst.Best), "What's best"), (nameof(FertilizerFirst.Quality), "Quality"), (nameof(FertilizerFirst.Speed), "Speed-Gro"), (nameof(FertilizerFirst.Water), "Retaining Soil") },
            () => f.FertilizerFirst.ToString(), v => { f.FertilizerFirst = Enum.Parse<FertilizerFirst>(v); Changed(); },
            "Which fertilizer to use first when you carry more than one kind. \"What's best\" decides for each crop.", () => f.Plant && f.Fertilize, sub: true);
        page.Checkbox("Feed growing crops too", () => f.FertilizeGrowing, v => { f.FertilizeGrowing = v; Changed(); },
            "What planting leaves over goes on crops that are growing already, where it still helps: Speed-Gro if it saves a day, Retaining Soil where no sprinkler reaches, and the others only before the seed has sprouted (the game's own rule).", () => f.Plant && f.Fertilize, sub: true);

        page.Header("In the fields you've marked");
        page.Checkbox("Clear them", () => f.Clear, v => { f.Clear = v; Changed(); },
            "Weeds, stones, twigs, grass, trees, stumps, logs and boulders, each with the right tool.\n\nAll of a field or none of it: if something needs a better tool than you carry, it doesn't start on that field, and says why.\n\nNever anything you placed, buildings, fruit trees or tapped trees.");
        page.Checkbox("Dig new ground", () => f.Till, v => { f.Till = v; Changed(); },
            "Only when there are more seeds than soil for them, and only as many tiles as the seeds left over need.\n\nWhere a sprinkler reaches comes first, then next to the soil that's there.", () => f.Plant);
        page.Checkbox("Place sprinklers", () => f.PlaceSprinklers, v => { f.PlaceSprinklers = v; Changed(); },
            "Sprinklers in your backpack go where the fewest water the most: crops first, then soil, then ground still to be dug.\n\nOne that would water next to nothing stays in your backpack. Ones that are there already are never moved.");
        page.Checkbox("Place scarecrows", () => f.PlaceScarecrows, v => { f.PlaceScarecrows = v; Changed(); },
            "Scarecrows in your backpack go where they guard the most crops that nothing guards yet, on the ground that costs the least growing room.\n\nOnly on the farm itself: crows go nowhere else.");
        page.Checkbox("Show the outlines", () => f.ShowFields, v => { f.ShowFields = v; Changed(); }, "Draws the fields you've marked while the work is being done.");

        page.Header("Around the farm");
        page.Checkbox("Look after animals", () => f.Animals, v => { f.Animals = v; Changed(); },
            "Pets each one (and your cat or dog), milks and shears with the pail and shears you carry, and fills the trough with hay.\n\nAnimals want to sleep from 7pm: after that they aren't petted.");
        page.Checkbox("Empty machines", () => f.Machines, v => { f.Machines = v; Changed(); },
            "Takes what's finished out of kegs, jars, bee houses, tappers, crab pots and every other machine it can walk up to. It never puts anything in one.");
        page.Checkbox("Pick fruit and tea", () => f.FruitTrees, v => { f.FruitTrees = v; Changed(); }, "Shakes fruit trees that have fruit on them, picks tea bushes, and gathers what falls.");
        page.Checkbox("Pick things up", () => f.Gather, v => { f.Gather = v; Changed(); },
            "Forage, truffles and eggs lying on your own ground. With a hoe in your backpack it also digs up the spots where something's buried.");
        page.Checkbox("Offer to fetch from chests", () => f.UseChests, v => { f.UseChests = v; Changed(); },
            "Before it starts, it looks for what the work could use and you don't carry: a tool, seeds, fertilizer, sprinklers, scarecrows. If a chest has some, it asks you, with a tick box for each.\n\nNothing leaves a chest unless you say yes. What you say no to isn't asked again that day.");

        page.Header("When to stop");
        page.Checkbox("Eat when energy is low", () => f.EatFood, v => { f.EatFood = v; Changed(); }, "Watering, digging and chopping cost energy. It eats from your backpack when that runs low: the cheapest food that helps, first.");
        page.Slider("Below energy", 5, 150, 5, () => f.EatEnergy, v => { f.EatEnergy = v; Changed(); }, v => v.ToString(), "It eats when your energy is under this. 30 to begin with.", () => f.EatFood, sub: true);
        page.Slider("Dearest food", 0, 2000, 25, () => f.FoodPriceCap, v => { f.FoodPriceCap = v; Changed(); }, v => $"{v}g", "Food that sells for more than this is never eaten. 300g to begin with.", () => f.EatFood, sub: true);
        page.Slider("Stop below energy", 0, 100, 5, () => f.StopEnergy, v => { f.StopEnergy = v; Changed(); }, v => v.ToString(), "With nothing left to eat and energy under this, it stops. 15 to begin with.");
        page.Slider("Stop by", 12, 26, 1, () => f.StopByTime <= 0 ? 26 : Math.Clamp(f.StopByTime / 100, 12, 25), v => { f.StopByTime = v >= 26 ? 0 : v * 100; Changed(); }, ClockLabel, "It stops when the clock gets to this time. Midnight to begin with.");
    }

    private static void Forage(PageBuilder page)
    {
        ModConfig c = Assist.Config;
        ForagingSettings f = c.Foraging;
        AssistMenu menu = page.Menu;
        void Changed() => Assist.Changed();

        if (!menu.IsTitleMode)
            page.Button(ForagePilot.ActiveHere ? "Stop foraging" : "Start foraging", () => Starts.Forage(menu),
                $"{Key(c.ForageKey)} does the same.\n\nYour movement keys take over while you hold them. {Key(c.ForageKey)}, Esc or a menu stops it.\n\nIt ends by itself when there's nothing more to be had, or no time for it before the way home. Then it says what it got, and what it left.");
        page.Checkbox("Every place there's a way to", () => f.Everywhere, v => { f.Everywhere = v; Changed(); },
            "It goes from place to place, wherever you can walk to. Not the desert, the island or the mines.\n\nThe Secret Woods only with a weapon in your backpack: there are slimes. It fights them off, and leaves if that goes badly.\n\nOff: only the place you're in.");
        page.Checkbox("Shake berry bushes", () => f.Berries, v => { f.Berries = v; Changed(); },
            "Salmonberries from the 15th to the 18th of spring, blackberries from the 8th to the 11th of fall.");
        page.Checkbox("Dig up what's buried", () => f.Dig, v => { f.Dig = v; Changed(); },
            "The spots with something wriggling in them. It takes a hoe in your backpack.\n\nDigging costs energy: it stops at the \"Stop below energy\" of the Farming page, and goes on picking things up.");

        page.Header("What to pick up");
        List<ForageKind> kinds = ForagePilot.OutToday(f, look: !menu.IsTitleMode);
        page.Note(menu.IsTitleMode ? "With a farm loaded, what's out today is listed here, to pick up or leave alone." : kinds.Count == 0 ? "Nothing is out today that it knows of." : "What's out today. Untick what you want left where it is, today and any other day.");
        foreach (ForageKind kind in kinds)
        {
            page.Checkbox(kind.Name, () => !f.LeaveAlone.Contains(kind.Id), v =>
            {
                if (v)
                    f.LeaveAlone.Remove(kind.Id);
                else
                    f.LeaveAlone.Add(kind.Id);
                Changed();
            }, kind.Where);
        }
    }

    private static void Festivals(PageBuilder page)
    {
        FestivalSettings f = Assist.Config.Festivals;
        void Changed() => Assist.Changed();

        if (!page.Menu.IsTitleMode && Starts.Festival(page.Menu) is var (label, action))
            page.Button(label, action, "The same button is on the bar at the top of the screen.");

        page.Header("Contests with a clock");
        page.Note("These start by themselves the moment the contest does. Esc stops one.");
        page.Checkbox("Egg Festival: the egg hunt", () => f.EggHunt, v => { f.EggHunt = v; Changed(); },
            "You start the hunt, by talking to Lewis. When he says go, it takes the order that collects the most eggs in the 52 seconds. If someone else gets to an egg first, it plans again.\n\nYour movement keys take over while you hold them.");
        page.Checkbox("Festival of Ice: fishing", () => f.IceFishing, v => { f.IceFishing = v; Changed(); },
            "It walks to the nearest hole in the ice and fishes until the two minutes are up.\n\nFive fish win it. How long one takes to bite is the game's dice, and there's time for five or six, so it isn't won every year.\n\nAll the fishing help is on for this, whatever the Fishing page says.");
        page.Checkbox("Fair: the fishing booth", () => f.FairFishing, v => { f.FairFishing = v; Changed(); },
            "Pay at the booth as usual, and it fishes until the time is up, going for Perfect catches: the booth pays extra star tokens for those.\n\nAll the fishing help is on for this, whatever the Fishing page says.");
        page.Checkbox("Fair: the strength test", () => f.StrengthTest, v => { f.StrengthTest = v; Changed(); },
            "Start the strength test as usual. It swings the hammer at the moment that rings the bell.");

        page.Header("Spirit's Eve");
        page.Note("The maze has no clock, so it waits for you to press its button.");
        page.Checkbox("Show the bar with its button", () => f.ShowButton, v => { f.ShowButton = v; Changed(); },
            "While the maze's chest still has its prize: a bar at the top of the screen, with a button that walks you through to the chest, the hidden way included, and opens it.\n\nThe same bar offers to go on with an egg hunt or a fishing contest you've stopped, or one that's switched off above.");
    }

    private static void Home(PageBuilder page)
    {
        ModConfig c = Assist.Config;
        HomeSettings h = c.Home;
        AssistMenu menu = page.Menu;
        bool On() => h.Enabled;
        void Changed() => Assist.Changed();

        if (!menu.IsTitleMode)
        {
            page.Button(HomePilot.GoingHere ? "Stop going home" : "Go home now", () => Starts.Home(menu),
                $"Walks you home from where you are, whatever the time, by the quickest way. {Key(c.HomeKey)} does the same.");
            string outlook = HomePilot.Instance?.Outlook() ?? "";
            if (outlook.Length > 0)
                page.Note(outlook);
        }
        page.Checkbox("Take me home before 2:00am", () => h.Enabled, v => { h.Enabled = v; Changed(); },
            $"From 6:00pm it knows how long the way home takes. When only that and your spare time are left, it says so, waits five seconds, and sets off.\n\n{Key(c.HomeKey)} says no for tonight, and stops it on the way (so does Esc).\n\nIt takes minecarts, the bus and the boat too.");
        page.Slider("Time to spare", HomeSettings.LeastSpare, HomeSettings.MostSpare, 10, () => h.SpareMinutes, v => { h.SpareMinutes = v; Changed(); }, SpareLabel,
            "How long before 2:00am you want to be home, on the game's clock. 30 minutes to begin with.\n\nThis is on top of what it already allows for things that get in the way.", On, sub: true);
        page.Checkbox("Warp totem if it's too late", () => h.UseTotem, v => { h.UseTotem = v; Changed(); },
            "If walking can't get you home by 2:00am any more, and there's a Warp Totem: Farm in your backpack, it uses one up. Never when walking still does it.\n\nA Return Scepter costs nothing, so that's used whenever it's quicker, whatever this says.", On, sub: true);
        page.Checkbox("Go to bed as well", () => h.GoToBed, v => { h.GoToBed = v; Changed(); },
            "Off: it stops beside your bed, and you decide when the day ends.\n\nOn: it gets into bed and says yes to sleeping, so the day ends and the game saves.");
        page.Note("If there's no way home that it can walk, it tells you while there's still time to do something about it.");
    }

    private static string SpareLabel(int minutes) => minutes < 60 ? $"{minutes} min" : minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes / 60} h {minutes % 60} min";

    private static void Everyone(PageBuilder page)
    {
        ModConfig c = Assist.Config;
        AssistMenu menu = page.Menu;
        page.Choice("Order", new[] { (nameof(PeopleOrder.Name), "By name"), (nameof(PeopleOrder.Place), "By place") },
            () => c.PeopleOrder.ToString(), v => { c.PeopleOrder = Enum.Parse<PeopleOrder>(v); Assist.Changed(); menu.Refresh(); },
            "Other players are always listed first.");
        if (Whereabouts.Guesses)
            page.Note("As a farmhand your game is only told about the area you're in. Everyone else is placed by today's schedule, which can be wrong.");

        List<Person> people = Whereabouts.Find(c.PeopleOrder);
        foreach (Person person in people)
            page.Add(new PeopleRow(person, page.Width, () => menu.Close(playSound: false)));
        if (people.Count == 0)
            page.Note("Nobody to list yet.");
    }

    private static void Controls(PageBuilder page)
    {
        ModConfig c = Assist.Config;
        var keys = new (string Label, Func<KeybindList> Get, Action<KeybindList> Set, string Help)[]
        {
            ("Open this menu", () => c.MenuKey, v => c.MenuKey = v, "Works in game and on the title screen."),
            ("Auto-fishing on/off", () => c.FishingToggleKey, v => c.FishingToggleKey = v, "Turns all the fishing help on or off."),
            ("Combat assist on/off", () => c.CombatToggleKey, v => c.CombatToggleKey = v, "Turns all the fighting help on or off."),
            ("Mine descent start/stop", () => c.MineKey, v => c.MineKey = v, "Starts a descent from the mine floor you're on, or stops the one that's going."),
            ("Farm chores start/stop", () => c.FarmKey, v => c.FarmKey = v, "Starts the farm chores where you're standing, or stops them."),
            ("Foraging start/stop", () => c.ForageKey, v => c.ForageKey = v, "Starts gathering what grows wild, from where you're standing, or stops it."),
            ("Quests start/stop", () => c.QuestKey, v => c.QuestKey = v, "Starts doing the quests in your journal, or stops it."),
            ("Go home / stay out", () => c.HomeKey, v => c.HomeKey = v, "Walks you home now. When you're about to be taken home, or are on the way, it stops that instead."),
            ("Where is everyone", () => c.PeopleKey, v => c.PeopleKey = v, "Opens this menu on the People page."),
            ("Find items", () => c.ItemsKey, v => c.ItemsKey = v, "Opens this menu on the Find items page. No key is set to begin with."),
        };
        foreach (var key in keys)
        {
            page.Add(new KeybindRow(key.Label, page.Width, key.Get, v => { key.Set(v); Assist.Changed(); },
                button => keys.Where(other => other.Label != key.Label && Has(other.Get(), button)).Select(other => other.Label).FirstOrDefault()), key.Help);
        }
        page.Note("Click a key, then press the new one. Esc leaves it as it was.");
    }

    /*********
    ** Helpers
    *********/
    internal static string Key(KeybindList keys) => keys.IsBound ? keys.ToString() : "(no key)";

    private static bool Has(KeybindList list, SButton button) => list.Keybinds.Any(keybind => keybind.Buttons.Length == 1 && keybind.Buttons[0] == button);
}
