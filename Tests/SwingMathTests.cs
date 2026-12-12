using System;
using System.Collections.Generic;
using StardewAssist.Core;
using Xunit;

namespace Tests;

public class SwingTimingTests
{
    [Fact]
    public void NormalSwing_ChecksAtTheGamesFrameTicks() =>
        // Frames last 55, 45, 25, 25, 25 ms at 16.67 ms a tick, and the timer starts in the swing's own tick.
        Assert.Equal(new[] { 0, 3, 6, 8, 10, 12 }, SwingMath.FrameTicks(exhausted: false));

    [Fact]
    public void ExhaustedSwing_IsHalfSpeed() =>
        // 110, 90, 50, 50, 50 ms. Three ticks are just over 50 ms, so the 50 ms frames last three ticks.
        Assert.Equal(new[] { 0, 6, 12, 15, 18, 21 }, SwingMath.FrameTicks(exhausted: true));
}

public class SureHitTests
{
    // A swing with three checks: left part at once, middle at tick 6, right part at tick 12.
    private static readonly SwingFrame[] Sweep =
    {
        new(0, new Box(0, 0, 64, 64)),
        new(6, new Box(64, 0, 64, 64)),
        new(12, new Box(128, 0, 64, 64)),
    };

    private static Target Monster(float x, float y, float vx = 0, float vy = 0) => new(new Box(x, y, 48, 32), new Vec(vx, vy));

    private static Target Shot(float x, float y, float vx, float vy) => new(new Box(x, y, 21, 21), new Vec(vx, vy), Steady: true);

    [Fact]
    public void StandingInAnArea_IsHit() => Assert.True(SwingMath.SureHit(Sweep, Monster(70, 10)));

    [Fact]
    public void OutOfEveryArea_IsNotHit() => Assert.False(SwingMath.SureHit(Sweep, Monster(300, 10)));

    [Fact]
    public void LungeThatMayStopShort_IsNotHit()
    {
        // 60 px beyond the last area, coming in at 8 px/tick: it only arrives if it keeps that speed.
        // This is the Squid Kid case: it lunges and then drifts to a stop.
        Assert.False(SwingMath.SureHit(Sweep, Monster(252, 10, -8, 0)));
    }

    [Fact]
    public void InsideAndStaying_IsHitEvenWhileMoving()
    {
        // In the last area now, and still in it 13 ticks on at 2 px/tick.
        Assert.True(SwingMath.SureHit(Sweep, Monster(150, 10, -2, 0)));
    }

    [Fact]
    public void LeavingBeforeItsFrame_IsNotHit()
    {
        // In the last area now, but gone by tick 12 at 10 px/tick upward (and never in the others).
        Assert.False(SwingMath.SureHit(Sweep, Monster(150, 10, 0, -10)));
    }

    [Fact]
    public void PassingThroughAnEarlierFrame_CountsOnlyIfSureThere()
    {
        // Moving left fast: in the last area now, the middle one at tick 6. Not sure for either frame
        // (stopped it misses the middle; kept going it has left the last).
        Assert.False(SwingMath.SureHit(Sweep, Monster(150, 10, -12, 0)));
    }

    [Fact]
    public void FirstFrame_UsesWhereTheTargetIsNow()
    {
        // In the first area now; speed doesn't matter because that check happens as the swing starts.
        Assert.True(SwingMath.SureHit(Sweep, Monster(10, 10, 0, 30)));
    }

    [Fact]
    public void Shot_IsHitWhereItWillBe()
    {
        // In the last area now, flying left at 8 px/tick: inside the middle one at ticks 6 and 7, when it's checked.
        Assert.True(SwingMath.SureHit(Sweep, Shot(170, 20, -8, 0)));
    }

    [Fact]
    public void Shot_ThatIsOnlyPassingNow_IsNotHit()
    {
        // In the middle area now, but through it and gone before tick 6.
        Assert.False(SwingMath.SureHit(Sweep, Shot(100, 20, 0, -12)));
    }
}

public class DamageLineTests
{
    private static Func<int, int, bool> Walls(params (int X, int Y)[] tiles)
    {
        var set = new HashSet<(int, int)>(tiles);
        return (x, y) => set.Contains((x, y));
    }

    [Fact]
    public void TouchingTiles_AlwaysHit() => Assert.True(SwingMath.HasDamageLine(5, 5, 5, 6, (_, _) => true));

    [Fact]
    public void OpenGround_Hits() => Assert.True(SwingMath.HasDamageLine(5, 5, 7, 6, Walls()));

    [Fact]
    public void WallBetween_Blocks() => Assert.False(SwingMath.HasDamageLine(5, 5, 7, 5, Walls((6, 5))));

    [Fact]
    public void MonsterInsideAWall_IsBlocked() => Assert.False(SwingMath.HasDamageLine(5, 5, 7, 5, Walls((7, 5))));

    [Fact]
    public void EitherSteppedLineWillDo()
    {
        // Diagonal neighbour: one line goes right then down, the other down then right. Block only the first.
        Assert.True(SwingMath.HasDamageLine(5, 5, 6, 6, Walls((6, 5))));
        Assert.True(SwingMath.HasDamageLine(5, 5, 6, 6, Walls((5, 6))));
        Assert.False(SwingMath.HasDamageLine(5, 5, 6, 6, Walls((6, 5), (5, 6))));
    }
}
