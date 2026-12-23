using Junimotone.Core;
using Xunit;

namespace Junimotone.Tests;

public class DayPlanTests
{
    private static readonly Leg[] Day =
    {
        new(900, "SeedShop", 60),      // a 60-tile walk: about 50 minutes
        new(1300, "Town", 20),
        new(1700, "Saloon", 26),
        new(2200, "Home", 40),
    };

    [Fact]
    public void BeforeTheFirstWalk_TheyAreAtHome() =>
        Assert.Equal(new Whereabout("Home", null), DayPlan.At(Day, "Home", 830));

    [Fact]
    public void OnTheWay_SaysWhereTheyLeftAndWhereTheyAreGoing()
    {
        Assert.Equal(new Whereabout("Home", "SeedShop"), DayPlan.At(Day, "Home", 900));
        Assert.Equal(new Whereabout("Home", "SeedShop"), DayPlan.At(Day, "Home", 930));
    }

    [Fact]
    public void AfterTheWalk_TheyAreThere()
    {
        Assert.Equal(new Whereabout("SeedShop", null), DayPlan.At(Day, "Home", 1000));
        Assert.Equal(new Whereabout("SeedShop", null), DayPlan.At(Day, "Home", 1250));
    }

    [Fact]
    public void LaterWalks_StartFromTheLastPlace()
    {
        Assert.Equal(new Whereabout("SeedShop", "Town"), DayPlan.At(Day, "Home", 1310));
        Assert.Equal(new Whereabout("Town", null), DayPlan.At(Day, "Home", 1330));
        Assert.Equal(new Whereabout("Saloon", null), DayPlan.At(Day, "Home", 2150));
        Assert.Equal(new Whereabout("Saloon", "Home"), DayPlan.At(Day, "Home", 2210));
        Assert.Equal(new Whereabout("Home", null), DayPlan.At(Day, "Home", 2400));
    }

    [Fact]
    public void AWalkWithinTheSamePlace_IsNotAJourney() =>
        Assert.Equal(new Whereabout("Home", null), DayPlan.At(new[] { new Leg(800, "Home", 30) }, "Home", 810));

    [Fact]
    public void TheOrderOfTheScheduleDoesNotMatter()
    {
        var shuffled = new[] { Day[2], Day[0], Day[3], Day[1] };
        Assert.Equal(DayPlan.At(Day, "Home", 1310), DayPlan.At(shuffled, "Home", 1310));
        Assert.Equal(DayPlan.At(Day, "Home", 1800), DayPlan.At(shuffled, "Home", 1800));
    }

    [Fact]
    public void NoSchedule_MeansHome() =>
        Assert.Equal(new Whereabout("Home", null), DayPlan.At(System.Array.Empty<Leg>(), "Home", 1200));

    [Fact]
    public void WalkTime_IsAboutThirteenTilesPerTenMinutes()
    {
        Assert.Equal(0, DayPlan.WalkMinutes(0));
        Assert.InRange(DayPlan.WalkMinutes(13), 9, 11);
        Assert.InRange(DayPlan.WalkMinutes(130), 98, 101);
    }

    /// <summary>A shopkeeper: at the counter from nine, off to the aisles at five, back in the kitchen at eight.</summary>
    private static readonly Leg[] Keeper = { new(900, "SeedShop", 20, 4, 17), new(1700, "SeedShop", 12, 10, 20), new(2000, "SeedShop", 15, 25, 4) };

    [Theory]
    [InlineData(900, 4, 17, 1700)]
    [InlineData(1650, 4, 17, 1700)]
    [InlineData(1700, 10, 20, 2000)]
    [InlineData(2300, 25, 4, 0)]
    public void WhereSomeoneStays_AndUntilWhen(int time, int x, int y, int until) =>
        Assert.Equal(new Stay("SeedShop", x, y, until), DayPlan.StayAt(Keeper, time));

    [Fact]
    public void BeforeTheFirstWalk_ItIsNotKnownWhereTheyStay() => Assert.Null(DayPlan.StayAt(Keeper, 800));

    [Fact]
    public void AWalkToTheSameTile_IsNotLeavingIt()
    {
        var legs = new[] { new Leg(900, "SeedShop", 20, 4, 17), new Leg(1200, "SeedShop", 0, 4, 17), new Leg(1700, "Saloon", 40, 4, 17) };
        Assert.Equal(1700, DayPlan.LeavesAt(legs, "SeedShop", 4, 17, 1000));
        Assert.Equal(0, DayPlan.LeavesAt(legs, "Saloon", 4, 17, 1800));
    }

    [Fact]
    public void Times_AreHoursAndMinutes()
    {
        Assert.Equal(13 * 60 + 40, DayPlan.Minutes(1340));
        Assert.Equal(24 * 60 + 30, DayPlan.Minutes(2430));
    }
}
