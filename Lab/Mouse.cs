using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using StardewValley;

namespace JunimotoneLab;

/// <summary>
/// A real mouse and keyboard for the lab. The lab's display is a virtual one, and <c>xdotool</c> can move
/// its pointer and press its buttons and keys, so the game gets genuine input through every layer a
/// player's goes through (the window system, the game's own reading of it, SMAPI). Calling the mod's
/// handlers directly, which is all the lab did before, can't show a fault in how a held button is read:
/// 1.11.0's field marking passed that way and didn't work for anyone.
/// <para>A scenario's <c>Mouse</c> steps, in tiles counted from the plot's top-left one:</para>
/// <list type="bullet">
/// <item><c>drag:x1,y1,x2,y2</c> press the left button on one tile, move, let go on another;</item>
/// <item><c>click:x,y</c> and <c>rclick:x,y</c> a left or right click on a tile;</item>
/// <item><c>ctrl:x1,y1,x2,y2</c> hold Control on one tile, move, let go on another (no mouse button);</item>
/// <item><c>button:Label</c> click the button with that label on the marking bar;</item>
/// <item><c>ask:Label</c> click a line or a button on the mod's question about the chests;</item>
/// <item><c>key:Name</c> press a key (xdotool's names: <c>F10</c>, <c>Escape</c>); <c>wait:N</c> let N ticks pass;</item>
/// <item><c>down:x,y</c> and <c>up:x,y</c> the two halves of a drag; <c>hover:x,y</c> or <c>hover:Label</c> the pointer over a tile or a button;</item>
/// <item><c>shot:name</c> a picture of the screen, into the lab's <c>shots</c> folder (needs ImageMagick's <c>import</c>).</item>
/// </list>
/// The game runs at its real speed while the steps are made, and every frame is drawn.
/// </summary>
internal sealed partial class LabEntry
{
    /// <summary>Ticks between one step and the next: time for the input to arrive and be acted on.</summary>
    private const int MouseGap = 12;

    private readonly Queue<string> mouseQueue = new();
    private readonly List<string> mouseSeen = new();
    private bool mouseOn;
    private int mouseNextTick, mouseSavedSpeed, mouseSavedDraw;
    private string mouseLast = "";

    /// <summary>Queue a scenario's steps, and slow the game to real time for them.</summary>
    private void BeginMouse(IEnumerable<string> steps)
    {
        mouseQueue.Clear();
        mouseSeen.Clear();
        mouseQueue.Enqueue("focus");
        foreach (string step in steps)
        {
            string[] parts = step.Split(':', 2);
            string[] n = parts.Length > 1 ? parts[1].Split(',') : Array.Empty<string>();
            switch (parts[0])
            {
                case "drag":
                    mouseQueue.Enqueue($"move {n[0]} {n[1]}");
                    mouseQueue.Enqueue("mousedown 1");
                    mouseQueue.Enqueue($"move {Mid(n[0], n[2])} {Mid(n[1], n[3])}");
                    mouseQueue.Enqueue($"move {n[2]} {n[3]}");
                    mouseQueue.Enqueue("mouseup 1");
                    break;
                case "click":
                case "rclick":
                    string which = parts[0] == "click" ? "1" : "3";
                    mouseQueue.Enqueue($"move {n[0]} {n[1]}");
                    mouseQueue.Enqueue($"mousedown {which}");
                    mouseQueue.Enqueue($"mouseup {which}");
                    break;
                case "ctrl":
                    mouseQueue.Enqueue($"move {n[0]} {n[1]}");
                    mouseQueue.Enqueue("keydown Control_L");
                    mouseQueue.Enqueue($"move {Mid(n[0], n[2])} {Mid(n[1], n[3])}");
                    mouseQueue.Enqueue($"move {n[2]} {n[3]}");
                    mouseQueue.Enqueue("keyup Control_L");
                    break;
                case "button":
                    mouseQueue.Enqueue($"ui {parts[1]}");
                    mouseQueue.Enqueue("mousedown 1");
                    mouseQueue.Enqueue("mouseup 1");
                    break;
                case "ask":
                    mouseQueue.Enqueue($"ask {parts[1]}");
                    mouseQueue.Enqueue("mousedown 1");
                    mouseQueue.Enqueue("mouseup 1");
                    break;
                case "key":
                    // Down, then up a moment later: the game looks at the keyboard once a frame, and would never see a key that went down and up between two looks.
                    mouseQueue.Enqueue($"keydown {parts[1]}");
                    mouseQueue.Enqueue($"keyup {parts[1]}");
                    break;
                case "wait":
                    mouseQueue.Enqueue($"wait {parts[1]}");
                    break;
                case "hover":
                    // The pointer over a button on the bar, or over a tile, with nothing pressed.
                    mouseQueue.Enqueue(n.Length == 2 && float.TryParse(n[0], NumberStyles.Float, CultureInfo.InvariantCulture, out _) ? $"move {n[0]} {n[1]}" : $"ui {parts[1]}");
                    break;
                case "down":
                    mouseQueue.Enqueue($"move {n[0]} {n[1]}");
                    mouseQueue.Enqueue("mousedown 1");
                    break;
                case "up":
                    mouseQueue.Enqueue($"move {n[0]} {n[1]}");
                    mouseQueue.Enqueue("mouseup 1");
                    break;
                case "south":
                    mouseQueue.Enqueue("south");
                    break;
                case "shot":
                    mouseQueue.Enqueue($"shot {parts[1]}");
                    break;
                default:
                    throw new InvalidOperationException($"The lab doesn't know the mouse step '{step}'");
            }
        }
        mouseSavedSpeed = speed;
        mouseSavedDraw = drawEvery;
        speed = 1;
        drawEvery = 1;
        mouseOn = true;
        mouseLast = "";
        mouseNextTick = Game1.ticks + 30;

        static string Mid(string a, string b) =>
            ((float.Parse(a, CultureInfo.InvariantCulture) + float.Parse(b, CultureInfo.InvariantCulture)) / 2f).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Make the next step when it's due. Returns false once every step has been made and has had time to land.</summary>
    private bool StepMouse()
    {
        if (!mouseOn)
            return false;
        if (Game1.ticks < mouseNextTick)
            return true;
        if (mouseLast.Length > 0)
            NoteMouse();
        if (mouseQueue.Count == 0)
        {
            speed = mouseSavedSpeed;
            drawEvery = mouseSavedDraw;
            mouseOn = false;
            return false;
        }

        string step = mouseQueue.Dequeue();
        mouseLast = step;
        mouseNextTick = Game1.ticks + MouseGap;
        string[] parts = step.Split(' ', 2);
        Rectangle window = Game1.game1.Window.ClientBounds;
        switch (parts[0])
        {
            case "focus":
                FocusWindow();
                mouseNextTick = Game1.ticks + 40;
                break;

            case "move":
                string[] at = parts[1].Split(' ');
                float tileX = farmOrigin.X + float.Parse(at[0], CultureInfo.InvariantCulture), tileY = farmOrigin.Y + float.Parse(at[1], CultureInfo.InvariantCulture);
                float zoom = Game1.options.zoomLevel;
                int x = window.X + (int)((tileX * 64f + 32f - Game1.viewport.X) * zoom), y = window.Y + (int)((tileY * 64f + 32f - Game1.viewport.Y) * zoom);
                MoveTo(x, y);
                break;

            case "ui":
                object marker = AccessTools.Property(AccessTools.TypeByName("Junimotone.Farming.FieldMarker"), "Instance")!.GetValue(null)!;
                var centre = (Point?)AccessTools.Method(marker.GetType(), "ButtonCentre")?.Invoke(marker, new object[] { parts[1] });
                if (centre is not Point ui)
                {
                    mouseSeen.Add($"no button '{parts[1]}' on the bar");
                    break;
                }
                float scale = Game1.options.uiScale;
                MoveTo(window.X + (int)(ui.X * scale), window.Y + (int)(ui.Y * scale));
                break;

            case "ask":
                if (IsAsk(Game1.activeClickableMenu) && AskPoint(Game1.activeClickableMenu, parts[1]) is Point spot)
                    MoveToUi(spot.X, spot.Y);
                else
                    mouseSeen.Add($"no '{parts[1]}' to click: the menu is {Game1.activeClickableMenu?.GetType().Name ?? "none"}");
                break;

            case "wait":
                mouseNextTick = Game1.ticks + int.Parse(parts[1]);
                break;

            case "south":
                // The farmer down by the farm's south edge, where the screen stops following and the game puts its toolbar at the top.
                Game1.player.Position = new Vector2(41 * 64f, 62 * 64f);
                mouseNextTick = Game1.ticks + 60;
                break;

            case "shot":
                // A picture of the lab's screen as it is now, for a person to look at.
                TakePicture(parts[1]);
                break;

            default:
                Tool(step);
                break;
        }
        return true;
    }

    /// <summary>Write down what the game makes of the last step: the real mouse, and where SMAPI says the pointer is.</summary>
    private void NoteMouse()
    {
        MouseState real = Mouse.GetState();
        Vector2 tile = Helper.Input.GetCursorPosition().Tile;
        object marker = AccessTools.Property(AccessTools.TypeByName("Junimotone.Farming.FieldMarker"), "Instance")!.GetValue(null)!;
        int fields = ((System.Collections.ICollection)AccessTools.Property(marker.GetType(), "Here")!.GetValue(marker)!).Count;
        bool marking = (bool)AccessTools.Property(marker.GetType(), "Marking")!.GetValue(marker)!;
        mouseSeen.Add($"after '{mouseLast}': window active {Game1.game1.IsActive}, left {(real.LeftButton == ButtonState.Pressed ? "down" : "up")} at {real.X},{real.Y}, "
            + $"pointer on tile {(int)tile.X - farmOrigin.X},{(int)tile.Y - farmOrigin.Y}, marking {marking}, fields {fields}");
    }

    /// <summary>
    /// Move the pointer the way a hand moves a mouse: by so much, from where it is. (Putting it somewhere
    /// outright is a "warp", which the window system reports differently, and not at all to a window that
    /// has the pointer held by a pressed button.)
    /// </summary>
    private void MoveTo(int x, int y)
    {
        if (scenario.Warp)
        {
            Tool($"mousemove {x} {y}");
            return;
        }
        for (int attempt = 0; attempt < 3; attempt++)
        {
            (int nowX, int nowY) = Where();
            if (nowX == x && nowY == y)
                return;
            Tool($"mousemove_relative -- {x - nowX} {y - nowY}");
        }
    }

    private (int X, int Y) Where()
    {
        int x = 0, y = 0;
        foreach (string line in Tool("getmouselocation --shell").Split('\n'))
        {
            if (line.StartsWith("X="))
                x = int.Parse(line.Substring(2).Trim());
            else if (line.StartsWith("Y="))
                y = int.Parse(line.Substring(2).Trim());
        }
        return (x, y);
    }

    /// <summary>With no window manager on the virtual display, nothing gives the game's window the keyboard: do it by hand.</summary>
    private void FocusWindow()
    {
        Rectangle window = Game1.game1.Window.ClientBounds;
        Tool($"mousemove {window.X + window.Width / 2} {window.Y + window.Height / 2}");
        string where = Tool("getmouselocation --shell");
        string? id = where.Split('\n').FirstOrDefault(line => line.StartsWith("WINDOW="))?.Substring(7).Trim();
        if (!string.IsNullOrEmpty(id))
            Tool($"windowfocus {id}");
    }

    /// <summary>Move the real pointer to a point given in the pixels menus and the HUD are drawn in.</summary>
    private void MoveToUi(int x, int y)
    {
        Rectangle window = Game1.game1.Window.ClientBounds;
        float scale = Game1.options.uiScale;
        MoveTo(window.X + (int)(x * scale), window.Y + (int)(y * scale));
    }

    private void TakePicture(string name)
    {
        try
        {
            string folder = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(plan.Out) ?? ".", "..", "shots");
            System.IO.Directory.CreateDirectory(folder);
            var info = new ProcessStartInfo("import", $"-window root \"{System.IO.Path.Combine(folder, name + ".png")}\"") { RedirectStandardError = true, UseShellExecute = false };
            using Process process = Process.Start(info)!;
            string error = process.StandardError.ReadToEnd();
            process.WaitForExit(5000);
            if (error.Trim().Length > 0)
                mouseSeen.Add($"picture {name}: {error.Trim()}");
        }
        catch (Exception ex)
        {
            mouseSeen.Add($"picture {name}: {ex.Message}");
        }
    }

    private string Tool(string arguments)
    {
        try
        {
            var info = new ProcessStartInfo("xdotool", arguments) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            using Process process = Process.Start(info)!;
            string output = process.StandardOutput.ReadToEnd();
            string error = process.StandardError.ReadToEnd();
            process.WaitForExit(3000);
            if (error.Trim().Length > 0)
                mouseSeen.Add($"xdotool {arguments}: {error.Trim()}");
            return output;
        }
        catch (Exception ex)
        {
            mouseSeen.Add($"xdotool {arguments}: {ex.Message}");
            return "";
        }
    }
}
