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

    /// <summary>The notice, tick by tick, with home getting further away (or not) all the while. How long it lasted, and the minutes to spare once home.</summary>
    private static (int Notice, float Spare) Told(float trip, int spare, bool moving, float awayPerTick)
    {
        float left = 60000;
        while (HomeRules.Judge(left, trip, spare, moving) == HomeCall.Wait)
            left--;
        Assert.Equal(HomeCall.Go, HomeRules.Judge(left, trip, spare, moving));
        int given = 0;
        do
        {
            left--;
            trip += awayPerTick;
        }
        while (HomeRules.NoticeLeft(++given, left, trip, spare) > 0);
        return (given, (left - trip) * 10f / HomeRules.TenMinutes);
    }

    [Fact]
    public void WalkingAwayDuringTheNoticeTakesNothingFromTheTimeToSpare()
    {
        foreach (int spare in new[] { 10, 30, 240 })
        {
            for (float trip = 0; trip < 9000; trip += 379)
            {
                // Straight away from home at full speed, the 15% on top of it: told so much earlier that it's still five seconds.
                (int notice, float kept) = Told(trip, spare, moving: true, awayPerTick: 1.15f);
                Assert.InRange(notice, HomeRules.Notice - 2, HomeRules.Notice);
                Assert.True(kept >= spare - 0.1f, $"{kept} minutes of {spare}");
                // Homeward, or not anywhere: five seconds as well.
                Assert.Equal(HomeRules.Notice, Told(trip + 300, spare, moving: true, awayPerTick: -1.15f).Notice);
                Assert.InRange(Told(trip, spare, moving: false, awayPerTick: 0f).Notice, HomeRules.Notice - 2, HomeRules.Notice);
            }
        }
    }

    [Fact]
    public void TheNoticeIsCutShortWhenHomeGetsFurtherAwayThanReckonedWith()
    {
        // Stood still when told, and then off the wrong way.
        (int notice, float kept) = Told(1000, 30, moving: false, awayPerTick: 1.15f);
        Assert.InRange(notice, 130, 145);
        Assert.True(kept >= 29.9f, $"{kept} minutes");
        // Suddenly somewhere much further off: at once.
        Assert.Equal(0, HomeRules.NoticeLeft(10, 3000, 5000, 30));
        // And never longer than its five seconds, however much time there is.
        Assert.Equal(HomeRules.Notice - 10, HomeRules.NoticeLeft(10, 50000, 500, 30));
        Assert.Equal(0, HomeRules.NoticeLeft(HomeRules.Notice, 50000, 500, 30));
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
