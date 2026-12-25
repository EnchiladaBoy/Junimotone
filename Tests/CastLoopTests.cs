using Junimotone.Core;
using Xunit;

namespace Tests;

public class CastLoopTests
{
    /// <summary>The player standing free with the rod at rest, loop switched on.</summary>
    private static readonly LoopInput AtRest = new() { Enabled = true, Free = true, EnoughEnergy = true };

    private static readonly LoopInput LineOut = AtRest with { RodBusy = true, Free = false };
    private static readonly LoopInput Hooking = LineOut with { Hooked = true };
    private static readonly LoopInput Minigame = Hooking with { Minigame = true };
    private static readonly LoopInput HoldingCatch = AtRest with { HoldingCatch = true, Hooked = true, RodBusy = true, Free = false };
    private static readonly LoopInput ChestOpening = AtRest with { RodBusy = true, Free = false };
    private static readonly LoopInput TreasureMenu = AtRest with { CatchMenu = true, MenuHasItems = true, NextItemFits = true, Free = false };
    private static readonly LoopInput EmptiedMenu = AtRest with { CatchMenu = true, Free = false };

    /// <summary>Tick with the same input until something other than waiting happens (or the loop ends), and say how many ticks it took.</summary>
    private static (LoopStep Step, LoopEnd End, int Ticks) Until(CastLoop loop, LoopInput game, int limit = 1000)
    {
        for (int tick = 1; tick <= limit; tick++)
        {
            LoopStep step = loop.Tick(game, out LoopEnd end);
            if (step != LoopStep.Wait || end != LoopEnd.None)
                return (step, end, tick);
        }
        return (LoopStep.Wait, LoopEnd.None, limit);
    }

    /// <summary>Tick with the same input and expect nothing to happen.</summary>
    private static void Quiet(CastLoop loop, LoopInput game, int ticks)
    {
        for (int tick = 0; tick < ticks; tick++)
        {
            Assert.Equal(LoopStep.Wait, loop.Tick(game, out LoopEnd end));
            Assert.Equal(LoopEnd.None, end);
        }
        Assert.True(loop.Active);
    }

    /// <summary>A loop that has cast, hooked a fish and played the minigame.</summary>
    private static CastLoop AfterTheMinigame()
    {
        var loop = new CastLoop();
        loop.CastStarted(byLoop: false);
        Quiet(loop, LineOut, 200);
        Quiet(loop, Hooking, 30);
        Quiet(loop, Minigame, 400);
        return loop;
    }

    [Fact]
    public void BeforeAnyCast_DoesNothing()
    {
        var loop = new CastLoop();
        Assert.False(loop.Active);
        Assert.Equal((LoopStep.Wait, LoopEnd.None, 100), Until(loop, AtRest, 100));
    }

    [Fact]
    public void PlainCatch_IsHeldUp_PutAway_ThenTheNextCastStarts()
    {
        CastLoop loop = AfterTheMinigame();
        Assert.Equal((LoopStep.PutCatchAway, LoopEnd.None, CastLoop.HoldTicks), Until(loop, HoldingCatch));
        Assert.Equal((LoopStep.Cast, LoopEnd.None, CastLoop.RecastTicks), Until(loop, AtRest));

        // The loop's own cast carries it on, and the next catch goes the same way.
        loop.CastStarted(byLoop: true);
        Assert.True(loop.Active);
        Quiet(loop, LineOut, 100);
        Quiet(loop, Minigame, 100);
        Assert.Equal(LoopStep.PutCatchAway, Until(loop, HoldingCatch).Step);
        Assert.Equal(LoopStep.Cast, Until(loop, AtRest).Step);
    }

    [Fact]
    public void Hungry_EatsBetweenTwoCasts_AndThenCasts()
    {
        CastLoop loop = AfterTheMinigame();
        Assert.Equal(LoopStep.PutCatchAway, Until(loop, HoldingCatch).Step);
        Assert.Equal((LoopStep.Eat, LoopEnd.None, CastLoop.RecastTicks), Until(loop, AtRest with { Hungry = true }));

        // (The caller doesn't ask while the farmer eats.) Still hungry: another bite. Not any more: the next cast.
        Assert.Equal((LoopStep.Eat, LoopEnd.None, CastLoop.RecastTicks), Until(loop, AtRest with { Hungry = true }));
        Assert.Equal((LoopStep.Cast, LoopEnd.None, CastLoop.RecastTicks), Until(loop, AtRest));
        Assert.True(loop.Active);
    }

    [Fact]
    public void TooTiredForAnotherCast_EatsIfThereIsSomething_AndStopsIfThereIsNot()
    {
        LoopInput wornOut = AtRest with { EnoughEnergy = false };
        CastLoop loop = AfterTheMinigame();
        Assert.Equal(LoopStep.Eat, Until(loop, wornOut with { Hungry = true }).Step);
        Assert.True(loop.Active);
        Assert.Equal((LoopStep.Wait, LoopEnd.Tired, CastLoop.RecastTicks), Until(loop, wornOut));
        Assert.False(loop.Active);
    }

    [Fact]
    public void Hungry_NeverEatsWithTheLineOut_NorAfterThePlayerWalkedOff()
    {
        var loop = new CastLoop();
        loop.CastStarted(byLoop: false);
        Quiet(loop, LineOut with { Hungry = true }, 500);
        Quiet(loop, Minigame with { Hungry = true }, 100);
        Assert.Equal((LoopStep.Wait, LoopEnd.TakenOver, 1), Until(loop, AtRest with { Hungry = true, Moved = true }));
        Assert.False(loop.Active);
    }

    [Fact]
    public void Treasure_IsTakenOneItemAtATime_ThenTheMenuIsClosed_ThenItCasts()
    {
        CastLoop loop = AfterTheMinigame();
        Assert.Equal(LoopStep.PutCatchAway, Until(loop, HoldingCatch).Step);
        Quiet(loop, ChestOpening, 120);

        Assert.Equal((LoopStep.TakeItem, LoopEnd.None, CastLoop.FirstTakeTicks), Until(loop, TreasureMenu));
        Assert.Equal((LoopStep.TakeItem, LoopEnd.None, CastLoop.NextTakeTicks), Until(loop, TreasureMenu));
        Assert.Equal((LoopStep.TakeItem, LoopEnd.None, CastLoop.NextTakeTicks), Until(loop, TreasureMenu));
        Assert.Equal((LoopStep.CloseMenu, LoopEnd.None, CastLoop.NextTakeTicks), Until(loop, EmptiedMenu));
        Assert.Equal((LoopStep.Cast, LoopEnd.None, CastLoop.RecastTicks), Until(loop, AtRest));
    }

    [Fact]
    public void FishGetsAway_CastsAgain()
    {
        CastLoop loop = AfterTheMinigame();
        Assert.Equal((LoopStep.Cast, LoopEnd.None, CastLoop.RecastTicks), Until(loop, AtRest));
    }

    [Fact]
    public void CatchOnlySeenOnceTheRodIsAtRest_StillCounts()
    {
        // A catch the game finishes within one tick (a festival's) is only visible afterwards, as the fish the rod last pulled out.
        var loop = new CastLoop();
        loop.CastStarted(byLoop: false);
        Quiet(loop, LineOut, 200);
        Assert.Equal(LoopStep.Cast, Until(loop, AtRest with { Hooked = true }).Step);
    }

    [Fact]
    public void ReelingInAnEmptyLine_EndsIt()
    {
        var loop = new CastLoop();
        loop.CastStarted(byLoop: false);
        Quiet(loop, LineOut, 200);
        Assert.Equal((LoopStep.Wait, LoopEnd.TakenOver, 1), Until(loop, AtRest));
        Assert.False(loop.Active);
        Assert.Equal((LoopStep.Wait, LoopEnd.None, 500), Until(loop, AtRest, 500)); // and it stays ended
    }

    [Fact]
    public void WalkingAwayAfterACatch_EndsIt()
    {
        CastLoop loop = AfterTheMinigame();
        Assert.Equal(LoopStep.PutCatchAway, Until(loop, HoldingCatch).Step);
        Quiet(loop, AtRest, CastLoop.RecastTicks - 1);
        Assert.Equal((LoopStep.Wait, LoopEnd.TakenOver, 1), Until(loop, AtRest with { Moved = true }));
    }

    [Fact]
    public void OpeningAMenu_EndsItBetweenCasts_ButNotWhileTheLineIsOut()
    {
        CastLoop loop = AfterTheMinigame();
        Assert.Equal(LoopStep.PutCatchAway, Until(loop, HoldingCatch).Step);
        Assert.Equal(LoopStep.Cast, Until(loop, AtRest).Step);
        loop.CastStarted(byLoop: true);

        Quiet(loop, LineOut with { OtherMenu = true }, 300); // settings opened while waiting for a bite: carry on
        Quiet(loop, Minigame, 100);
        Assert.Equal(LoopStep.PutCatchAway, Until(loop, HoldingCatch).Step);
        Assert.Equal((LoopStep.Wait, LoopEnd.TakenOver, 1), Until(loop, AtRest with { OtherMenu = true, Free = false }));
    }

    [Fact]
    public void HeldCatch_WaitsWhileAMenuIsOpen()
    {
        CastLoop loop = AfterTheMinigame();
        Quiet(loop, HoldingCatch with { OtherMenu = true }, 500);
        Assert.Equal((LoopStep.PutCatchAway, LoopEnd.None, CastLoop.HoldTicks), Until(loop, HoldingCatch));
    }

    [Fact]
    public void SwitchingItOff_EndsIt_AtAnyPoint()
    {
        foreach (LoopInput game in new[] { LineOut, Minigame, HoldingCatch, TreasureMenu, AtRest })
        {
            var loop = new CastLoop();
            loop.CastStarted(byLoop: false);
            Assert.Equal((LoopStep.Wait, LoopEnd.TakenOver, 1), Until(loop, game with { Enabled = false }));
            Assert.False(loop.Active);
        }
    }

    [Fact]
    public void NoEnergyForAnotherCast_EndsIt_WithoutCasting()
    {
        CastLoop loop = AfterTheMinigame();
        Assert.Equal(LoopStep.PutCatchAway, Until(loop, HoldingCatch).Step);
        Assert.Equal((LoopStep.Wait, LoopEnd.Tired, CastLoop.RecastTicks), Until(loop, AtRest with { EnoughEnergy = false }));
        Assert.False(loop.Active);
    }

    [Fact]
    public void ItemThatDoesNotFit_EndsIt_AndIsLeftInTheMenu()
    {
        CastLoop loop = AfterTheMinigame();
        Assert.Equal(LoopStep.PutCatchAway, Until(loop, HoldingCatch).Step);
        Assert.Equal(LoopStep.TakeItem, Until(loop, TreasureMenu).Step);
        Assert.Equal((LoopStep.Wait, LoopEnd.PackFull, CastLoop.NextTakeTicks), Until(loop, TreasureMenu with { NextItemFits = false }));
        Assert.False(loop.Active);
    }

    [Fact]
    public void ItemStuckToTheCursor_EndsIt()
    {
        CastLoop loop = AfterTheMinigame();
        Assert.Equal(LoopStep.PutCatchAway, Until(loop, HoldingCatch).Step);
        Assert.Equal((LoopStep.Wait, LoopEnd.PackFull, CastLoop.FirstTakeTicks), Until(loop, TreasureMenu with { CursorHoldsItem = true }));
    }

    [Fact]
    public void BrieflyUnableToCast_Waits_ButNotForever()
    {
        CastLoop loop = AfterTheMinigame();
        LoopInput busy = AtRest with { Free = false };
        Quiet(loop, busy, CastLoop.StuckTicks);
        Assert.Equal((LoopStep.Cast, LoopEnd.None, CastLoop.RecastTicks), Until(loop, AtRest));

        loop.CastStarted(byLoop: true);
        Quiet(loop, Minigame, 10);
        Assert.Equal((LoopStep.Wait, LoopEnd.Stuck, CastLoop.StuckTicks + 1), Until(loop, busy));
    }

    [Fact]
    public void CatchThatWillNotGoAway_GivesUp()
    {
        CastLoop loop = AfterTheMinigame();
        for (int i = 0; i < CastLoop.MaxPutAwayTries; i++)
            Assert.Equal((LoopStep.PutCatchAway, LoopEnd.None, CastLoop.HoldTicks), Until(loop, HoldingCatch));
        Assert.Equal((LoopStep.Wait, LoopEnd.Stuck, CastLoop.HoldTicks), Until(loop, HoldingCatch));
    }

    [Fact]
    public void AfterItEnds_OnlyThePlayersOwnCastStartsItAgain()
    {
        var loop = new CastLoop();
        loop.CastStarted(byLoop: false);
        Quiet(loop, LineOut, 10);
        Assert.Equal(LoopEnd.TakenOver, Until(loop, AtRest).End);

        loop.CastStarted(byLoop: true);
        Assert.False(loop.Active);
        loop.CastStarted(byLoop: false);
        Assert.True(loop.Active);
    }
}
