using System;
using Junimotone.Core;
using Junimotone.Farming;
using Junimotone.Mining;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Menus;

namespace Junimotone.Items;

/// <summary>
/// The part of an errand that goes down the mines: to the elevator, down to the last stop above the floors
/// that have the thing, and from there it's <see cref="MinePilot"/>'s descent, with an order to work to.
/// </summary>
internal sealed partial class ErrandPilot
{
    /// <summary>How long after pressing the elevator, or the ladder, to press it again (ticks).</summary>
    private const int EntranceAgain = 90;

    private enum Dig
    {
        None,

        /// <summary>At the way in, or just come out of the elevator.</summary>
        Entrance,

        /// <summary>The descent is on.</summary>
        Down,

        /// <summary>On the way out: whatever's next isn't down here.</summary>
        Out,
    }

    private void ResetMine(Run run)
    {
        run.Dig = Dig.None;
        run.WentDown = false;
    }

    private void StopMine(Run run)
    {
        if (run.Dig is Dig.Down or Dig.Out && MinePilot.ActiveHere)
            MinePilot.Instance!.Stop("");
        run.Dig = Dig.None;
    }

    private void GoMining(Run run, Source source, Farmer player)
    {
        run.Dig = Dig.Entrance;
        run.Attempts = 0;
        run.NextClick = 0;
        // (On a floor that's right for it already: LeaveMineFirst has seen to the others.)
        if (Game1.currentLocation is MineShaft)
            run.Phase = Phase.Mine;
        else
            WalkTo(run, source.Place, source.Tile, onTile: false, straight: true);
    }

    /// <summary>While the descent has the farmer, or the elevator is asking for a floor. Returns whether that's so; otherwise the rest of the tick goes on as anywhere.</summary>
    private bool StepMine(Run run, Farmer player, IClickableMenu? menu, int tick)
    {
        switch (run.Dig)
        {
            case Dig.Down or Dig.Out when MinePilot.ActiveHere:
                return true;

            case Dig.Down:
                DescentOver(run, player);
                return true;

            case Dig.Out:
                ComeOut(run, player);
                return true;

            default:
                if (menu is not MineElevatorMenu elevator)
                {
                    run.Opened = false;
                    return false;
                }
                PickFloor(run, elevator, tick);
                return true;
        }
    }

    private void PickFloor(Run run, MineElevatorMenu elevator, int tick)
    {
        if (!run.Opened)
        {
            run.Opened = true;
            run.NextClick = tick + LookTicks;
            return;
        }
        if (tick < run.NextClick)
            return;
        run.Opened = false;
        run.NextClick = tick + EntranceAgain;
        string stop = MineGoods.Elevator(run.Source!.Good!, MineShaft.lowestLevelReached, run.Source.OnFoot).ToString();
        if (elevator.elevators.Find(button => button.name == stop) is not ClickableComponent button)
        {
            elevator.exitThisMenu();
            Fail(run, $"the elevator doesn't stop at floor {stop}");
            return;
        }
        Point at = button.bounds.Center;
        run.GameWorked = true;
        elevator.receiveLeftClick(at.X, at.Y);
        run.Tally.Clicks++;
        Log?.Invoke($"elevator: floor {stop}");
    }

    /// <summary>In front of the elevator or the ladder; or down on the first floor, and about to begin.</summary>
    private void AtTheMine(Run run, GameLocation place, Farmer player, int tick)
    {
        Source source = run.Source!;
        if (place is MineShaft)
        {
            if (!MineActions.CanAct(player))
                return;
            Want want = run.Want;
            run.Input.Remove();
            var order = new MineOrder
            {
                Item = source.Mined,
                Sample = source.Mined.Length > 0 ? WantList.Sample(source.Mined) : null,
                Prey = want.Prey,
                JustDown = want.JustDown,
                Good = source.Good!,
                Enough = () => want.Missing(Game1.player) == 0 || !want.Stands(),
            };
            if (MinePilot.Instance?.Start(order) == true)
                run.Dig = Dig.Down;
            else
                Finish(run, "Errand stopped: can't go down the mine right now", ErrandEnd.Interrupted);
            return;
        }
        if (!ReferenceEquals(place, source.Place))
        {
            run.Phase = Phase.Choose;
            return;
        }
        if (tick < run.NextClick || !MineActions.CanAct(player) || !MineActions.FreeHand(player, ref run.RowsTurned))
            return;
        if (++run.Attempts > Tries)
        {
            Fail(run, "the way down the mine doesn't open");
            return;
        }
        run.NextClick = tick + EntranceAgain;
        run.WentDown = true;
        run.GameWorked = true;
        ActionPress.Press(player, source.Tile);
    }

    /// <summary>The descent has ended: with enough, or for one of its own reasons.</summary>
    private void DescentOver(Run run, Farmer player)
    {
        MinePilot.Tally descent = MinePilot.Instance!.Report;
        run.Dig = Dig.None;
        run.Health = player.health;
        if (descent.ByPlayer)
        {
            Finish(run, "Errand stopped", ErrandEnd.ByPlayer);
            return;
        }
        if (!run.Input.Install())
        {
            Finish(run, "Errand stopped", ErrandEnd.Interrupted);
            return;
        }
        run.Input.PlayerSteering = false;
        int missing = run.Want.Missing(player);
        bool some = missing < run.MissingBefore;
        MineGood good = run.Source!.Good!;
        if (descent.Enough || missing == 0)
            run.Phase = Phase.Choose;
        else if (descent.Left == LeaveReason.PackFull)
            Finish(run, $"Errand stopped: there's no room in the backpack for {run.Want.Title}{SoFar(run, player)}", ErrandEnd.Short);
        else if (some && (descent.Arrived || descent.Left == LeaveReason.NoWayDown))
            run.Phase = Phase.Choose;   // (Through all its floors, and more is needed: they're new ones the next time down.)
        else if (descent.Arrived)
            Fail(run, $"floors {good.From} to {good.To} of the mines had none today");
        else if (descent.Left != LeaveReason.None)
            Fail(run, MinePilot.Reason(descent.Left));
        else
            Finish(run, descent.Ended.Replace("Mine descent stopped", "Errand stopped"), ErrandEnd.Interrupted);
    }

    /// <summary>
    /// If the farmer is down the mines and what's next isn't, have them climb out first. Returns whether that
    /// has begun (or can't be done, and the errand is over).
    /// </summary>
    private bool LeaveMineFirst(Run run, Source? source)
    {
        if (Game1.currentLocation is not MineShaft mine || (source is { Kind: SourceKind.Mine, Good: MineGood good } && Finder.Suits(mine, good)))
            return false;
        run.Input.Remove();
        if (MinePilot.Instance?.Leave(LeaveReason.Errand) == true)
        {
            run.Phase = Phase.Mine;
            run.Dig = Dig.Out;
        }
        else
            Finish(run, "Errand stopped: there's no way up from here", ErrandEnd.Interrupted);
        return true;
    }

    private void ComeOut(Run run, Farmer player)
    {
        MinePilot.Tally climb = MinePilot.Instance!.Report;
        run.Dig = Dig.None;
        run.Health = player.health;
        if (climb.ByPlayer)
            Finish(run, "Errand stopped", ErrandEnd.ByPlayer);
        else if (Game1.currentLocation is MineShaft || !run.Input.Install())
            Finish(run, climb.Ended.Replace("Mine descent stopped", "Errand stopped"), ErrandEnd.Interrupted);
        else
        {
            run.Input.PlayerSteering = false;
            run.Finder = null;
            run.Source = null;
            run.Phase = Phase.Choose;
        }
    }
}
