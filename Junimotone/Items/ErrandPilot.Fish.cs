using System;
using Junimotone.Core;
using Junimotone.Fishing;
using Junimotone.Mining;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Tools;

namespace Junimotone.Items;

/// <summary>
/// The part of an errand that fishes: at the water the rod comes out, the first cast is made toward where
/// the fish bites, and the fishing help does the rest (every part of it is on for this, whatever the Fishing
/// tab says) until there's enough, or the fish stops biting.
/// </summary>
internal sealed partial class ErrandPilot
{
    /// <summary>How often to look at whether the fish still bites (ticks).</summary>
    private const int BiteCheck = 60;

    /// <summary>No fishing past this, however late the fish bites: the bed is a walk away.</summary>
    private const int LastCast = 2400;

    /// <summary>How long to wait after a cast that didn't come to anything (ticks).</summary>
    private const int CastAgain = 60;

    private void ResetFishing(Run run)
    {
        run.Casting = false;
        run.NoBite = "";
        run.BiteChecked = 0;
    }

    /// <summary>Hand the rod back: the fishing help goes by the player's own settings again, and an empty line comes in.</summary>
    private void StopFishing(Run run)
    {
        if (!run.Casting)
            return;
        run.Casting = false;
        // (A line that's still in the air can only be brought in once it's down: Update sees to that.)
        run.LineOut = StardewModdingAPI.Context.IsWorldReady && FishingLoop.WindUp();
        FishingLoop.Stop();
        ModConfig.ErrandFishing = false;
        RodAssist.Only = null;
    }

    private void GoFishing(Run run, Source source, Farmer player)
    {
        run.Attempts = 0;
        run.NoBite = "";
        run.BiteChecked = 0;
        WalkTo(run, source.Place, source.Stand, onTile: true, straight: false);
    }

    /// <summary>With the rod out. Returns whether the fishing has the farmer; otherwise the rest of the tick goes on as anywhere.</summary>
    private bool StepFishing(Run run, Farmer player, IClickableMenu? menu, int tick)
    {
        if (!run.Casting)
            return false;
        Source source = run.Source!;
        // The minigame and the treasure are the fishing help's.
        if (menu is BobberBar)
            return true;
        if (menu is ItemGrabMenu { context: FishingRod })
        {
            // (A catch there's no room for: what goes to make room is the player's to say.)
            if (!FishingLoop.Active && FishingLoop.LastEnd == LoopEnd.PackFull)
                Finish(run, $"Errand stopped: there's no room in the backpack{SoFar(run, player)}", ErrandEnd.Short);
            return true;
        }
        if (menu is not null)
        {
            run.Interrupted = true;
            return false;
        }
        // (Esc: see Step.)
        if (!run.Input.Installed)
        {
            Finish(run, "Errand stopped", ErrandEnd.ByPlayer);
            return true;
        }
        if (player.health < run.Health)
        {
            Finish(run, "Errand stopped: you were hurt", ErrandEnd.Interrupted);
            return true;
        }

        bool enough = run.Want.Missing(player) == 0 || !run.Want.Stands();
        if (!enough && run.NoBite.Length == 0 && tick - run.BiteChecked >= BiteCheck)
        {
            run.BiteChecked = tick;
            run.NoBite = Game1.timeOfDay >= LastCast ? "it's too late to go on fishing" : Waters.StillBites(source, player) ? "" : "it has stopped biting";
        }
        if (enough || run.NoBite.Length > 0)
        {
            // What's on the hook is landed first.
            if (FishingLoop.WindUp())
                return true;
            StopFishing(run);
            if (enough)
                run.Phase = Phase.Choose;
            else
                Fail(run, run.NoBite);
            return true;
        }

        if (FishingLoop.Active)
        {
            // (With the line out the movement keys don't move the farmer.)
            if (player.UsingTool)
                run.Input.PlayerSteering = false;
            return true;
        }
        LoopEnd end = FishingLoop.LastEnd;
        switch (end)
        {
            case LoopEnd.Tired:
                StopFishing(run);
                Fail(run, "you're too tired to fish");
                return true;

            case LoopEnd.PackFull:
                Finish(run, $"Errand stopped: there's no room in the backpack{SoFar(run, player)}", ErrandEnd.Short);
                return true;

            // The player moved, or the game had something to say: on with it after that. Anything else was the player's own hand on the rod.
            case LoopEnd.TakenOver when !run.Input.PlayerSteering && !run.Interrupted && tick >= run.YieldUntil && ReferenceEquals(Game1.currentLocation, source.Place) && player.TilePoint == source.Stand:
                Finish(run, "Errand stopped", ErrandEnd.ByPlayer);
                return true;
        }
        // (Whatever ended it, the rod has to be free before anything else.)
        return FishingLoop.WindUp();
    }

    /// <summary>At the water with nothing in the way: the rod in hand, and the first cast.</summary>
    private void AtTheWater(Run run, GameLocation place, Farmer player, int tick)
    {
        Source source = run.Source!;
        if (!ReferenceEquals(place, source.Place) || player.TilePoint != source.Stand)
        {
            StopFishing(run);
            run.Phase = Phase.Choose;
            return;
        }
        if (tick < run.NextClick || FishingLoop.Eating || !MineActions.CanAct(player))
            return;
        if (Waters.Rod(player, source) is not FishingRod rod)
        {
            StopFishing(run);
            Fail(run, "you need a fishing rod");
            return;
        }
        if (!MineActions.Hold(player, rod, ref run.RowsTurned))
            return;
        if (FishingLoop.EatFirst(player, rod))
            return;
        if (player.Stamina <= FishingLoop.CastCost(rod, player) + 1f)
        {
            StopFishing(run);
            Fail(run, "you're too tired to fish");
            return;
        }
        run.Casting = true;
        run.Interrupted = false;
        run.NextClick = tick + CastAgain;
        ModConfig.ErrandFishing = true;
        RodAssist.Only = (tile, depth) => Waters.BitesIn(source, tile, depth, player);
        if (!RodAssist.ReachesWater(player) || ++run.Attempts > Tries)
        {
            StopFishing(run);
            Fail(run, "the water is out of reach");
            return;
        }
        FishingLoop.LastEnd = LoopEnd.None;
        player.BeginUsingTool();
        if (rod.isTimingCast)
            run.Attempts = 0;
        Log?.Invoke($"casts from {player.TilePoint} toward {source.Tile}{(rod.isTimingCast ? "" : ": the game didn't start one")}");
    }
}
