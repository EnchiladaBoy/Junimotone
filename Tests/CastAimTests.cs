using System;
using Junimotone.Core;
using Xunit;

namespace Tests;

public class CastAimTests
{
    private const int Up = 0, Right = 1, Down = 2, Left = 3;

    /// <summary>The middle of tile (10, 10), where a player standing on that tile has their standing pixel.</summary>
    private static readonly Vec Standing = new(10 * 64 + 32, 10 * 64 + 32);

    /// <summary>Score landing pixels by the tile they're in.</summary>
    private static Func<Vec, int> Tiles(Func<int, int, int> tile) =>
        landing => tile((int)MathF.Floor(landing.X / 64f), (int)MathF.Floor(landing.Y / 64f));

    private static int TileX(Vec v) => (int)MathF.Floor(v.X / 64f);

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(3, 1)]
    [InlineData(4, 2)]
    [InlineData(7, 2)]
    [InlineData(8, 3)]
    [InlineData(10, 3)]
    [InlineData(14, 3)]
    [InlineData(15, 4)]
    public void AddedDistance_FollowsFishingLevel(int level, int added) =>
        Assert.Equal(added, CastAim.AddedDistance(level));

    [Fact]
    public void Landing_MatchesTheGameFormula()
    {
        // Fishing level 10 adds 3 tiles: sideways casts reach 7 tiles less 8 px, up and down casts reach 6 tiles.
        Assert.Equal(new Vec(Standing.X + 440, Standing.Y), CastAim.Landing(Standing, Right, 1f, 3));
        Assert.Equal(new Vec(Standing.X - 440, Standing.Y), CastAim.Landing(Standing, Left, 1f, 3));
        Assert.Equal(new Vec(Standing.X, Standing.Y - 384), CastAim.Landing(Standing, Up, 1f, 3));
        Assert.Equal(new Vec(Standing.X, Standing.Y + 384), CastAim.Landing(Standing, Down, 1f, 3));
        // The weakest cast still goes two tiles.
        Assert.Equal(new Vec(Standing.X + 120, Standing.Y), CastAim.Landing(Standing, Right, 0.01f, 3));
        Assert.Equal(new Vec(Standing.X, Standing.Y + 128), CastAim.Landing(Standing, Down, 0.01f, 3));
    }

    [Fact]
    public void BestPower_OpenWater_IsFullPower()
    {
        CastChoice cast = CastAim.BestPower(Standing, Right, 3, Tiles((x, _) => x >= 12 ? 1 : 0));
        Assert.Equal(new CastChoice(Right, 1f, 1), cast);
    }

    [Fact]
    public void BestPower_NarrowWater_StopsShortOfTheFarBank()
    {
        // One tile of water, three tiles to the right. Full power would fly over it.
        CastChoice cast = CastAim.BestPower(Standing, Right, 3, Tiles((x, _) => x == 13 ? 1 : 0));
        Assert.Equal(1, cast.Score);
        Assert.InRange(cast.Power, 0.38f, 0.51f);
        // The meter moves in steps, so it must still be in the water half a step either way.
        Assert.Equal(13, TileX(CastAim.Landing(Standing, Right, cast.Power + CastAim.PowerPerTick / 2f, 3)));
        Assert.Equal(13, TileX(CastAim.Landing(Standing, Right, cast.Power - CastAim.PowerPerTick / 2f, 3)));
    }

    [Fact]
    public void BestPower_PrefersDeeperWater_ThenTheLongerCast()
    {
        // Water from tile 12 to 17, deepest in the middle (tiles 14 and 15).
        int[] depth = { 1, 2, 3, 3, 2, 1 };
        CastChoice cast = CastAim.BestPower(Standing, Right, 3, Tiles((x, _) => x is >= 12 and <= 17 ? depth[x - 12] : 0));
        Assert.Equal(3, cast.Score);
        Assert.Equal(15, TileX(CastAim.Landing(Standing, Right, cast.Power, 3)));
    }

    [Fact]
    public void BestPower_NoWater_IsAnOrdinaryFullPowerCast()
    {
        CastChoice cast = CastAim.BestPower(Standing, Down, 3, Tiles((_, _) => 0));
        Assert.Equal(new CastChoice(Down, 1f, 0), cast);
    }

    [Fact]
    public void BestDirection_TurnsToTheOnlyWater()
    {
        Func<Vec, int> waterToTheLeft = Tiles((x, _) => x <= 8 ? 1 : 0);
        foreach (int facing in new[] { Up, Right, Down, Left })
        {
            CastChoice cast = CastAim.BestDirection(Standing, facing, 0, waterToTheLeft);
            Assert.Equal(Left, cast.Direction);
            Assert.Equal(1, cast.Score);
        }
    }

    [Fact]
    public void BestDirection_KeepsYourFacing_WhenItIsAsGoodAsAnyOther()
    {
        Func<Vec, int> waterAllRound = Tiles((x, y) => Math.Abs(x - 10) >= 2 || Math.Abs(y - 10) >= 2 ? 1 : 0);
        foreach (int facing in new[] { Up, Right, Down, Left })
            Assert.Equal(facing, CastAim.BestDirection(Standing, facing, 0, waterAllRound).Direction);
    }

    [Fact]
    public void BestDirection_TurnsRound_ForDeeperWater()
    {
        // Shallow water below, deeper water above.
        Func<Vec, int> water = Tiles((_, y) => y >= 12 ? 2 : y <= 8 ? 4 : 0);
        CastChoice cast = CastAim.BestDirection(Standing, Down, 0, water);
        Assert.Equal(Up, cast.Direction);
        Assert.Equal(4, cast.Score);
    }

    [Fact]
    public void BestDirection_BubblesBeatDeepWater()
    {
        // Deep water ahead (down); bubbles on one tile to the right.
        Func<Vec, int> water = Tiles((x, y) => x == 13 && y == 10 ? 101 : y >= 12 ? 6 : 0);
        CastChoice cast = CastAim.BestDirection(Standing, Down, 0, water);
        Assert.Equal(Right, cast.Direction);
        Assert.Equal(101, cast.Score);
        Assert.Equal(13, TileX(CastAim.Landing(Standing, Right, cast.Power, 0)));
    }

    [Fact]
    public void BestDirection_PrefersAQuarterTurn_ToTurningRightRound()
    {
        // Facing up at dry land, with equal water to the left and below: turn left, not round.
        Func<Vec, int> leftAndBelow = Tiles((x, y) => x <= 8 || y >= 12 ? 1 : 0);
        Assert.Equal(Left, CastAim.BestDirection(Standing, Up, 0, leftAndBelow).Direction);

        // Facing left at dry land, with water only above: the turn wraps round from 3 to 0.
        Func<Vec, int> above = Tiles((_, y) => y <= 8 ? 1 : 0);
        Assert.Equal(Up, CastAim.BestDirection(Standing, Left, 0, above).Direction);
    }

    [Fact]
    public void BestDirection_NoWaterAnywhere_LeavesYouAsYouAre()
    {
        CastChoice cast = CastAim.BestDirection(Standing, Left, 3, Tiles((_, _) => 0));
        Assert.Equal(new CastChoice(Left, 1f, 0), cast);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void QuickestPower_WaterTwoTilesOut_IsNoPowerAtAll(int added)
    {
        // The shortest cast there is lands two tiles out, whatever the Fishing level: no need to wait for the meter.
        CastChoice cast = CastAim.QuickestPower(Standing, Right, added, Tiles((x, _) => x >= 11 ? 1 : 0));
        Assert.Equal(new CastChoice(Right, 0f, 1), cast);
        Assert.Equal(12, TileX(CastAim.Landing(Standing, Right, 0f, added)));
    }

    [Fact]
    public void QuickestPower_WaterFurtherOut_IsJustEnoughToReachIt()
    {
        // Dry land for three tiles, then water: the least power that clears the bank, half a step either way.
        CastChoice cast = CastAim.QuickestPower(Standing, Right, 3, Tiles((x, _) => x >= 14 ? 1 : 0));
        Assert.Equal(1, cast.Score);
        Assert.Equal(14, TileX(CastAim.Landing(Standing, Right, cast.Power - CastAim.PowerPerTick / 2f, 3)));
        Assert.Equal(13, TileX(CastAim.Landing(Standing, Right, cast.Power - 0.01f - CastAim.PowerPerTick / 2f, 3)));
        // The best-water cast from here would be full power: this one is much shorter.
        Assert.True(cast.Power < CastAim.BestPower(Standing, Right, 3, Tiles((x, _) => x >= 14 ? 1 : 0)).Power - 0.3f);
    }

    [Fact]
    public void QuickestPower_ShallowWaterNear_IsTakenOverDeepWaterFar()
    {
        CastChoice cast = CastAim.QuickestPower(Standing, Right, 3, Tiles((x, _) => x >= 15 ? 5 : x >= 12 ? 1 : 0));
        Assert.Equal(0f, cast.Power);
        Assert.Equal(1, cast.Score);
    }

    [Fact]
    public void QuickestPower_NoWater_IsAnOrdinaryFullPowerCast()
    {
        Assert.Equal(new CastChoice(Up, 1f, 0), CastAim.QuickestPower(Standing, Up, 3, Tiles((_, _) => 0)));
    }

    [Fact]
    public void QuickestPower_WaterOnlyOneTileWideRightBeside_CantBeReached()
    {
        // One tile of water next to the bank: every cast, the shortest included, flies over it.
        CastChoice cast = CastAim.QuickestPower(Standing, Right, 0, Tiles((x, _) => x == 11 ? 1 : 0));
        Assert.Equal(0, cast.Score);
    }

    [Fact]
    public void QuickestDirection_KeepsYourFacing_WhenWaterIsAsNearAsAnyOtherWay()
    {
        Func<Vec, int> waterAllRound = Tiles((x, y) => Math.Abs(x - 10) >= 2 || Math.Abs(y - 10) >= 2 ? 1 : 0);
        foreach (int facing in new[] { Up, Right, Down, Left })
            Assert.Equal(new CastChoice(facing, 0f, 1), CastAim.QuickestDirection(Standing, facing, 0, waterAllRound));
    }

    [Fact]
    public void QuickestDirection_TurnsToNearerWater()
    {
        // Water four tiles off the way you face, and two tiles off to the left.
        Func<Vec, int> water = Tiles((x, y) => (y == 10 && x >= 14) || (y == 10 && x <= 8) ? 1 : 0);
        CastChoice cast = CastAim.QuickestDirection(Standing, Right, 3, water);
        Assert.Equal(Left, cast.Direction);
        Assert.Equal(0f, cast.Power);
    }

    [Fact]
    public void QuickestDirection_TurnsToTheOnlyWater_AndLeavesYouAsYouAreWithNone()
    {
        Func<Vec, int> below = Tiles((_, y) => y >= 12 ? 1 : 0);
        Assert.Equal(Down, CastAim.QuickestDirection(Standing, Up, 0, below).Direction);
        Assert.Equal(new CastChoice(Left, 1f, 0), CastAim.QuickestDirection(Standing, Left, 3, Tiles((_, _) => 0)));
    }
}
