using HarmonyLib;
using StardewValley;
using StardewValley.Monsters;
using StardewValley.Tools;

namespace StardewAssist.Combat;

/// <summary>
/// Hooks into the game for blocking and aim help.
/// - Block: runs as the game is about to hurt you, so a block can start on the exact tick a monster touches
///   you (see <see cref="CombatAssist.OnAboutToBeHit"/>).
/// - Melee: runs just before a swing starts, to turn you toward the monster your swing can hit. This patches
///   <c>Farmer.performBeginUsingTool</c> (the handler behind <c>BeginUsingTool</c>) rather than
///   <c>BeginUsingTool</c> itself, because that one-line method can be inlined into callers, where patches don't reach.
/// - Slingshot: runs after the game works out the aim point from your mouse or stick, to aim at a monster.
/// </summary>
internal static class CombatPatches
{
    /// <summary>Apply the patches. Returns which ones couldn't be found (empty if all applied).</summary>
    public static string Apply(Harmony harmony)
    {
        string missing = "";

        var beginUsingTool = AccessTools.Method(typeof(Farmer), "performBeginUsingTool");
        if (beginUsingTool is null)
            missing += "Farmer.performBeginUsingTool ";
        else
            harmony.Patch(beginUsingTool, prefix: new HarmonyMethod(typeof(CombatPatches), nameof(BeforeBeginUsingTool)));

        var takeDamage = AccessTools.Method(typeof(Farmer), nameof(Farmer.takeDamage), new[] { typeof(int), typeof(bool), typeof(Monster) });
        if (takeDamage is null)
            missing += "Farmer.takeDamage ";
        else
            harmony.Patch(takeDamage, prefix: new HarmonyMethod(typeof(CombatPatches), nameof(BeforeTakeDamage)));

        var updateAimPos = AccessTools.Method(typeof(Slingshot), "updateAimPos");
        if (updateAimPos is null)
            missing += "Slingshot.updateAimPos ";
        else
            harmony.Patch(updateAimPos, postfix: new HarmonyMethod(typeof(CombatPatches), nameof(AfterUpdateAimPos)));

        return missing.Trim();
    }

    private static void BeforeBeginUsingTool(Farmer __instance) => CombatAssist.Instance?.OnBeginUsingTool(__instance);

    private static void BeforeTakeDamage(Farmer __instance, bool overrideParry, Monster damager) => CombatAssist.Instance?.OnAboutToBeHit(__instance, overrideParry, damager);

    private static void AfterUpdateAimPos(Slingshot __instance) => CombatAssist.Instance?.OnSlingshotAimUpdated(__instance);
}
