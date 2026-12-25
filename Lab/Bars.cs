using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Menus;

namespace JunimotoneLab;

/// <summary>
/// Where the mod's bars at the top of the screen come to lie, seen from outside: the first box each one draws, beside the
/// toolbar the game has drawn in the same frame. The game moves its toolbar to the top when the farmer is in the lower
/// part of the screen, which is where a map ends at its south side.
/// </summary>
internal static class Bars
{
    private sealed class Seen
    {
        public int Frames, ToolbarOnTop, Over, OffScreen;
        public string Worst = "";
    }

    private static readonly Dictionary<string, Seen> seen = new();
    private static Rectangle? toolbar;
    private static string drawing = "";

    public static void Apply(Harmony harmony)
    {
        foreach (string pilot in new[] { "Items.ErrandPilot", "Foraging.ForagePilot", "Walking.WalkPilot", "Homing.HomePilot", "Farming.FieldMarker", "Festivals.FestivalPilot" })
        {
            if (AccessTools.Method(AccessTools.TypeByName("Junimotone." + pilot), "DrawHud") is { } draw)
                harmony.Patch(draw, prefix: new HarmonyMethod(typeof(Bars), nameof(BeforeBar)), postfix: new HarmonyMethod(typeof(Bars), nameof(AfterBar)));
        }
        harmony.Patch(AccessTools.Method(typeof(Toolbar), nameof(Toolbar.draw), new[] { typeof(SpriteBatch) }), postfix: new HarmonyMethod(typeof(Bars), nameof(AfterToolbar)));
        harmony.Patch(AccessTools.Method(typeof(Game1), "drawHUD"), prefix: new HarmonyMethod(typeof(Bars), nameof(BeforeHud)));
        harmony.Patch(AccessTools.GetDeclaredMethods(typeof(IClickableMenu)).Where(method => method.Name == nameof(IClickableMenu.drawTextureBox)).OrderByDescending(method => method.GetParameters().Length).First(),
            prefix: new HarmonyMethod(typeof(Bars), nameof(BeforeBox)));
    }

    /// <summary>Bar by bar: in how many drawn frames it was there, in how many of them the toolbar was at the top, and in how many it lay over it. Counts afresh from here.</summary>
    public static Dictionary<string, object> Report()
    {
        var report = seen.ToDictionary(pair => pair.Key, pair => (object)new Dictionary<string, object>
        {
            ["frames"] = pair.Value.Frames, ["toolbarOnTop"] = pair.Value.ToolbarOnTop, ["over"] = pair.Value.Over, ["offScreen"] = pair.Value.OffScreen, ["worst"] = pair.Value.Worst,
        });
        seen.Clear();
        return report;
    }

    private static void BeforeHud() => toolbar = null;

    private static void AfterToolbar(Toolbar __instance)
    {
        // (It draws nothing while a menu is open. The numbers are the game's own: see Toolbar.draw.)
        if (Game1.activeClickableMenu is null)
            toolbar = new Rectangle(Game1.uiViewport.Width / 2 - 400, __instance.yPositionOnScreen - 104, 800, 96);
    }

    private static void BeforeBar(object __instance) => drawing = __instance.GetType().Name;

    private static void AfterBar() => drawing = "";

    private static void BeforeBox(int x, int y, int width, int height)
    {
        if (drawing.Length == 0)
            return;
        if (!seen.TryGetValue(drawing, out Seen? bar))
            seen[drawing] = bar = new Seen();
        drawing = "";   // (The first box is the bar. Those after it are its buttons.)
        var panel = new Rectangle(x, y, width, height);
        bar.Frames++;
        if (!new Rectangle(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height).Contains(panel))
            bar.OffScreen++;
        if (toolbar is not { } tools)
            return;
        if (tools.Y < Game1.uiViewport.Height / 2)
            bar.ToolbarOnTop++;
        if (!tools.Intersects(panel))
            return;
        bar.Over++;
        bar.Worst = $"bar {panel}, toolbar {tools}, screen {Game1.uiViewport.Width}x{Game1.uiViewport.Height}";
    }
}
