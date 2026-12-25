using System;
using System.Collections.Generic;
using System.Linq;
using Junimotone.Core;
using Junimotone.Farming;
using Junimotone.Items;
using Junimotone.Mining;
using Junimotone.Walking;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Quests;

namespace Junimotone.Quests;

/// <summary>The part of a round that hands things over: to people, into drop boxes and the shipping bin; and that collects the rewards.</summary>
internal sealed partial class QuestPilot
{
    /// <summary>How often someone who walks off is followed before something else is done first.</summary>
    private const int MostFollows = 6;

    /// <summary>How many quests the journal lists on a page.</summary>
    private const int PerPage = 6;

    /*********
    ** People
    *********/
    /// <summary>
    /// Beside whoever it's for. What's asked for from the hand is held out, but only once the game says that
    /// it would be taken for the quest: anything else would be a present. Otherwise, with nothing to give in
    /// hand, they're talked to.
    /// </summary>
    private void GiveIt(Run run, GameLocation place, Farmer player, int tick)
    {
        QuestJob job = run.Now!;
        string person = run.View?.Person ?? job.Want!.Person!, name = QuestBook.NameOf(person);
        if (!job.Stands())
        {
            Advance(run, player);
            return;
        }
        // (In the place the farmer's in the game has the real one, also for a farmhand.)
        NPC? npc = place.characters.FirstOrDefault(character => character.Name == person && character.IsVillager);
        if (npc is null || FieldPlan.Steps(player.TilePoint.X, player.TilePoint.Y, npc.TilePoint.X, npc.TilePoint.Y) > 1)
        {
            if (npc is not null && npc.controller is null && !npc.isMoving())
                CouldntReach(run, person);   // (The walk went as near as it gets: there's a counter between.)
            else if (++run.Attempts > MostFollows)
                InVain(run, job, $"{name} keeps walking off");
            else
                Approach(run, person, PlaceMap.Build(player));
            return;
        }
        if (!MineActions.CanAct(player))
            return;
        if (npc.isSleeping.Value)
        {
            Leave(run, job, $"{name} is asleep");
            return;
        }
        if (Reach(place, player, npc) is not Point press)
        {
            // (Someone else is standing right where they are, and would be the one to get it.)
            if (tick - run.Since > OpenWait)
                InVain(run, job, $"someone is standing in the same spot as {name}");
            return;
        }
        if (job.Want is { Takes: { } takes } want)
        {
            if (ErrandPilot.ToHand(want, player) is not Item item)
            {
                Reweigh(run);
                return;
            }
            // (Another row of the backpack: a turn a tick, until it's in front.)
            if (!MineActions.Hold(player, item, ref run.RowsTurned))
            {
                if (tick - run.Since > NoticeWait)
                    InVain(run, job, $"couldn't take {item.DisplayName} in hand");
                return;
            }
            if (!takes(npc, item))
            {
                Leave(run, job, $"{name} won't take {item.DisplayName} for it");
                return;
            }
            Log?.Invoke($"giving {name} {item.Stack} {item.DisplayName}");
            run.Tally.Given++;
        }
        else
        {
            if (!MineActions.FreeHand(player, ref run.RowsTurned))
                return;
            if (player.ActiveObject is not null)
            {
                Leave(run, job, "there's no free slot or tool to have in hand: it would be a present");
                return;
            }
            Log?.Invoke($"talking to {name}");
            if (job.Greet is not null)
                run.Tally.Greeted++;
        }
        player.faceGeneralDirection(npc.getStandingPosition());
        MineActions.Check(player, press);
        run.Phase = Phase.Notice;
        run.Since = tick;
    }

    /// <summary>
    /// A tile to press the action button on that gets this one and nobody else. The game takes the first it finds
    /// whose feet touch the tile: an animal that hasn't been petted, another player, and then the villagers in the
    /// order it keeps them. People do walk through each other, and whoever is first gets what's held out as a present.
    /// </summary>
    private static Point? Reach(GameLocation place, Farmer player, NPC npc)
    {
        Rectangle feet = npc.GetBoundingBox();
        Point at = player.TilePoint, middle = npc.TilePoint;
        Point? best = null;
        for (int x = at.X - 1; x <= at.X + 1; x++)
        {
            for (int y = at.Y - 1; y <= at.Y + 1; y++)
            {
                var tile = new Rectangle(x * 64, y * 64, 64, 64);
                if (!feet.Intersects(tile) || (best is not null && new Point(x, y) != middle))
                    continue;
                if (place.animals.Values.Any(animal => !animal.wasPet.Value && animal.GetBoundingBox().Intersects(tile))
                    || place.farmers.Any(other => !ReferenceEquals(other, player) && other.GetBoundingBox().Intersects(tile))
                    || !ReferenceEquals(place.characters.FirstOrDefault(other => other is not null && !other.IsMonster && other.GetBoundingBox().Intersects(tile)), npc))
                    continue;
                best = new Point(x, y);
            }
        }
        return best;
    }

    /// <summary>Handed over, said hello, or walked in: the game notices, or it doesn't. (What they say to it is on screen meanwhile, and clicked away.)</summary>
    private void SeeWhatCame(Run run, Farmer player, int tick)
    {
        QuestJob job = run.Now!;
        if (!job.Stands() || job.Togo(player) < run.TogoBefore)
        {
            // (A moment for what they say to it to come up.)
            if (tick - run.Since > ClickTicks)
                Advance(run, player);
            return;
        }
        if (tick - run.Since > NoticeWait)
            Advance(run, player);
    }

    /*********
    ** Boxes
    *********/
    /// <summary>In front of the drop box, or the shipping bin: open it.</summary>
    private void PressBox(Run run, Farmer player, int tick)
    {
        QuestJob job = run.Now!;
        Want want = job.Want!;
        if (tick < run.NextClick || !MineActions.CanAct(player) || !MineActions.FreeHand(player, ref run.RowsTurned))
            return;
        if (run.Attempts++ >= Tries)
        {
            Leave(run, job, $"{want.Box} doesn't open");
            return;
        }
        run.NextClick = tick + OpenWait;
        run.ToShip = want.Need;
        run.Misses = 0;
        Log?.Invoke($"opening {want.Box} at {want.Tile}");
        ActionPress.Press(player, want.Tile);
    }

    /// <summary>Whether a menu is one this has opened; and if it is, the next click in it.</summary>
    private bool InOurMenu(Run run, IClickableMenu menu, Farmer player, int tick)
    {
        Action? click = (run.Phase, menu) switch
        {
            (Phase.Box, QuestContainerMenu box) => () => FillBox(run, box),
            (Phase.Box, ItemGrabMenu bin) when bin.shippingBin => () => FillBin(run, bin, player),
            (Phase.Press, JunimoNoteMenu note) => () => Shut(run, note, Phase.Notice),
            (Phase.Journal, QuestLog log) => () => Collect(run, log, player),
            _ => null,
        };
        if (click is null)
            return false;
        if (!run.Opened)
        {
            run.Opened = true;
            run.NextClick = tick + LookTicks;
        }
        else if (tick >= run.NextClick)
        {
            run.NextClick = tick + ClickTicks;
            click();
        }
        return true;
    }

    private static void Shut(Run run, IClickableMenu menu, Phase next)
    {
        if (!menu.readyToClose())
            return;
        run.Opened = false;
        run.Phase = next;
        run.Since = Game1.ticks;
        menu.exitThisMenu();
    }

    /// <summary>An order's drop box: a click on everything it takes, the least valuable first, and then the button that says it's done.</summary>
    private static void FillBox(Run run, QuestContainerMenu menu)
    {
        Want want = run.Now!.Want!;
        IList<Item> pack = menu.inventory.actualInventory;
        int slot = Enumerable.Range(0, Math.Min(pack.Count, menu.inventory.inventory.Count))
            .Where(i => pack[i] is Item item && want.Counts(item) && menu.GetDonatableAmount(item) > 0)
            .OrderBy(i => pack[i].sellToStorePrice()).DefaultIfEmpty(-1).First();
        if (slot >= 0 && run.Misses < Tries)
        {
            int before = pack[slot].Stack;
            Point at = menu.inventory.inventory[slot].bounds.Center;
            menu.receiveLeftClick(at.X, at.Y);
            run.Misses = pack[slot] is Item left && left.Stack == before ? run.Misses + 1 : 0;
            return;
        }
        run.Tally.Given++;
        run.Opened = false;
        run.Phase = Phase.Notice;
        run.Since = Game1.ticks;
        Point ok = menu.okButton.bounds.Center;
        menu.receiveLeftClick(ok.X, ok.Y);
    }

    /// <summary>The shipping bin: whole stacks with the left button, and the rest one by one with the right, up to what the order asks for.</summary>
    private void FillBin(Run run, ItemGrabMenu menu, Farmer player)
    {
        Want want = run.Now!.Want!;
        IList<Item> pack = menu.inventory.actualInventory;
        int slot = Enumerable.Range(0, Math.Min(pack.Count, menu.inventory.inventory.Count))
            .Where(i => pack[i] is Item item && want.Counts(item))
            .OrderBy(i => pack[i].sellToStorePrice()).DefaultIfEmpty(-1).First();
        if (slot >= 0 && run.ToShip > 0 && run.Misses < Tries)
        {
            int before = want.CountIn(pack);
            Point at = menu.inventory.inventory[slot].bounds.Center;
            if (pack[slot].Stack <= run.ToShip)
                menu.receiveLeftClick(at.X, at.Y);
            else
            {
                menu.receiveRightClick(at.X, at.Y);
                run.NextClick = Game1.ticks + 2;
            }
            int gone = before - want.CountIn(pack);
            run.ToShip -= Math.Max(0, gone);
            run.Misses = gone > 0 ? 0 : run.Misses + 1;
            return;
        }
        if (!menu.readyToClose())
        {
            if (++run.Misses > 50)
                Finish(run, "Quests stopped: the shipping bin wouldn't close", QuestEnd.Interrupted);
            return;
        }
        run.Tally.Given++;
        bool all = run.ToShip <= 0;
        QuestJob job = run.Now!;
        // (It counts tonight, when the bin is emptied: until then there's nothing more to it.)
        if (all)
            Reweigh(run);
        else
            InVain(run, job, "the shipping bin wouldn't take it");
        menu.exitThisMenu();
    }

    /*********
    ** Something else to press
    *********/
    private void PressIt(Run run, Farmer player, int tick)
    {
        QuestJob job = run.Now!;
        if (tick < run.NextClick || !MineActions.CanAct(player) || !MineActions.FreeHand(player, ref run.RowsTurned))
            return;
        if (run.Attempts++ >= Tries)
        {
            Leave(run, job, "nothing happened there");
            return;
        }
        run.NextClick = tick + NoticeWait;
        ActionPress.Press(player, job.Visit!.Press!.Value);
    }

    /*********
    ** The journal
    *********/
    private static void OpenJournal(Run run)
    {
        run.Phase = Phase.Journal;
        run.Opened = false;
        run.LogPage = 0;
        run.Reading = null;
        run.Misses = 0;
        Game1.activeClickableMenu = new QuestLog();
    }

    /// <summary>Open every finished quest's page in turn, click its reward, and go back to the list.</summary>
    private static void Collect(Run run, QuestLog log, Farmer player)
    {
        Point reward = log.rewardBox.bounds.Center;
        if (run.Reading is IQuest shown)
        {
            // (With a long name and days left the game draws the reward lower down, and looks for the click there.)
            if (shown.HasMoneyReward() && run.Misses < Tries)
            {
                int before = player.Money;
                log.receiveLeftClick(reward.X, reward.Y);
                if (shown.HasMoneyReward())
                    log.receiveLeftClick(reward.X, reward.Y + 48);
                int got = player.Money - before;
                run.Tally.Collected += Math.Max(0, got);
                run.Misses = got > 0 ? 0 : run.Misses + 1;
                Log?.Invoke($"collected {got}g for {shown.GetName()}");
                return;
            }
            // (Any click on a page with nothing more to it goes back to the list.)
            log.receiveLeftClick(reward.X, reward.Y);
            run.Reading = null;
            run.LogPage = Math.Min(run.LogPage, Math.Max(0, (QuestBook.Listed(player).Count - 1) / PerPage));
            return;
        }
        List<IQuest> all = QuestBook.Listed(player);
        int index = run.Misses >= Tries ? -1 : all.FindIndex(QuestBook.Waiting);
        if (index < 0)
        {
            Shut(run, log, Phase.Journal);
            return;
        }
        int page = index / PerPage;
        if (page != run.LogPage)
        {
            Point turn = (page > run.LogPage ? log.forwardButton : log.backButton).bounds.Center;
            log.receiveLeftClick(turn.X, turn.Y);
            run.LogPage += Math.Sign(page - run.LogPage);
            return;
        }
        Point row = log.questLogButtons[index % PerPage].bounds.Center;
        log.receiveLeftClick(row.X, row.Y);
        run.Reading = all[index];
    }

    /// <summary>Everything's collected: at the start that's when the round begins, and at the end it's over.</summary>
    private void JournalShut(Run run)
    {
        if (run.Collecting)
            Finish(run, "", QuestEnd.Done);
        else
            ReadAll(run);
    }
}
