using System;
using System.Collections.Generic;
using Junimotone.Farming;
using Junimotone.Festivals;
using Junimotone.Foraging;
using Junimotone.Homing;
using Junimotone.Mining;
using Junimotone.Quests;
using Junimotone.Walking;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace Junimotone.Menu;

/// <summary>Starting and stopping what walks the farmer, from the menu. One thing at a time: whatever else is going stops.</summary>
internal static class Starts
{
    /// <summary>Stop what has the farmer by the hand, whichever it is, for something else that was asked for.</summary>
    public static void MakeWay()
    {
        QuestPilot.Instance?.Stop(quiet: true);
        MinePilot.Instance?.Stop("Mine descent stopped");
        FarmPilot.Instance?.Stop("Farming stopped");
    }

    public static void Quests(AssistMenu menu)
    {
        menu.Close(playSound: false);
        HomePilot.Instance?.CallOff();
        FarmPilot.Instance?.Stop("Farming stopped");
        if (!QuestPilot.ActiveHere)
            MinePilot.Instance?.Stop("Mine descent stopped");
        QuestPilot.Instance?.Toggle();
    }

    public static void Mine(AssistMenu menu)
    {
        menu.Close(playSound: false);
        HomePilot.Instance?.CallOff();
        QuestPilot.Instance?.Stop();
        FarmPilot.Instance?.Stop("Farming stopped");
        ForagePilot.Instance?.Stop();
        WalkPilot.Instance?.Stop();
        MinePilot.Instance?.Toggle();
    }

    public static void Forage(AssistMenu menu)
    {
        menu.Close(playSound: false);
        HomePilot.Instance?.CallOff();
        QuestPilot.Instance?.Stop();
        FarmPilot.Instance?.Stop("Farming stopped");
        MinePilot.Instance?.Stop("Mine descent stopped");
        ForagePilot.Instance?.Toggle();
    }

    public static void Farm(AssistMenu menu)
    {
        menu.Close(playSound: false);
        HomePilot.Instance?.CallOff();
        QuestPilot.Instance?.Stop();
        MinePilot.Instance?.Stop("Mine descent stopped");
        FarmPilot.Instance?.Toggle();
    }

    public static void Home(AssistMenu menu)
    {
        menu.Close(playSound: false);
        HomePilot.Instance?.Toggle();
    }

    /// <summary>What there is to start or stop at the festival that's on, or null.</summary>
    public static (string Label, Action Action)? Festival(AssistMenu menu)
    {
        if (FestivalPilot.ActiveHere)
        {
            return ("Stop playing for me", () =>
            {
                FestivalPilot.Instance?.Stop();
                menu.Refresh();
            });
        }
        string? label = (FestivalPilot.Instance?.OnOffer ?? Contest.None) switch
        {
            Contest.Maze => "Walk me to the prize",
            Contest.EggHunt => "Hunt the eggs for me",
            Contest.IceFishing => "Fish for me",
            _ => null,
        };
        return label is null ? null : (label, () =>
        {
            menu.Close(playSound: false);
            FestivalPilot.Instance?.Start();
        });
    }
}

/// <summary>The first page: each helper on a line, with whether it's on, the key for it, and a switch or a button to start it.</summary>
internal static class OverviewPage
{
    public static void Build(PageBuilder page)
    {
        ModConfig c = Assist.Config;
        AssistMenu menu = page.Menu;
        bool inGame = !menu.IsTitleMode;

        if (inGame && Starts.Festival(menu) is var (label, action))
        {
            page.Add(new HelperRow("The contest here", page.Width, "(O)373", "", () => "Festivals") { Go = () => menu.ShowTab("festivals"), Do = (FestivalPilot.ActiveHere ? "Stop" : "Start", action) },
                label + ".");
        }
        page.Add(new HelperRow("Fishing", page.Width, "(T)IridiumRod", KeyOf(c.FishingToggleKey),
                () => !c.AutoFishing ? "Off" : c.FishingMode == FishingMode.Auto ? "Carries on from one cast" : "Does what you've picked")
            {
                Go = () => menu.ShowTab("fishing"),
                Switch = (() => c.AutoFishing, v => { c.AutoFishing = v; Assist.Changed(); }),
            }, "Casts, hooks, reels in, takes the treasure and casts again.\n\nClick the line for its settings.");
        page.Add(new HelperRow("Combat", page.Width, "(W)4", KeyOf(c.CombatToggleKey),
                () => !c.CombatAssist ? "Off" : c.CombatMode == CombatMode.Auto ? "Blocks and swings for you" : "Does what you've picked")
            {
                Go = () => menu.ShowTab("combat"),
                Switch = (() => c.CombatAssist, v => { c.CombatAssist = v; Assist.Changed(); }),
            }, "With a weapon in your hand, it blocks, swings when it's sure to hit, and knocks shots away. You do the walking.\n\nClick the line for its settings.");
        page.Add(new HelperRow("Home in time", page.Width, "(O)688", KeyOf(c.HomeKey),
                () => !c.Home.Enabled ? "Off" : "Home before 2:00am")
            {
                Go = () => menu.ShowTab("home"),
                Switch = (() => c.Home.Enabled, v => { c.Home.Enabled = v; Assist.Changed(); }),
                HelpNow = () => (inGame && c.Home.Enabled && HomePilot.Instance?.Outlook() is { Length: > 0 } outlook ? outlook + "\n\n" : "") + $"In the evening it sets off while there's still time to be in bed by 2:00am.\n\n{(c.HomeKey.IsBound ? $"{c.HomeKey} walks you home now, whatever the time.\n\n" : "")}Click the line for its settings.",
            });
        page.Add(new HelperRow("Mine descent", page.Width, "(T)Pickaxe", KeyOf(c.MineKey),
                () => c.Mining.EachFloor == EachFloor.GoDown ? "Straight down" : "Clears each floor")
            {
                Go = () => menu.ShowTab("mining"),
                Do = inGame ? (MinePilot.ActiveHere ? "Stop" : "Start", () => Starts.Mine(menu)) : null,
            }, "Goes down the Mines or the Skull Cavern for you, from the floor you're standing on. Go in first, with a pickaxe.\n\nClick the line for its settings.");
        page.Add(new HelperRow("Farm chores", page.Width, "(T)WateringCan", KeyOf(c.FarmKey),
                () => c.Farming.WholeFarm ? "The whole farm" : "Only where you stand")
            {
                Go = () => menu.ShowTab("farming"),
                Do = inGame ? (FarmPilot.ActiveHere ? "Stop" : "Start", () => Starts.Farm(menu)) : null,
            }, "Waters, picks, plants, and looks after the animals, starting where you're standing. It clears and digs only in fields you've marked.\n\nClick the line for its settings.");
        page.Add(new HelperRow("Foraging", page.Width, "(O)18", KeyOf(c.ForageKey),
                () => c.Foraging.Everywhere ? "The whole valley" : "Only where you stand")
            {
                Go = () => menu.ShowTab("foraging"),
                Do = inGame ? (ForagePilot.ActiveHere ? "Stop" : "Start", () => Starts.Forage(menu)) : null,
            }, "Goes round the valley and gathers what's growing wild today, and is done in time for the way home.\n\nClick the line for its settings.");
        // (Its page is only there in a game: that's where there's a journal.)
        page.Add(new HelperRow("Quests", page.Width, "", KeyOf(c.QuestKey),
                () => !inGame ? "Does what's in your journal" : QuestBook.Listed(Game1.player).Count is int listed and > 0 ? $"{listed} in your journal" : "Journal is empty")
            {
                Picture = Pages.JournalIcon,
                Go = inGame ? () => menu.ShowTab(Pages.QuestsTab) : null,
                Do = inGame ? (QuestPilot.ActiveHere ? "Stop" : "Start", () => Starts.Quests(menu)) : null,
            }, "Does the quests and special orders in your journal: gets what they ask for, hands it over, and collects the rewards. It asks before it uses anything of yours.\n\nClick the line to see them all.");
    }

    private static string KeyOf(StardewModdingAPI.Utilities.KeybindList keys) => keys.IsBound ? keys.ToString() : "";
}

/// <summary>A helper on the first page: its picture, its name, how it's set, its key, and a switch or a button. A click on the rest of the line goes to its page.</summary>
internal sealed class HelperRow : MenuRow
{
    private const int ButtonWidth = 96;
    private const int TextX = 80;

    private readonly string icon, key;
    private readonly Func<string> state;
    private readonly Rectangle end;

    public HelperRow(string label, int width, string icon, string key, Func<string> state)
        : base(label, width)
    {
        this.icon = icon;
        this.key = key;
        this.state = state;
        end = new Rectangle(width - Edge - ButtonWidth, 18, ButtonWidth, 44);
    }

    /// <summary>A picture that's no item's, from the game's sheet of small ones.</summary>
    public Rectangle? Picture { get; init; }

    /// <summary>What a click on the line does.</summary>
    public Action? Go { get; init; }

    /// <summary>For something that's on or off.</summary>
    public (Func<bool> Get, Action<bool> Set)? Switch { get; init; }

    /// <summary>For something that's started.</summary>
    public (string Label, Action Action)? Do { get; init; }

    /// <summary>What it does, when that's something that changes.</summary>
    public Func<string>? HelpNow { get; init; }

    /// <summary>The switch or the button, or empty if there's neither.</summary>
    public Rectangle EndBounds => Switch is not null ? new Rectangle(end.Right - 36, 22, 36, 36) : Do is not null ? end : Rectangle.Empty;

    public override int Height => 80;

    private Rectangle Text => new(8, 8, Width - 32 - (EndBounds.Width > 0 ? ButtonWidth + 12 : 0), 64);

    // (A controller goes to the switch or the button first, and left from there is the line itself.)
    public override IReadOnlyList<Rectangle> Spots => EndBounds.Width > 0 ? new[] { Text, EndBounds } : new[] { Text };

    public override int FirstSpot => 1;

    /// <summary>What's right of the picture and left of the switch.</summary>
    private int TextRoom => (EndBounds.Width > 0 ? EndBounds.X : Width) - 16 - TextX;

    public override int LabelRoom => TextRoom - (key.Length > 0 ? Look.KeyWidth(key) + 16 : 0);

    public string State => state();

    public override (string Title, string Text) About(Point at) => (Label, HelpNow?.Invoke() ?? Help);

    public override void Click(Point at, bool byPad)
    {
        if (at.X >= end.X - 8 && EndBounds.Width > 0)
        {
            if (Switch is var (get, set))
            {
                Game1.playSound("drumkit6");
                set(!get());
            }
            else if (EndBounds.Contains(at))
            {
                Game1.playSound("bigSelect");
                Do!.Value.Action();
            }
        }
        else
            Go?.Invoke();
    }

    public override void Draw(SpriteBatch b, Rectangle at, bool hot)
    {
        var square = new Rectangle(at.X + Edge, at.Y + 16, 48, 48);
        if (Picture is Rectangle picture)
            Look.Icon(b, square, Game1.mouseCursors, picture);
        else
            Look.Item(b, square, icon);
        bool off = Switch is var (get, _) && !get();
        Look.Bold(b, Look.Fit(Label, LabelRoom), at.X + TextX, at.Y + 12, Look.Accent * (off ? 0.6f : 1f));
        Look.Text(b, Look.Fit(state(), TextRoom), at.X + TextX, at.Y + 43, Look.Faint, shadow: false);
        if (key.Length > 0)
            Look.Key(b, new Rectangle(at.X + TextX + Math.Min(LabelRoom, Look.Wide(Label)) + 16, at.Y + 8, Look.KeyWidth(key), 34), key);
        if (Switch is not null)
            Look.Tick(b, On(at, EndBounds), !off, on: true);
        else if (Do is var (label, _))
            Look.Button(b, On(at, end), label, hot: Hot(at, end));
    }
}
