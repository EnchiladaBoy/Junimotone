using System;
using System.Collections.Generic;
using StardewAssist.Core;
using Xunit;

namespace Tests;

public class TimeToContactTests
{
    // The player's hitbox in Stardew is 64x32; a typical monster is about 64x64.
    private static readonly Box Player = new(0, 0, 64, 32);

    [Fact]
    public void OverlappingNow_IsZero() =>
        Assert.Equal(0f, CombatMath.TimeToContact(Player, default, new Box(40, 10, 64, 64), default, 10));

    [Fact]
    public void ApproachingHeadOn_ReportsArrivalTime()
    {
        // Monster 100 px to the right (gap of 36 px), closing at 4 px/tick: touches after 9 ticks.
        float? t = CombatMath.TimeToContact(Player, default, new Box(100, 0, 64, 64), new Vec(-4, 0), 20);
        Assert.NotNull(t);
        Assert.Equal(9f, t!.Value, 3);
    }

    [Fact]
    public void BeyondHorizon_IsNull() =>
        Assert.Null(CombatMath.TimeToContact(Player, default, new Box(100, 0, 64, 64), new Vec(-4, 0), 8));

    [Fact]
    public void PassingBy_IsNull() =>
        Assert.Null(CombatMath.TimeToContact(Player, default, new Box(100, 80, 64, 64), new Vec(-4, 0), 60));

    [Fact]
    public void MovingAway_IsNull() =>
        Assert.Null(CombatMath.TimeToContact(Player, default, new Box(100, 0, 64, 64), new Vec(4, 0), 60));

    [Fact]
    public void PlayerWalkingIntoStillMonster_Counts()
    {
        float? t = CombatMath.TimeToContact(Player, new Vec(0, 5), new Box(0, 82, 64, 64), default, 20);
        Assert.NotNull(t);
        Assert.Equal(10f, t!.Value, 3);
    }

    [Fact]
    public void JustTouchingEdges_IsNotContact() =>
        // XNA's Rectangle.Intersects treats shared edges as not overlapping.
        Assert.Null(CombatMath.TimeToContact(Player, default, new Box(64, 0, 64, 64), default, 10));
}

public class InterceptTests
{
    [Fact]
    public void StillTarget_AimsStraightAtIt()
    {
        Vec aim = CombatMath.Intercept(new Vec(0, 0), new Vec(300, 400), default, 20, out float t);
        Assert.Equal(300f, aim.X, 3);
        Assert.Equal(400f, aim.Y, 3);
        Assert.Equal(25f, t, 3);
    }

    [Theory]
    [InlineData(400, 0, 0, 3)]
    [InlineData(400, 0, 0, -6)]
    [InlineData(200, 300, -4, 2)]
    [InlineData(-300, 100, 5, 5)]
    [InlineData(50, -500, 8, 0)]
    public void MovingTarget_ShotMeetsIt(float x, float y, float vx, float vy)
    {
        Vec origin = new(10, 20);
        Vec target = new(x, y);
        Vec velocity = new(vx, vy);
        const float speed = 19.5f;
        Vec aim = CombatMath.Intercept(origin, target, velocity, speed, out float t);
        Vec shot = origin + (aim - origin).Normalized() * (speed * t);
        Vec where = target + velocity * t;
        Assert.True((shot - where).Length < 0.5f, $"missed by {(shot - where).Length} px");
    }

    [Fact]
    public void TargetFasterThanShotRunningAway_AimsAtCurrentPosition()
    {
        Vec aim = CombatMath.Intercept(default, new Vec(100, 0), new Vec(30, 0), 19.5f, out _);
        Assert.Equal(new Vec(100, 0), aim);
    }
}

public class TargetPickingTests
{
    private static Target At(float cx, float cy) => new(new Box(cx - 32, cy - 32, 64, 64), default);

    [Fact]
    public void PicksMonsterClosestToAimLine()
    {
        var targets = new List<Target> { At(300, 200), At(320, 10), At(-300, 0) };
        Assert.Equal(1, CombatMath.PickAimTarget(default, new Vec(1, 0), targets, 640, 60));
    }

    [Fact]
    public void IgnoresMonstersOutsideConeOrRange()
    {
        var targets = new List<Target> { At(0, 300), At(900, 0) };
        Assert.Equal(-1, CombatMath.PickAimTarget(default, new Vec(1, 0), targets, 640, 60));
    }

    [Fact]
    public void ZeroAim_LocksNothing() =>
        Assert.Equal(-1, CombatMath.PickAimTarget(default, default, new List<Target> { At(100, 0) }, 640, 60));
}
