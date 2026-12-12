using System.Collections.Generic;
using StardewAssist.Core;
using Xunit;

namespace Tests;

/// <summary>
/// The block and swing decisions, tried against the Galaxy Sword's real swing: the areas each of its six
/// hit checks covers (measured from the player's hitbox corner) and the ticks they happen on.
/// </summary>
public class TacticsTests
{
    private const float PlayerX = 1000, PlayerY = 1000;
    private static readonly int[] Ticks = { 0, 3, 6, 8, 10, 12 };

    private static readonly (int X, int Y, int W, int H)[][] SwordAreas =
    {
        new[] { (-68, -76, 64, 64), (-56, -120, 64, 96), (-20, -132, 64, 112), (32, -124, 64, 112), (48, -96, 64, 96), (68, -96, 64, 64) },   // up
        new[] { (4, -132, 64, 64), (52, -92, 64, 64), (60, -52, 64, 64), (60, -11, 64, 64), (20, 12, 64, 64), (-12, 24, 64, 64) },             // right
        new[] { (64, -60, 64, 96), (48, 0, 64, 96), (32, 4, 64, 96), (-20, 24, 64, 96), (-88, 8, 96, 96), (-76, -12, 64, 96) },                // down
        new[] { (-8, -124, 64, 64), (-72, -104, 64, 64), (-80, -52, 64, 64), (-64, -11, 64, 64), (-40, 12, 64, 64), (0, 16, 64, 64) },         // left
    };

    private static Scene Fight(bool blockReady = true)
    {
        var frames = new List<IReadOnlyList<SwingFrame>>();
        foreach (var direction in SwordAreas)
        {
            var list = new List<SwingFrame>();
            for (int i = 0; i < direction.Length; i++)
                list.Add(new SwingFrame(Ticks[i], new Box(PlayerX + direction[i].X, PlayerY + direction[i].Y, direction[i].W, direction[i].H)));
            frames.Add(list);
        }
        return new Scene { Player = new Box(PlayerX, PlayerY, 48, 32), Frames = frames, SwingLock = 15, BlockReady = blockReady, Facing = 2 };
    }

    /// <summary>A monster the size of most, placed by its hitbox corner relative to the player's.</summary>
    private static Foe Monster(float dx, float dy, float vx = 0, float vy = 0, int harmlessFor = 0, int path = -1, int surpriseFrom = int.MaxValue) =>
        new(new Box(PlayerX + dx, PlayerY + dy, 48, 32), new Vec(vx, vy), Hurts: true, CanBeHit: true, harmlessFor, WorthHitting: true, path, surpriseFrom);

    private static Shot Bolt(float dx, float dy, float vx, float vy, bool swattable = true) =>
        new(new Box(PlayerX + dx, PlayerY + dy, 21, 21), new Vec(vx, vy), swattable);

    [Fact]
    public void NothingInReach_Waits() =>
        Assert.Equal(Act.None, Tactics.WhenFree(Fight().With(Monster(400, 400))).Act);

    [Fact]
    public void AStillMonsterInReach_IsSwungAt()
    {
        // Right of the player, inside the right-facing swing's fourth check.
        Choice choice = Tactics.WhenFree(Fight().With(Monster(70, 0)));
        Assert.Equal(Act.Swing, choice.Act);
        Assert.Equal(0, choice.Target);
    }

    [Fact]
    public void WithABlockReady_NoSwingThatLetsAnotherMonsterIn()
    {
        // One monster stands in reach on the right. Another rushes in from the lower left and would touch
        // the player 5 ticks from now, where no swing's early checks reach. Better to wait and block.
        Scene scene = Fight().With(Monster(70, -40), Monster(-90, 60, 10, -8));
        Assert.Equal(Act.None, Tactics.WhenFree(scene).Act);
    }

    [Fact]
    public void ASwingThatAlsoCatchesTheOneComingIn_IsTaken()
    {
        // The same, but the second monster is slower: the downward swing hits the first as it starts and
        // comes round to the second just as it arrives.
        Scene scene = Fight().With(Monster(70, -40), Monster(-60, 70, 4, -5));
        Choice choice = Tactics.WhenFree(scene);
        Assert.Equal(Act.Swing, choice.Act);
        Assert.Equal(2, choice.Direction);
    }

    [Fact]
    public void AMonsterThatMaySpeedUp_CountsAsArrivingSooner()
    {
        // In a straight line the one below arrives just as a swing would end. Allow for it speeding up
        // and it arrives during the swing.
        Foe below = Monster(0, 150, 0, -8);
        Assert.Equal(Act.Swing, Tactics.WhenFree(Fight().With(Monster(70, -40), below)).Act);
        Assert.Equal(Act.None, Tactics.WhenFree(Fight().With(Monster(70, -40), below with { Drift = 0.75f })).Act);
    }

    [Fact]
    public void WithNoBlock_NoSwingThatEndsJustBeforeALeapLands()
    {
        // A monster winding up could land 17 ticks from now; the swing ends at 15, too late to start
        // another that reaches it. With a block ready (or ready by then) that's no worry.
        Foe target = Monster(70, 0), crouching = Monster(0, 300, surpriseFrom: 17);
        Assert.Equal(Act.None, Tactics.WhenFree(Fight(blockReady: false).With(target, crouching)).Act);
        Assert.Equal(Act.Swing, Tactics.WhenFree(Fight().With(target, crouching)).Act);
        Scene soon = Fight(blockReady: false).With(target, crouching);
        soon.BlockReadyIn = 10;
        Assert.Equal(Act.Swing, Tactics.WhenFree(soon).Act);
    }

    [Fact]
    public void ALeapThatMightComeFaster_IsBlockedIfPossible_AndSwungAtIfNot()
    {
        // A slime leaps from below. If it only slides it touches at tick 6, just as the downward swing
        // reaches it. If it also walks it touches at tick 5. With a block: wait for the touch. Without:
        // the swing is the best there is.
        int[] slide = { 143, 118, 95, 75, 56, 40, 25 };
        Scene Leap(bool blockReady)
        {
            Scene scene = Fight(blockReady);
            var path = new Box[Tactics.Horizon + 1];
            var alt = new Box[Tactics.Horizon + 1];
            for (int n = 0; n < path.Length; n++)
            {
                int y = slide[System.Math.Min(n, slide.Length - 1)];
                path[n] = new Box(PlayerX - 6, PlayerY + y, 48, 32);
                alt[n] = new Box(PlayerX - 6, PlayerY + System.Math.Max(0, y - 2 * n), 48, 32);
            }
            scene.Paths.Add(path);
            scene.Paths.Add(alt);
            return scene.With(Monster(-6, 143, path: 0) with { Alt = 1, Alts = 1 });
        }
        Assert.Equal(Act.None, Tactics.WhenFree(Leap(blockReady: true)).Act);
        Choice choice = Tactics.WhenFree(Leap(blockReady: false));
        Assert.Equal(Act.Swing, choice.Act);
        Assert.Equal(2, choice.Direction);
    }

    [Fact]
    public void AMonsterThatWontArriveBeforeTheSwingEnds_DoesntHoldItBack()
    {
        Scene scene = Fight().With(Monster(70, -40), Monster(0, 300, 0, -2));
        Assert.Equal(Act.Swing, Tactics.WhenFree(scene).Act);
    }

    [Fact]
    public void ATouch_IsBlocked_WhenNoSwingStartsOnTheMonster()
    {
        // Touching from below: no swing's first check covers that side.
        Scene scene = Fight().With(Monster(0, 30));
        Assert.Equal(Act.Block, Tactics.OnContact(scene, 0).Act);
    }

    [Fact]
    public void ATouch_IsAnsweredWithASwing_WhenTheSwingEndsBeforeTheMonsterCanHurtAgain()
    {
        // Touching from the right: the down-facing swing starts on that side. The hit makes the monster
        // harmless for as long as the swing lasts, so the block can be kept for later.
        Scene scene = Fight().With(Monster(46, 0));
        scene.HitStun = 15;
        Choice choice = Tactics.OnContact(scene, 0);
        Assert.Equal(Act.Swing, choice.Act);
        Assert.Equal(2, choice.Direction);
    }

    [Fact]
    public void ATouch_IsBlocked_WhenTheSwingWouldOutlastTheMonstersFlash()
    {
        // A swing started on a touch runs a tick longer (16) than the flash it causes (15): a monster that
        // comes straight back would land a hit as the swing ends. Block instead; with no block, swing anyway.
        Scene scene = Fight().With(Monster(46, 0));
        scene.HitStun = 15;
        scene.SwingLock = 16;
        Assert.Equal(Act.Block, Tactics.OnContact(scene, 0).Act);

        Scene noBlock = Fight(blockReady: false).With(Monster(46, 0));
        noBlock.HitStun = 15;
        noBlock.SwingLock = 16;
        Assert.Equal(Act.Swing, Tactics.OnContact(noBlock, 0).Act);
    }

    [Fact]
    public void ATouch_IsBlocked_WhenTheSwingWouldLetAnotherMonsterIn()
    {
        // The swing would stop the one on the right, but another lands from the left before it's over.
        Scene scene = Fight().With(Monster(46, 0), Monster(-120, 0, 12, 0));
        Assert.Equal(Act.Block, Tactics.OnContact(scene, 0).Act);
    }

    [Fact]
    public void WithoutABlock_ATouchIsAnsweredWithASwingOrNotAtAll()
    {
        Assert.Equal(Act.Swing, Tactics.OnContact(Fight(blockReady: false).With(Monster(46, 0)), 0).Act);
        Assert.Equal(Act.None, Tactics.OnContact(Fight(blockReady: false).With(Monster(0, 30)), 0).Act);
    }

    [Fact]
    public void AMonsterStillFlashing_CantBeStoppedByACheckThatComesTooSoon()
    {
        // It overlaps the player's right side and starts hurting again 4 ticks from now. The down-facing
        // swing's checks on that side come at ticks 0 and 3: both too soon. A tick later, the second lands.
        Assert.Equal(Act.None, Tactics.WhenFree(Fight().With(Monster(40, 4, harmlessFor: 4))).Act);
        Choice choice = Tactics.WhenFree(Fight().With(Monster(40, 4, harmlessFor: 3)));
        Assert.Equal(Act.Swing, choice.Act);
        Assert.Equal(2, choice.Direction);
    }

    [Fact]
    public void WhileThePlayerFlashes_NothingCountsAsAThreat()
    {
        Scene scene = Fight().With(Monster(70, -40), Monster(-60, 70, 4, -5));
        scene.SafeFor = 40;
        Assert.Equal(Act.Swing, Tactics.WhenFree(scene).Act);
    }

    [Fact]
    public void ASlimeCrouchedToLeap_HoldsBackASwingAtSomethingElse()
    {
        var crouched = new Box[] { new(PlayerX - 150, PlayerY + 100, 48, 32) };
        Scene scene = Fight().With(Monster(70, -40), Monster(-150, 100, path: 0, surpriseFrom: 6));
        scene.Paths.Add(crouched);
        Assert.Equal(Act.None, Tactics.WhenFree(scene).Act);

        // Once the leap can't come before the swing is over, the swing goes ahead.
        scene = Fight().With(Monster(70, -40), Monster(-150, 100, path: 0, surpriseFrom: 30));
        scene.Paths.Add(crouched);
        Assert.Equal(Act.Swing, Tactics.WhenFree(scene).Act);
    }

    [Fact]
    public void AShotThatCanBeKnockedAway_IsSwungAtInTime()
    {
        // Flying in from the right, level with the player: the right-facing swing's fourth check (tick 8) meets it.
        Scene scene = Fight();
        scene.Shots.Add(Bolt(150, 5, -6, 0));
        Choice choice = Tactics.WhenFree(scene);
        Assert.Equal(Act.Swing, choice.Act);
        Assert.Equal(-1, choice.Target);
    }

    [Fact]
    public void ASwingIsHeldBack_IfAShotCouldOnlyBeKnockedAwayByALaterOne()
    {
        // A monster stands in reach above. A shot is coming up from the lower right and lands in 23 ticks:
        // after a swing started now there'd be no time left to turn and knock it away.
        Scene scene = Fight().With(Monster(0, -90));
        scene.Shots.Add(Bolt(116, 168, -5.2f, -6.1f));
        Assert.Equal(Act.None, Tactics.WhenFree(scene).Act);

        // With the shot far enough off that a second swing fits, the first goes ahead.
        scene = Fight().With(Monster(0, -90));
        scene.Shots.Add(Bolt(116 + 5.2f * 20, 168 + 6.1f * 20, -5.2f, -6.1f));
        Assert.Equal(Act.Swing, Tactics.WhenFree(scene).Act);
    }

    [Fact]
    public void AShotNothingCanStop_DoesntHoldASwingBack()
    {
        Scene scene = Fight().With(Monster(70, 0));
        scene.Shots.Add(Bolt(0, 80, 0, -6, swattable: false));
        Assert.Equal(Act.Swing, Tactics.WhenFree(scene).Act);
    }

    [Fact]
    public void AGhostAboutToSpit_IsHitBeforeItStops()
    {
        // Charging up from below at 10 pixels a tick; it stops 9 moves from now and spits 3 ticks later.
        var path = new Box[Tactics.Horizon + 1];
        for (int n = 0; n < path.Length; n++)
            path[n] = new Box(PlayerX - 9, PlayerY + 92 + 10 * System.Math.Max(0, 9 - n), 48, 32);
        Scene scene = Fight().With(Monster(-9, 182, 0, -10, path: 0));
        scene.Paths.Add(path);
        scene.Shots.Add(new Shot(new Box(PlayerX + 5, PlayerY + 98, 21, 21), new Vec(0, -6), Swattable: true, Grow: 1.05f, Delay: 12, Source: 0, CancelBefore: 9, Reach: 32));

        Choice choice = Tactics.WhenFree(scene);
        Assert.Equal(Act.Swing, choice.Act);
        Assert.Equal(2, choice.Direction);   // down: its fourth check (tick 8) reaches where the ghost will be
    }

    /// <summary>A ghost that has stopped just to the right and spits two ticks from now, and its spit.</summary>
    private static Scene GhostAboutToSpit(bool dies)
    {
        var path = new Box[Tactics.Horizon + 1];
        for (int n = 0; n < path.Length; n++)
            path[n] = new Box(PlayerX + 70, PlayerY - 7, 48, 32);
        Scene scene = Fight().With(Monster(70, -7, path: 0) with { Dies = dies });
        scene.Paths.Add(path);
        scene.Shots.Add(new Shot(new Box(PlayerX + 84, PlayerY - 1, 21, 21), new Vec(-6, 0), Swattable: true, Grow: 1.05f, Delay: 2, Source: 0, CancelBefore: 0, Reach: 32));
        return scene;
    }

    [Fact]
    public void AGhostThatHasStopped_IsntKnockedAwayJustBeforeItSpits()
    {
        // Swinging down hits it at once, which no longer calls the spit off but does knock the ghost back,
        // so the spit starts from somewhere the rest of that swing doesn't cover. Swinging right reaches
        // both only after the spit is out, where it's known to be.
        Choice choice = Tactics.WhenFree(GhostAboutToSpit(dies: false));
        Assert.Equal(Act.Swing, choice.Act);
        Assert.Equal(1, choice.Direction);
    }

    [Fact]
    public void AGhostThatHasStopped_IsHitAtOnce_WhenTheHitKillsIt()
    {
        Choice choice = Tactics.WhenFree(GhostAboutToSpit(dies: true));
        Assert.Equal(Act.Swing, choice.Act);
        Assert.Equal(2, choice.Direction);
    }

    [Fact]
    public void ASlowSword_PrefersTheSwingWhoseHitLandsLate()
    {
        // A monster below and to the right, walking up into the player. Swinging down hits it on the
        // second check; swinging right, on the fifth, just as it arrives. With a sword whose swing outlasts
        // the monster's flash, the later hit is the one that keeps it off until the swing is over.
        Scene slow = Fight().With(Monster(40, 60, 0, -3));
        slow.SwingLock = 21;
        slow.HitStun = 15;
        Choice choice = Tactics.WhenFree(slow);
        Assert.Equal(Act.Swing, choice.Act);
        Assert.Equal(1, choice.Direction);

        // A fast sword is done before the flash ends either way, so it just swings the way it's facing.
        Scene fast = Fight().With(Monster(40, 60, 0, -3));
        fast.HitStun = 15;
        Assert.Equal(2, Tactics.WhenFree(fast).Direction);
    }

    [Fact]
    public void AShotThatCanOnlyBeSwattedNow_IsSwatted_EvenIfAnotherGetsThrough()
    {
        // Two shots from opposite sides, landing together. No swing gets both. With a block ready the mod
        // would usually wait rather than start a swing that lets something through, but a block does
        // nothing about shots: knock one away while it can.
        Scene scene = Fight();
        scene.BlockReady = true;
        scene.Shots.Add(new Shot(new Box(PlayerX + 48 + 12 * 9, PlayerY + 6, 21, 21), new Vec(-12, 0), Swattable: true));
        scene.Shots.Add(new Shot(new Box(PlayerX - 21 - 12 * 9, PlayerY + 6, 21, 21), new Vec(12, 0), Swattable: true));
        Act last = Act.None;
        for (int tick = 0; tick < 9 && last == Act.None; tick++)
        {
            last = Tactics.WhenFree(scene).Act;
            for (int i = 0; i < scene.Shots.Count; i++)
                scene.Shots[i] = scene.Shots[i] with { Box = scene.Shots[i].Box.Offset(scene.Shots[i].Velocity) };
        }
        Assert.Equal(Act.Swing, last);
    }

    [Fact]
    public void AShotDueOneTickAfterTheSwingEnds_CountsAgainstTheSwing()
    {
        // A monster stands in reach on the left. A shot from the right lands on its 16th move. The swing
        // would end on tick 15, but a new one can't start until tick 16: too late to knock the shot away.
        // So swinging at the monster now lets the shot through, and the mod waits.
        Scene scene = Fight().With(Monster(-60, 0));
        Assert.Equal(Act.Swing, Tactics.WhenFree(scene).Act);
        scene.Shots.Add(Bolt(235, 6, -12, 0));
        Assert.Equal(Act.None, Tactics.WhenFree(scene).Act);

        // One tick more and there's time for both.
        Scene later = Fight().With(Monster(-60, 0));
        later.Shots.Add(Bolt(247, 6, -12, 0));
        Assert.Equal(Act.Swing, Tactics.WhenFree(later).Act);
    }

    [Fact]
    public void Aim_PicksTheSwingThatReachesTheMostMonsters()
    {
        // One on the right, two on the left. The leftward swing reaches two; the downward one starts on
        // the right and sweeps round to the left, reaching all three.
        Scene scene = Fight().With(Monster(70, 0), Monster(-90, -40), Monster(-70, 0));
        Choice choice = Tactics.Aim(scene);
        Assert.Equal(Act.Swing, choice.Act);
        Assert.Equal(2, choice.Direction);
    }
}

internal static class SceneExtensions
{
    public static Scene With(this Scene scene, params Foe[] foes)
    {
        scene.Foes.AddRange(foes);
        return scene;
    }
}
