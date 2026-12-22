using System.Reflection;
using HarmonyLib;
using Junimotone.Mining;
using Microsoft.Xna.Framework;
using StardewValley;

namespace Junimotone.Farming;

/// <summary>
/// The action button on a chest the player has placed. Nearly everything the action button does goes by
/// being called; one of those chests also looks whether the button is really down
/// (<c>Game1.didPlayerJustRightClick</c>) before it opens. So for the length of the mod's own press, and at
/// no other time, the answer to that question is yes. Everything after it (the lid, the lock that keeps two
/// players out of one chest, the chest's own menu) is the game's.
/// </summary>
internal static class ActionPress
{
    private static bool pressing;

    /// <summary>Whether the game has the question to answer.</summary>
    public static bool Available { get; private set; }

    /// <summary>Hook the question. False if this version of the game doesn't have it.</summary>
    public static bool Apply(Harmony harmony)
    {
        MethodInfo? asked = AccessTools.Method(typeof(Game1), nameof(Game1.didPlayerJustRightClick));
        if (asked is null || asked.ReturnType != typeof(bool))
            return false;
        harmony.Patch(asked, postfix: new HarmonyMethod(typeof(ActionPress), nameof(Answer)));
        Available = true;
        return true;
    }

    /// <summary>Press the action button on a tile next to the player.</summary>
    public static bool Press(Farmer player, Point tile)
    {
        pressing = true;
        try
        {
            return MineActions.Check(player, tile);
        }
        finally
        {
            pressing = false;
        }
    }

    private static void Answer(ref bool __result)
    {
        if (pressing)
            __result = true;
    }
}
