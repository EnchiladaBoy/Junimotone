using Junimotone.Core;
using Xunit;

namespace Junimotone.Tests;

public class HomeRulesTests
{
    [Theory]
    [InlineData(2600, 0, 0)]
    [InlineData(2550, 0, 438)]
    [InlineData(2550, 438, 0)]
    [InlineData(2500, 0, 6 * 438)]
    [InlineData(2350, 0, 13 * 438)]
    [InlineData(2350, 100, 13 * 438 - 100)]
    [InlineData(600, 0, 120 * 438)]
    public void TimeLeftUntilTwo(int time, float into, float left) => Assert.Equal(left, HomeRules.TicksLeft(time, into), 2);

    [Fact]
    public void ALongerTripIsLeftForEarlier()
    {
        // From next door and from the far end of the valley, minute by minute: the far one goes first.
        int First(float trip)
        {
            for (int minute = HomeRules.Minutes(1800); minute < HomeRules.Minutes(2600); minute++)
            {
                float left = (HomeRules.Minutes(2600) - minute) * HomeRules.TenMinutes / 10f;
                if (HomeRules.Judge(left, trip, 30) != HomeCall.Wait)
                    return minute;
            }
            return -1;
        }
        int near = First(300), far = First(6000);
        Assert.InRange(near, HomeRules.Minutes(2510), HomeRules.Minutes(2520));
        Assert.InRange(far - near, -132, -128);
    }

    [Fact]
    public void TheSpareTimeIsStillThereOnArrival()
    {
        // Setting off when told to, after the notice, and taking just as long as was allowed for.
        foreach (int spare in new[] { 10, 30, 60, 180 })
        {
            for (float trip = 100; trip < 9000; trip += 379)
            {
                float left = 60000;
                while (HomeRules.Judge(left, trip, spare) == HomeCall.Wait)
                    left--;
                Assert.Equal(HomeCall.Go, HomeRules.Judge(left, trip, spare));
                float home = left - HomeRules.Notice - trip;
                Assert.InRange(home - spare * HomeRules.TenMinutes / 10f, -1.5f, 0.5f);
            }
        }
    }

    [Fact]
    public void PastTimeThereIsNoNotice()
    {
        Assert.Equal(HomeCall.GoNow, HomeRules.Judge(1000, 900, 30));
        Assert.Equal(HomeCall.GoNow, HomeRules.Judge(1000, 5000, 30));
        Assert.Equal(HomeCall.GoNow, HomeRules.Judge(0, 100, 10));
    }

    [Fact]
    public void NoWayHomeIsAlwaysTooLateOnFoot()
    {
        Assert.True(HomeRules.TooLateOnFoot(5000, float.PositiveInfinity));
        Assert.True(HomeRules.TooLateOnFoot(500, 500));
        Assert.False(HomeRules.TooLateOnFoot(500, 499));
    }

    [Fact]
    public void AMineFloorAddsItsOwnTime()
    {
        float walk = HomeRules.Trip(1000);
        Assert.Equal(1150f, walk, 2);
        Assert.Equal(walk + HomeRules.MineLeast, HomeRules.Trip(1000, 10), 2);
        Assert.Equal(walk + 4000, HomeRules.Trip(1000, 2000), 2);
        Assert.Equal(walk + HomeRules.MineUnknown, HomeRules.Trip(1000, float.PositiveInfinity), 2);
    }

    [Fact]
    public void WalkingSpeedsAreTheGames()
    {
        Assert.Equal(12.12f, HomeRules.TileTicks(5), 2);      // running
        Assert.Equal(30.3f, HomeRules.TileTicks(2), 1);       // exhausted
        Assert.True(HomeRules.TileTicks(6) < HomeRules.TileTicks(5));
    }

    [Fact]
    public void MinutesAreRoundedUp()
    {
        Assert.Equal(1, HomeRules.ToMinutes(1));
        Assert.Equal(10, HomeRules.ToMinutes(438));
        Assert.Equal(11, HomeRules.ToMinutes(439));
    }
}
