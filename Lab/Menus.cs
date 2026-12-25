using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Newtonsoft.Json;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;

namespace JunimotoneLab;

/// <summary>
/// "menu": work the mod's menu, one step of the scenario's <see cref="Scenario.Steps"/> after the other, with
/// the display's real pointer and real keys, and compare what comes of it with what a step expects. The same
/// steps can be made on the title screen, before there's a farm (<see cref="Plan.Title"/>).
/// </summary>
internal sealed partial class LabEntry
{
    private bool IsMenu => scenario.Kind.Equals("menu", StringComparison.OrdinalIgnoreCase);

    private readonly Queue<string> menuSteps = new();
    private readonly List<string> menuWrong = new(), menuSaid = new();
    private int menuNext, menuSpeed, menuDraw, menuTitleAt;
    private int menuMeasured;
    private long menuNotBefore;
    private (string On, int Top, string Focus) menuWas;

    private static Type MenuType => AccessTools.TypeByName("Junimotone.Menu.AssistMenu");
    private static Type LookType => AccessTools.TypeByName("Junimotone.Menu.Look");

    /// <summary>The mod's own menu, if that's what's open.</summary>
    private static object? OpenMenu => AccessTools.Property(MenuType, "Current")!.GetValue(null);

    /// <summary>A field or property, whatever its access.</summary>
    private static object? Read(object from, string name)
    {
        for (Type? type = from.GetType(); type is not null; type = type.BaseType)
        {
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            if (type.GetField(name, any) is { } field)
                return field.GetValue(from);
            if (type.GetProperty(name, any) is { } property)
                return property.GetValue(from);
        }
        throw new InvalidOperationException($"{from.GetType().Name} has no {name}");
    }

    private static object? Ask(object of, string name, params object?[] with) => AccessTools.Method(of.GetType(), name)!.Invoke(of, with);

    private static T Look<T>(string name, params object?[] with) => (T)AccessTools.Method(LookType, name)!.Invoke(null, with)!;

    private static List<object> RowsOf(object menu) => ((IEnumerable)Read(menu, "Rows")!).Cast<object>().ToList();

    private static List<Rectangle> SpotsOf(object row) => ((IEnumerable<Rectangle>)Read(row, "Spots")!).ToList();

    private void BeginMenu(IEnumerable<string> steps)
    {
        menuSteps.Clear();
        menuWrong.Clear();
        menuSaid.Clear();
        menuMeasured = 0;
        foreach (string step in steps)
            menuSteps.Enqueue(step);
        PadMode(false);
        FreshSettings();
        foreach (var pair in plan.Config)
            SetConfig(pair.Key, pair.Value);
        menuSpeed = speed;
        menuDraw = drawEvery;
        speed = 1;
        drawEvery = 1;
        FocusWindow();
        scenarioStart = Game1.ticks;
        menuNext = Game1.ticks + 30;
        phase = Phase.Running;
    }

    /// <summary>Make the next step when it's due. Returns false when the last has been made.</summary>
    private bool StepMenu()
    {
        if (Context.IsWorldReady)
            Game1.gameTimeInterval = 0;
        // (In real time too: the game makes up for a slow frame with several quick ticks, and a key pressed and let go
        // between two looks at the keyboard is never seen.)
        if (Game1.ticks < menuNext || Environment.TickCount64 < menuNotBefore)
            return true;
        if (menuSteps.Count == 0)
            return false;
        string step = menuSteps.Dequeue();
        menuNext = Game1.ticks + 6;
        bool real = step.Split(':')[0] is "press" or "keyup" or "point" or "click" or "clickpage" or "clickclose" or "clickmenu" or "pointbar" or "down" or "up" or "wheel" or "shot";
        try
        {
            string[] parts = step.Split(':', 2);
            MakeMenuStep(parts[0], parts.Length > 1 ? parts[1] : "");
        }
        catch (Exception ex)
        {
            menuWrong.Add($"{step}: {((ex as TargetInvocationException)?.InnerException ?? ex).Message}");
        }
        if (real)
            menuNotBefore = Environment.TickCount64 + 80;
        return true;
    }

    private void RunMenu()
    {
        if (StepMenu())
            return;
        if (Game1.activeClickableMenu is not null)
            Game1.exitActiveMenu();
        EndMenu(scenario.Name);
        foreach (Action undo in Enumerable.Reverse(itemUndo))
            undo();
        itemUndo.Clear();
        phase = Phase.Between;
        waitUntil = Game1.ticks + 20;
    }

    /// <summary>Controller mode on or off. (Forced: left to itself the game switches it off at the first key or move of the mouse, there being no controller here.)</summary>
    private static void PadMode(bool on)
    {
        Game1.options.gamepadMode = on ? Options.GamepadModes.ForceOn : Options.GamepadModes.Auto;
        Game1.options.snappyMenus = Game1.options.gamepadControls = on;
    }

    /// <summary>Every setting and key the way the mod ships, saved too: what a case changes is only its own.</summary>
    private void FreshSettings()
    {
        object config = Config, fresh = Activator.CreateInstance(config.GetType())!;
        foreach (PropertyInfo property in config.GetType().GetProperties().Where(property => property.CanWrite))
            property.SetValue(config, property.GetValue(fresh));
        Type assist = AccessTools.TypeByName("Junimotone.Assist");
        AccessTools.Method(assist, "Changed")!.Invoke(null, null);
        AccessTools.Method(assist, "SaveConfig")!.Invoke(null, null);
    }

    private void EndMenu(string name)
    {
        FreshSettings();
        AccessTools.Property(WhereType, "EstimateEverything")!.SetValue(null, false);
        PadMode(false);
        speed = menuSpeed;
        drawEvery = menuDraw;
        var result = new Dictionary<string, object?>
        {
            ["name"] = name,
            ["wrong"] = menuWrong.ToList(),
            ["said"] = menuSaid.ToList(),
            ["measured"] = menuMeasured,
            ["ticks"] = Game1.ticks - scenarioStart,
        };
        File.AppendAllText(plan.Out, JsonConvert.SerializeObject(result) + "\n");
        Monitor.Log($"Lab: {name}: {menuWrong.Count} wrong.", menuWrong.Count > 0 ? LogLevel.Warn : LogLevel.Info);
    }

    /// <summary>On the title screen: the plan's title cases, before the test save is made. Returns false when there are none left.</summary>
    private bool StepTitleMenu()
    {
        if (menuTitleAt >= plan.Title.Count)
            return false;
        if (scenarioStart == 0)
        {
            Game1.options.desiredUIScale = plan.Title[menuTitleAt].UiScale > 0f ? plan.Title[menuTitleAt].UiScale : 1f;
            BeginMenu(plan.Title[menuTitleAt].Steps);
            phase = Phase.Title;
            menuNext = Game1.ticks + 150;
        }
        else if (!StepMenu())
        {
            EndMenu(plan.Title[menuTitleAt].Name);
            menuTitleAt++;
            scenarioStart = 0;
            if (menuTitleAt >= plan.Title.Count)
                Game1.options.desiredUIScale = 1f;
        }
        return true;
    }

    /*********
    ** Finding things
    *********/
    /// <summary>A row by its label (or by one of its buttons'), scrolled into view, and the part of it that's meant: "#1" the second spot, "#p0" the first part of a choice, "#t40" the slider at 40%, "#line" the label.</summary>
    private static (object Row, Point At) FindSpot(object menu, string which)
    {
        string[] parts = which.Split('#');
        string label = parts[0], part = parts.Length > 1 ? parts[1] : "";
        List<object> rows = RowsOf(menu);
        object? row = null;
        int button = -1;
        foreach (object candidate in rows)
        {
            if (candidate.GetType().Name == "ButtonsRow")
            {
                button = ((IEnumerable<string>)Read(candidate, "Labels")!).ToList().IndexOf(label);
                if (button < 0)
                    continue;
            }
            else if ((string)Read(candidate, "Label")! != label || candidate.GetType().Name is "HeaderRow" or "NoteRow")
                continue;
            row = candidate;
            break;
        }
        if (row is null)
            throw new InvalidOperationException($"there's no line \"{label}\": {string.Join(", ", rows.Select(r => Read(r, "Label")))}");
        for (int i = 0; i < 60 && Ask(menu, "SlotOf", row) is null; i++)
            ((IClickableMenu)menu).receiveScrollWheelAction(rows.IndexOf(row) < (int)Read(Read(menu, "list")!, "Top")! ? 1 : -1);
        if (Ask(menu, "SlotOf", row) is not Rectangle slot)
            throw new InvalidOperationException($"\"{label}\" can't be scrolled to");
        Rectangle at;
        if (button >= 0)
            at = SpotsOf(row)[button];
        else if (part == "line")
            at = new Rectangle(20, (int)Read(row, "Height")! / 2, 1, 1);
        else if (part.StartsWith('p'))
            at = ((IEnumerable<Rectangle>)Read(row, "Parts")!).ElementAt(int.Parse(part[1..]));
        else if (part.StartsWith('t'))
        {
            var track = (Rectangle)Read(row, "TrackBounds")!;
            at = new Rectangle(track.X + 20 + (int)((track.Width - 40) * int.Parse(part[1..]) / 100f), track.Center.Y, 1, 1);
        }
        else
            at = SpotsOf(row)[part.Length > 0 ? int.Parse(part) : (int)Read(row, "FirstSpot")!];
        return (row, new Point(slot.X + at.Center.X, slot.Y + at.Center.Y));
    }

    private object NeedMenu() => OpenMenu ?? throw new InvalidOperationException($"the menu isn't open ({Game1.activeClickableMenu?.GetType().Name ?? "none"} is)");

    /// <summary>A setting by its path: "Farming.Water".</summary>
    private object? Setting(string path)
    {
        object at = Config;
        foreach (string name in path.Split('.'))
            at = Read(at, name)!;
        return at;
    }

    private void Next(params string[] steps)
    {
        List<string> after = menuSteps.ToList();
        menuSteps.Clear();
        foreach (string step in steps.Concat(after))
            menuSteps.Enqueue(step);
    }

    /*********
    ** Steps
    *********/
    private void MakeMenuStep(string what, string arg)
    {
        switch (what)
        {
            case "wait":
                menuNext = Game1.ticks + int.Parse(arg);
                break;
            case "press":
                Tool($"keydown {arg}");
                Next($"keyup:{arg}");
                break;
            case "keyup":
                Tool($"keyup {arg}");
                menuNext = Game1.ticks + 20;
                break;
            case "type":
                Tool($"type --delay 60 {arg}");
                menuNext = Game1.ticks + 45;
                break;
            case "open":
                Type pages = AccessTools.TypeByName("Junimotone.Menu.Pages");
                Game1.activeClickableMenu = (IClickableMenu)Activator.CreateInstance(MenuType, false, Math.Max(0, (int)AccessTools.Method(pages, "IndexOf")!.Invoke(null, new object[] { arg, false })!))!;
                menuNext = Game1.ticks + 12;
                break;
            case "show":
                if (!(bool)Ask(NeedMenu(), "ShowTab", arg)!)
                    throw new InvalidOperationException("there's no such page");
                break;

            // The real pointer.
            case "point":
            case "click":
                Point at = FindSpot(NeedMenu(), arg).At;
                MoveToUi(at.X, at.Y);
                if (what == "click")
                    Next("down", "up");
                break;
            case "down":
                Tool("mousedown 1");
                break;
            case "up":
                Tool("mouseup 1");
                menuNext = Game1.ticks + 10;
                break;
            case "clickpage":
                foreach (object tab in (IEnumerable)Read(NeedMenu(), "tabs")!)
                {
                    var place = (Rectangle)Read(tab, "Item2")!;
                    if ((string)Read(((IList)Read(OpenMenu!, "pages")!)[(int)Read(tab, "Item1")!]!, "Name")! != arg)
                        continue;
                    MoveToUi(place.Center.X, place.Center.Y);
                    Next("down", "up");
                    return;
                }
                throw new InvalidOperationException("that page isn't in the list on the left");
            case "clickclose":
                Rectangle cross = ((IClickableMenu)NeedMenu()).upperRightCloseButton.bounds;
                MoveToUi(cross.Center.X, cross.Center.Y);
                Next("down", "up");
                break;
            case "clickmenu":
                // (Another of the mod's menus: one of its lines.)
                var lines = (List<ClickableComponent>)Read(Game1.activeClickableMenu!, "slots")!;
                MoveToUi(lines[int.Parse(arg)].bounds.Center.X, lines[int.Parse(arg)].bounds.Center.Y);
                Next("down", "up");
                break;
            case "pointbar":
                var bar = (Rectangle)Read(NeedMenu(), "track")!;
                MoveToUi(bar.Center.X, bar.Y + 20 + (int)((bar.Height - 40) * float.Parse(arg, CultureInfo.InvariantCulture) / 100f));
                break;
            case "wheel":
                Tool($"click {(arg.StartsWith('-') ? 4 : 5)}");
                int left = Math.Abs(int.Parse(arg)) - 1;
                if (left > 0)
                    Next($"wheel:{(arg.StartsWith('-') ? "-" : "")}{left}");
                break;

            // A controller. (The game turns its stick and its pad into the movement keys, and A into a click where the pointer is.)
            case "pads":
                PadMode(arg == "on");
                break;
            case "pad":
                IClickableMenu menu = Game1.activeClickableMenu is TitleMenu ? TitleMenu.subMenu : Game1.activeClickableMenu!;
                foreach (string button in arg.Split(' '))
                {
                    switch (button)
                    {
                        case "a":
                            menu.receiveLeftClick(Game1.getMouseX(true), Game1.getMouseY(true));
                            (Game1.activeClickableMenu is TitleMenu ? TitleMenu.subMenu : Game1.activeClickableMenu)?.releaseLeftClick(Game1.getMouseX(true), Game1.getMouseY(true));
                            break;
                        case "lb":
                            menu.receiveGamePadButton(Buttons.LeftShoulder);
                            break;
                        case "rb":
                            menu.receiveGamePadButton(Buttons.RightShoulder);
                            break;
                        default:
                            InputButton[] key = button switch { "up" => Game1.options.moveUpButton, "down" => Game1.options.moveDownButton, "left" => Game1.options.moveLeftButton, _ => Game1.options.moveRightButton };
                            menu.receiveKeyPress(Game1.options.getFirstKeyboardKeyFromInputButtonList(key));
                            break;
                    }
                }
                break;

            case "farmhand":
                // (What a farmhand's list of people is: worked out from the schedules, whoever this is.)
                AccessTools.Property(WhereType, "EstimateEverything")!.SetValue(null, arg == "on");
                break;

            case "set":
                string[] pair = arg.Split('=', 2);
                object holder = Config;
                string[] path = pair[0].Split('.');
                foreach (string name in path[..^1])
                    holder = Read(holder, name)!;
                PropertyInfo property = holder.GetType().GetProperty(path[^1])!;
                property.SetValue(holder, property.PropertyType.IsEnum ? Enum.Parse(property.PropertyType, pair[1]) : Convert.ChangeType(pair[1], property.PropertyType, CultureInfo.InvariantCulture));
                if (OpenMenu is object open)
                    Ask(open, "Refresh");
                break;
            case "expect":
                Expect(arg);
                break;
            case "walkpad":
                WalkPages();
                break;
            case "walkpage":
                Ask(NeedMenu(), "ShowTab", arg);
                ((IClickableMenu)NeedMenu()).snapToDefaultClickableComponent();
                break;
            case "walkon":
                WalkOn(arg);
                break;
            case "audit":
                Audit(arg);
                break;
            case "fit":
                // As it would be on a screen of another size ("1440x900"), and back.
                IClickableMenu fitted = (IClickableMenu)NeedMenu();
                xTile.Dimensions.Rectangle real = Game1.uiViewport;
                int[] size = arg.Split('x').Select(int.Parse).ToArray();
                Game1.uiViewport = new xTile.Dimensions.Rectangle(0, 0, size[0], size[1]);
                try
                {
                    fitted.gameWindowSizeChanged(Rectangle.Empty, Rectangle.Empty);
                    Audit(arg);
                }
                finally
                {
                    Game1.uiViewport = real;
                    fitted.gameWindowSizeChanged(Rectangle.Empty, Rectangle.Empty);
                }
                break;
            case "shot":
                TakePicture(arg);
                break;
            default:
                throw new InvalidOperationException("the lab doesn't know this step");
        }
    }

    /// <summary>"what=value": the open page, a setting, the row a controller is on, and so on.</summary>
    private void Expect(string arg)
    {
        string[] pair = arg.Split('=', 2);
        string is_ = pair[0] switch
        {
            "menu" => Game1.activeClickableMenu is TitleMenu ? TitleMenu.subMenu?.GetType().Name ?? "none" : Game1.activeClickableMenu?.GetType().Name ?? "none",
            "page" => (string)Read(NeedMenu(), "CurrentTabName")!,
            "listening" => ((bool)Read(NeedMenu(), "IsListening")!).ToString(),
            "top" => Read(Read(NeedMenu(), "list")!, "Top")!.ToString()!,
            "bottom" => ((int)Read(Read(NeedMenu(), "list")!, "Top")! == (int)Read(Read(NeedMenu(), "list")!, "LastTop")!).ToString(),
            "typing" => ((bool)AccessTools.Property(AccessTools.TypeByName("Junimotone.Menu.ItemsPage"), "Typing")!.GetValue(null)!).ToString(),
            "farming" => ((bool)AccessTools.Property(AccessTools.TypeByName("Junimotone.Farming.FarmPilot"), "ActiveHere")!.GetValue(null)!).ToString(),
            "walking" => ((bool)AccessTools.Property(AccessTools.TypeByName("Junimotone.Walking.WalkPilot"), "ActiveHere")!.GetValue(null)!).ToString(),
            "quests" => QuestActive.ToString(),
            "on" => OnWhat(),
            _ when pair[0].StartsWith("row ") => RowsOf(NeedMenu()).Any(row => (string)Read(row, "Label")! == pair[0][4..]).ToString(),
            _ => Setting(pair[0])?.ToString() ?? "null",
        };
        if (is_ != pair[1])
            menuWrong.Add($"{pair[0]} is {is_}, not {pair[1]}");
        menuMeasured++;
    }

    /// <summary>What the pointer is on: "page fishing", a row's label (with the spot, if it isn't the row's first), or "close".</summary>
    private static string OnWhat()
    {
        object? menu = OpenMenu;
        if (menu is null)
            return "no menu";
        var at = new Point(Game1.getMouseX(true), Game1.getMouseY(true));
        if (((IClickableMenu)menu).upperRightCloseButton?.bounds.Contains(at) == true)
            return "close";
        foreach (object tab in (IEnumerable)Read(menu, "tabs")!)
        {
            if (((Rectangle)Read(tab, "Item2")!).Contains(at))
                return "page " + (string)Read(((IList)Read(menu, "pages")!)[(int)Read(tab, "Item1")!]!, "Name")!;
        }
        foreach (object row in RowsOf(menu))
        {
            if (Ask(menu, "SlotOf", row) is not Rectangle slot || !slot.Contains(at))
                continue;
            int spot = SpotsOf(row).FindIndex(s => s.Contains(at.X - slot.X, at.Y - slot.Y));
            if (row.GetType().Name == "ButtonsRow" && spot >= 0)
                return ((IEnumerable<string>)Read(row, "Labels")!).ElementAt(spot);
            return (string)Read(row, "Label")! + (spot < 0 ? "#none" : spot == Math.Min((int)Read(row, "FirstSpot")!, SpotsOf(row).Count - 1) ? "" : $"#{spot}");
        }
        return "nothing";
    }

    /// <summary>
    /// With a controller, down every page from its first row to its last and up again: each thing there's to do
    /// has to be come to. One key every other tick, about as fast as the game sends them.
    /// </summary>
    private void WalkPages()
    {
        var pages = ((IEnumerable)Read(NeedMenu(), "pages")!).Cast<object>().Select(page => (string)Read(page, "Name")!);
        Next(pages.SelectMany(name => new[] { $"walkpage:{name}", "walkon:down 0", "walkon:up 0" }).ToArray());
    }

    private readonly HashSet<string> menuSeen = new();
    private readonly List<string> menuTrail = new();

    private void WalkOn(string arg)
    {
        object menu = NeedMenu();
        var game = (IClickableMenu)menu;
        string way = arg.Split(' ')[0];
        int count = int.Parse(arg.Split(' ')[1]);
        if (count == 0)
        {
            menuSeen.Clear();
            menuTrail.Clear();
        }
        string on = OnWhat();
        menuSeen.Add(on);
        menuTrail.Add($"{on}@{(int)Read(Read(menu, "list")!, "Top")!}");
        int top = (int)Read(Read(menu, "list")!, "Top")!;
        // (Along a line of buttons first, to those not been to yet.)
        object row = RowsOf(menu)[Math.Min((int)Read(menu, "focusRow")!, RowsOf(menu).Count - 1)];
        int along = 0;
        if (on != "close" && row.GetType().Name == "ButtonsRow")
        {
            List<Rectangle> spots = SpotsOf(row);
            List<string> labels = ((IEnumerable<string>)Read(row, "Labels")!).ToList();
            int at = (int)Read(menu, "focusSpot")!;
            bool New(int from, int step)
            {
                for (int i = from + step; i >= 0 && i < spots.Count && spots[i].Y == spots[from].Y; i += step)
                {
                    if (!menuSeen.Contains(labels[i]))
                        return true;
                }
                return false;
            }
            along = New(at, -1) ? -1 : New(at, 1) ? 1 : 0;
        }
        // The end is where the key changes nothing any more.
        string focus = $"{Read(menu, "zone")} row {Read(menu, "focusRow")} spot {Read(menu, "focusSpot")}";
        bool ended = along == 0 && count > 0 && menuWas == (on, top, focus);
        if (ended || count > 250)
        {
            string name = (string)Read(menu, "CurrentTabName")!;
            int wrong = menuWrong.Count;
            foreach (object each in RowsOf(menu).Where(each => SpotsOf(each).Count > 0))
            {
                foreach (string label in each.GetType().Name == "ButtonsRow" ? (IEnumerable<string>)Read(each, "Labels")! : new[] { (string)Read(each, "Label")! })
                {
                    menuMeasured++;
                    if (!menuSeen.Contains(label))
                        menuWrong.Add($"{name}: a controller going {way} never comes to \"{label}\"");
                }
            }
            menuMeasured++;
            if (menuWrong.Count > wrong)
                menuWrong.Add($"{name}, going {way}: {string.Join(" > ", menuTrail)}");
            if (!ended)
                menuWrong.Add($"{name}: a controller going {way} never gets to the end (on {on})");
            else if (way == "down" ? top != (int)Read(Read(menu, "list")!, "LastTop")! : top != 0 || (on != "close" && !(bool)Read(menu, "titleMode")!))
                menuWrong.Add($"{name}: a controller going {way} ends on {on}, with row {top} at the top ({focus}, pointer {Game1.getMousePosition(true)}, showing {string.Join(" ", ((IEnumerable<Rectangle>)Read(menu, "places")!).Select(place => $"{place.Y}+{place.Height}"))} in {Read(menu, "body")})");
            return;
        }
        menuWas = along == 0 ? (on, top, focus) : ("", -1, "");
        InputButton[] key = along < 0 ? Game1.options.moveLeftButton : along > 0 ? Game1.options.moveRightButton : way == "down" ? Game1.options.moveDownButton : Game1.options.moveUpButton;
        game.receiveKeyPress(Game1.options.getFirstKeyboardKeyFromInputButtonList(key));
        Next($"walkon:{way} {count + 1}");
        menuNext = Game1.ticks + 2;
    }

    /// <summary>
    /// Measure every page as it's laid out on this screen: nothing cut off, nothing outside its place, everything
    /// can be scrolled to, and every description fits where it's shown.
    /// </summary>
    private void Audit(string where)
    {
        object menu = NeedMenu();
        var game = (IClickableMenu)menu;
        void Wrong(string page, string text) => menuWrong.Add($"{where} {page}: {text}");
        var window = new Rectangle(game.xPositionOnScreen, game.yPositionOnScreen, game.width, game.height);
        var screen = new Rectangle(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height);
        if (!screen.Contains(window))
            Wrong("", $"the window {window} is outside the screen {screen}");
        var body = (Rectangle)Read(menu, "body")!;
        var about = (Rectangle)Read(menu, "about")!;
        var side = (Rectangle)Read(menu, "sideBar")!;
        bool names = (bool)Read(menu, "sideNames")!;
        int aboutWidth = (int)AccessTools.Property(MenuType, "AboutTextWidth")!.GetValue(null)!;
        menuSaid.Add($"{where}: screen {screen.Width}x{screen.Height}, window {window.Width}x{window.Height}, rows {body.Width}x{body.Height}, panel {about.Width}, names {names}");
        if (body.Intersects(about) || body.Intersects(side) || !window.Contains(body) || (about != Rectangle.Empty && !window.Contains(about)) || !window.Contains(side))
            Wrong("", $"the parts of the window overlap: {side} {body} {about} in {window}");

        foreach (object page in ((IEnumerable)Read(menu, "pages")!).Cast<object>().ToList())
        {
            string name = (string)Read(page, "Name")!;
            Ask(menu, "ShowTab", name);
            var tabs = ((IEnumerable)Read(menu, "tabs")!).Cast<object>().ToList();
            Rectangle mine = Rectangle.Empty;
            foreach (object tab in tabs)
            {
                var at = (Rectangle)Read(tab, "Item2")!;
                if (!side.Contains(at))
                    Wrong(name, $"a page's name is outside the list on the left: {at} in {side}");
                if ((int)Read(tab, "Item1")! == (int)Read(menu, "currentTab")!)
                    mine = at;
            }
            if (mine == Rectangle.Empty)
                Wrong(name, "the page that's open isn't in the list on the left");
            string label = (string)Read(page, "Label")!;
            if (names && Look<int>("Wide", label) > mine.Width - 60)
                Wrong(name, $"its name is cut off ({Look<int>("Wide", label)} in {mine.Width - 60})");
            if (StardewValley.BellsAndWhistles.SpriteText.getWidthOfString(label) > body.Width)
                Wrong(name, "its title is wider than the page");
            CheckText(label, (string)Read(page, "About")!, "the page's own text");

            object list = Read(menu, "list")!;
            List<object> rows = RowsOf(menu);
            for (int i = 0; i < rows.Count; i++)
            {
                object row = rows[i];
                string kind = row.GetType().Name, what = $"\"{Read(row, "Label")}\"";
                if (what.Length > 60)
                    what = what[..57] + "...\"";
                Ask(list, "Reveal", i);
                Ask(menu, "Place");
                menuMeasured++;
                if (Ask(menu, "SlotOf", row) is not Rectangle slot)
                {
                    Wrong(name, $"{what} can't be scrolled to");
                    continue;
                }
                if (!body.Contains(slot))
                    Wrong(name, $"{what} sticks out of the page: {slot} in {body}");
                // (A quest's name can be anyone's, and cut off, if what's said about the line has it in full.)
                string full = (string)Read(row, "NameInFull")!;
                if (full.Length > 0 && full != (string)Read(row, "Label")!)
                    Wrong(name, $"{what}: its name in full is \"{full}\"");
                if (full.Length == 0 && kind is not ("NoteRow" or "ButtonsRow" or "PeopleRow" or "ItemRow" or "SearchRow") && Look<int>("Wide", (string)Read(row, "Label")!) > (int)Read(row, "LabelRoom")!)
                    Wrong(name, $"{what} is cut off ({Look<int>("Wide", (string)Read(row, "Label")!)} in {Read(row, "LabelRoom")})");
                if (kind == "HelperRow" && Look<int>("Wide", (string)Read(row, "State")!) > (int)Read(row, "TextRoom")!)
                    Wrong(name, $"{what}: \"{Read(row, "State")}\" is cut off ({Look<int>("Wide", (string)Read(row, "State")!)} in {Read(row, "TextRoom")})");
                if (kind == "PeopleRow" && (string)Read(Read(row, "person")!, "Detail")! == "By schedule" && (string)Read(Read(row, "Lines")!, "Item2")! != "By schedule")
                    Wrong(name, $"{what}: \"By schedule\" is cut off");
                List<Rectangle> spots = SpotsOf(row);
                var whole = new Rectangle(0, 0, slot.Width, slot.Height);
                for (int n = 0; n < spots.Count; n++)
                {
                    if (!whole.Contains(spots[n]) || spots[n].Width < 30 || spots[n].Height < 30)
                        Wrong(name, $"{what}: its spot {n} is {spots[n]} in {whole}");
                    for (int other = 0; other < n; other++)
                    {
                        if (spots[n].Intersects(spots[other]))
                            Wrong(name, $"{what}: its spots {other} and {n} overlap");
                    }
                    if (kind == "ButtonsRow" && Look<int>("Wide", ((IEnumerable<string>)Read(row, "Labels")!).ElementAt(n)) > spots[n].Width - 16)
                        Wrong(name, $"the button \"{((IEnumerable<string>)Read(row, "Labels")!).ElementAt(n)}\" is cut off");
                    object said = Ask(row, "About", spots[n].Center)!;
                    CheckText((string)Read(said, "Item1")!, (full.Length > 0 && about == Rectangle.Empty ? full + "\n\n" : "") + (string)Read(said, "Item2")!, $"what's said about {(kind == "ButtonsRow" ? ((IEnumerable<string>)Read(row, "Labels")!).ElementAt(n) : what)}", kind is "PeopleRow" ? 250 : kind is "ItemRow" ? 108 : 0);
                }
                if (kind == "ChoiceRow")
                {
                    var choices = ((IEnumerable)Read(row, "choices")!).Cast<object>().Select(choice => (string)Read(choice, "Item2")!).ToList();
                    var parts = ((IEnumerable<Rectangle>)Read(row, "Parts")!).ToList();
                    bool beside = (bool)Read(row, "SideBySide")!;
                    for (int n = 0; n < choices.Count; n++)
                    {
                        if (Look<int>("Wide", choices[n]) > parts[beside ? n : 1].Width - 16)
                            Wrong(name, $"{what}: the choice \"{choices[n]}\" is cut off");
                    }
                }
            }

            void CheckText(string title, string text, string about_, int taken = 0)
            {
                if (text.Length == 0)
                {
                    // (An add-on's rows needn't say anything.)
                    if (!name.StartsWith("test"))
                        Wrong(name, $"{about_}: there's nothing said");
                    return;
                }
                if (about != Rectangle.Empty)
                {
                    int tall = Look<int>("ParagraphsHeight", text, aboutWidth), room = (int)Ask(menu, "AboutRoom", title)! - taken;
                    if (tall > room)
                        Wrong(name, $"{about_}: {tall} pixels of text in {room}");
                }
                else
                {
                    // (With the row at each place on the page it can be at: never over the row, always on the screen.)
                    for (int y = body.Y; y + 48 <= body.Bottom; y += 12)
                    {
                        var line = new Rectangle(body.X, y, body.Width, 48);
                        object?[] with = { text, line, null };
                        var at = (Rectangle)AccessTools.Method(MenuType, "PopUp")!.Invoke(null, with)!;
                        if (screen.Contains(at) && !at.Intersects(line))
                            continue;
                        Wrong(name, $"{about_}: popping up at {at} for a row at {line}, on a screen of {screen.Width}x{screen.Height}");
                        break;
                    }
                }
            }
        }
    }
}
