using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Microsoft.Xna.Framework;
using StardewAssist.Core;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;

namespace StardewAssist.Fishing;

/// <summary>
/// Hooks the one spot in <see cref="BobberBar.update"/> where the game reads the reel button:
/// <c>buttonPressed = (mouse held || use-tool key held || gamepad A/X held);</c>
/// The patched code passes that value through <see cref="DecideButton"/> before storing it, so the
/// controller can hold or release the button. Everything else (bar physics, sounds, catch rules, rewards)
/// is the game's own code, unchanged.
/// </summary>
internal static class ReelPatch
{
    /// <summary>One tuning per treasure mode (index = <see cref="TreasureMode"/>).</summary>
    private static readonly ReelTuning[] Tunings =
    {
        new() { Treasure = TreasureMode.Off },
        new() { Treasure = TreasureMode.KeepPerfect },
        new() { Treasure = TreasureMode.Always },
    };

    private static IMonitor monitor = null!;
    private static Func<ModConfig> getConfig = null!;
    private static int hooksInserted;
    private static bool loggedError;

    /// <summary>Apply the patch. Returns false (leaving the game's code unchanged) if the game's code isn't as expected.</summary>
    public static bool Apply(Harmony harmony, IMonitor monitor, Func<ModConfig> getConfig)
    {
        ReelPatch.monitor = monitor;
        ReelPatch.getConfig = getConfig;
        harmony.Patch(
            original: AccessTools.Method(typeof(BobberBar), nameof(BobberBar.update)),
            transpiler: new HarmonyMethod(typeof(ReelPatch), nameof(Transpile))
        );
        return hooksInserted == 1;
    }

    private static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions)
    {
        FieldInfo buttonPressed = AccessTools.Field(typeof(BobberBar), nameof(BobberBar.buttonPressed));
        MethodInfo hook = AccessTools.Method(typeof(ReelPatch), nameof(DecideButton));

        List<CodeInstruction> code = instructions.ToList();
        if (code.Count(i => i.StoresField(buttonPressed)) != 1)
            return code; // the game changed; leave it alone (Apply reports the failure)

        var patched = new List<CodeInstruction>(code.Count + 2);
        foreach (CodeInstruction instruction in code)
        {
            if (instruction.StoresField(buttonPressed))
            {
                // Stack here: [this, pressed]. Add [this], call DecideButton(pressed, this) -> [this, decided].
                // The store is a jump target (the || chain lands on it), so move its labels to our first
                // instruction, or some paths would skip the hook.
                var loadThis = new CodeInstruction(OpCodes.Ldarg_0);
                instruction.MoveLabelsTo(loadThis);
                patched.Add(loadThis);
                patched.Add(new CodeInstruction(OpCodes.Call, hook));
                hooksInserted++;
            }
            patched.Add(instruction);
        }
        return patched;
    }

    /// <summary>Called by the patched game code each minigame frame with whether the player is holding the button.</summary>
    public static bool DecideButton(bool playerPressed, BobberBar bar)
    {
        ModConfig config = getConfig();
        if (!config.ReelsForYou)
            return playerPressed;

        try
        {
            int mode = (int)config.TreasureInUse;
            ReelTuning tuning = mode >= 0 && mode < Tunings.Length ? Tunings[mode] : Tunings[0];
            return ReelController.ShouldHold(Snapshot(bar), tuning);
        }
        catch (Exception ex)
        {
            if (!loggedError)
            {
                loggedError = true;
                monitor.Log($"The reel controller failed, so you have control of this catch.\n{ex}", LogLevel.Error);
            }
            return playerPressed;
        }
    }

    private static ReelState Snapshot(BobberBar bar)
    {
        int barbed = 0, lead = 0, trap = 0;
        bool treasureHunter = false;
        if (bar.bobbers != null)
        {
            foreach (string id in bar.bobbers)
            {
                switch (id)
                {
                    case "(O)691": barbed++; break;
                    case "(O)692": lead++; break;
                    case "(O)693": treasureHunter = true; break;
                    case "(O)694": trap++; break;
                }
            }
        }

        return new ReelState
        {
            FishPos = bar.bobberPosition,
            FishSpeed = bar.bobberSpeed,
            FishTarget = bar.bobberTargetPosition,
            FishSinkAccel = bar.floaterSinkerAcceleration,
            Difficulty = bar.difficulty,
            MotionType = bar.motionType,
            BarPos = bar.bobberBarPos,
            BarSpeed = bar.bobberBarSpeed,
            BarHeight = bar.bobberBarHeight,
            FishInBar = bar.bobberInBar,
            BarbedHooks = barbed,
            LeadBobbers = lead,
            TreasureVisible = bar.treasure && !bar.treasureCaught && bar.treasureAppearTimer <= 0f && bar.treasureScale > 0f,
            TreasurePos = bar.treasurePosition,
            StillPerfect = bar.perfect,
            Progress = bar.distanceFromCatching,
            ProgressLoss = ProgressLoss(bar, trap),
            TreasureLevel = bar.treasureCatchLevel,
            TreasureHunter = treasureHunter,
            FishShake = bar.fishShake != Vector2.Zero,
            ChallengeFishes = bar.challengeBaitFishes,
        };
    }

    /// <summary>How much the catch meter drops per frame with the fish out of the bar (same rules as <see cref="BobberBar.update"/>).</summary>
    private static float ProgressLoss(BobberBar bar, int trapBobbers)
    {
        // Before your first catch the meter never drops.
        if (Game1.player.fishCaught is not { Length: > 0 } && Game1.currentMinigame is null)
            return 0f;
        float loss;
        if (trapBobbers > 0)
        {
            loss = 0.003f;
            float step = 0.001f;
            for (int i = 0; i < trapBobbers; i++)
            {
                loss -= step;
                step /= 2f;
            }
            loss = Math.Max(0.001f, loss);
        }
        else
            loss = bar.beginnersRod ? 0.002f : 0.003f;
        return loss * bar.distanceFromCatchPenaltyModifier;
    }
}
