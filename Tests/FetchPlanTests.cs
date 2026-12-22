using System.Linq;
using Junimotone.Core;
using Xunit;

namespace Junimotone.Tests;

public class FetchPlanTests
{
    private static FetchRow Seed(string id, int available, int held = 0, bool raised = false, bool late = false, bool no = false) =>
        new() { Id = id, Name = id, Kind = FetchKind.Seed, Available = available, Held = held, Raised = raised, Late = late, TurnedDown = no };

    private static FetchRow Fert(string id, int available, int held = 0) =>
        new() { Id = id, Name = id, Kind = FetchKind.Fertilizer, Available = available, Held = held };

    private static FetchRow Tool(string id) => new() { Id = id, Name = id, Kind = FetchKind.Tool, Available = 1 };

    private static FetchRow Placed(string id, int available, int need, bool no = false) =>
        new() { Id = id, Name = id, Kind = FetchKind.Placed, Available = available, Need = need, TurnedDown = no };

    private static FetchList List(int soil, params FetchRow[] rows)
    {
        var list = new FetchList { Soil = soil, TrellisSoil = (soil + 1) / 2, FreeSlots = 10 };
        list.Rows.AddRange(rows);
        return list;
    }

    private static int[] Takes(FetchList list) => list.Rows.Select(row => row.Take).ToArray();

    [Fact]
    public void TakesOnlyAsManySeedsAsThereIsSoilFor()
    {
        FetchList list = List(40, Seed("parsnip", 120));
        list.Suggest();
        Assert.Equal(new[] { 40 }, Takes(list));
        Assert.True(list.TakesAnything);
    }

    /*********
    ** Several places, one list
    *********/
    [Fact]
    public void OnePlaceIsItsOwnList()
    {
        FetchList only = List(4, Seed("a", 10));
        Assert.Same(only, FetchList.Together(new[] { only }));
    }

    [Fact]
    public void WhatSeveralPlacesNeedIsAddedUp()
    {
        FetchList whole = FetchList.Together(new[] { List(4, Seed("a", 100), Placed("s", 9, 2)), List(6, Seed("a", 100), Placed("s", 9, 3)) });
        whole.Suggest();
        Assert.Equal(new[] { ("a", 10), ("s", 5) }, whole.Rows.Select(row => (row.Id, row.Take)));
    }

    [Fact]
    public void WhatOnePlaceTakesIsNotThereForTheNext()
    {
        FetchList whole = FetchList.Together(new[] { List(4, Seed("a", 7), Placed("s", 3, 2)), List(6, Seed("a", 7), Placed("s", 3, 2)) });
        whole.Suggest();
        Assert.Equal(new[] { 7, 3 }, Takes(whole));
    }

    [Fact]
    public void ASeedIsOnlyCountedForSoilItGrowsIn()
    {
        // "b" only grows in the greenhouse, which has 3 tiles; "a" grows in both.
        FetchList whole = FetchList.Together(new[] { List(10, Seed("a", 4)), List(3, Seed("a", 4), Seed("b", 50)) });
        whole.Suggest();
        Assert.Equal(new[] { ("b", 3), ("a", 4) }, whole.Rows.Select(row => (row.Id, row.Take)));
    }

    [Fact]
    public void ATooLateSeedIsTakenForTheGreenhouseOnly()
    {
        FetchList whole = FetchList.Together(new[] { List(10, Seed("a", 50, late: true)), List(3, Seed("a", 50)) });
        whole.Suggest();
        Assert.False(whole.Rows[0].Late);
        Assert.Equal(new[] { 3 }, Takes(whole));
    }

    [Fact]
    public void AToolTwoPlacesNeedIsTakenOnce()
    {
        FetchList whole = FetchList.Together(new[] { List(0, Tool("hoe")), List(0, Tool("hoe")) });
        whole.Suggest();
        Assert.Equal(new[] { 1 }, Takes(whole));
    }

    [Fact]
    public void ThingsTakenForTwoPlacesShareASlot()
    {
        FetchList first = List(4, Seed("a", 100)), second = List(6, Seed("a", 100), Placed("s", 9, 1));
        first.FreeSlots = second.FreeSlots = 1;
        FetchList whole = FetchList.Together(new[] { first, second });
        whole.Suggest();
        Assert.Equal(new[] { 10, 0 }, Takes(whole));
        Assert.True(whole.Rows[1].NoSlot);
    }

    [Fact]
    public void HeldFertilizerIsSpentPlaceByPlace()
    {
        FetchList first = List(4, Seed("a", 100), Fert("f", 50)), second = List(6, Seed("a", 100), Fert("f", 50));
        first.FertilizerHeld = second.FertilizerHeld = 5;
        FetchList whole = FetchList.Together(new[] { first, second });
        whole.Suggest();
        Assert.Equal(new[] { 10, 5 }, Takes(whole));
    }

    [Fact]
    public void UntickingOneIsCountedInEveryPlace()
    {
        FetchList whole = FetchList.Together(new[] { List(4, Seed("a", 100), Seed("b", 60)), List(6, Seed("a", 100), Seed("b", 60)) });
        whole.Suggest();
        whole.Rows[0].Ticked = false;
        whole.Rows[1].Ticked = true;
        whole.Recount();
        Assert.Equal(new[] { 0, 10 }, Takes(whole));
    }

    [Fact]
    public void SprinklersAreTakenForThePlacesThereAre()
    {
        FetchList list = List(0, Placed("sprinkler", 30, 4), Placed("scarecrow", 1, 2));
        list.Suggest();
        Assert.Equal(new[] { 4, 1 }, Takes(list));
        Assert.True(list.TakesAnything);
    }

    [Fact]
    public void SprinklersSaidNoToAreNotSuggestedAgain()
    {
        FetchList list = List(0, Placed("sprinkler", 30, 4, no: true));
        list.Suggest();
        Assert.False(list.TakesAnything);
    }

    [Fact]
    public void SprinklersTakeNothingFromTheSeedsShare()
    {
        FetchList list = List(8, Seed("parsnip", 20), Placed("sprinkler", 3, 1));
        list.Suggest();
        Assert.Equal(new[] { 8, 1 }, Takes(list));
    }

    [Fact]
    public void WithOneFreeSlotSeedsComeBeforeSprinklers()
    {
        FetchList list = List(8, Placed("sprinkler", 3, 1), Seed("parsnip", 20));
        list.FreeSlots = 1;
        list.Suggest();
        Assert.Equal(new[] { 0, 8 }, Takes(list));
    }

    [Fact]
    public void SeedsInTheBackpackCountFirst()
    {
        FetchList list = List(40, Seed("parsnip", 120));
        list.SeedsHeld = 30;
        list.Suggest();
        Assert.Equal(new[] { 10 }, Takes(list));
    }

    [Fact]
    public void NothingToOfferWhenTheBackpackHasEnough()
    {
        FetchList list = List(40, Seed("parsnip", 120), Fert("basic", 50));
        list.SeedsHeld = 40;
        list.FertilizerHeld = 40;
        list.Suggest();
        Assert.False(list.TakesAnything);
        Assert.All(list.Rows, row => Assert.False(row.Ticked));
    }

    [Fact]
    public void SuggestsAsFewKindsAsCoverIt()
    {
        FetchList list = List(40, Seed("a", 10), Seed("b", 60), Seed("c", 50));
        list.Suggest();
        Assert.Equal(new[] { 0, 40, 0 }, Takes(list));
        Assert.Equal(new[] { false, true, false }, list.Rows.Select(row => row.Ticked));
    }

    [Fact]
    public void SuggestsMoreKindsWhenOneIsNotEnough()
    {
        FetchList list = List(40, Seed("a", 10), Seed("b", 25), Seed("c", 5));
        list.Suggest();
        Assert.Equal(new[] { 10, 25, 5 }, Takes(list));
    }

    [Fact]
    public void PrefersTheKindTheBackpackAlreadyHas()
    {
        FetchList list = List(20, Seed("a", 100), Seed("b", 30, held: 5));
        list.SeedsHeld = 5;
        list.Suggest();
        Assert.Equal(new[] { 0, 15 }, Takes(list));
    }

    [Fact]
    public void TickedKindsShareTheSoilEvenly()
    {
        FetchList list = List(41, Seed("a", 100), Seed("b", 100));
        foreach (FetchRow row in list.Rows)
            row.Ticked = true;
        list.Recount();
        Assert.Equal(41, Takes(list).Sum());
        Assert.True(System.Math.Abs(list.Rows[0].Take - list.Rows[1].Take) <= 1);
    }

    [Fact]
    public void WhatOneKindIsShortOfGoesToTheOthers()
    {
        FetchList list = List(30, Seed("a", 4), Seed("b", 100));
        foreach (FetchRow row in list.Rows)
            row.Ticked = true;
        list.Recount();
        Assert.Equal(new[] { 4, 26 }, Takes(list));
    }

    [Fact]
    public void UntickingOneGivesItsShareToTheRest()
    {
        FetchList list = List(30, Seed("a", 100), Seed("b", 100));
        foreach (FetchRow row in list.Rows)
            row.Ticked = true;
        list.Recount();
        list.Rows[0].Ticked = false;
        list.Recount();
        Assert.Equal(new[] { 0, 30 }, Takes(list));
    }

    [Fact]
    public void TrellisSeedsOnlyForEveryOtherRow()
    {
        FetchList list = List(25, Seed("bean", 100, raised: true));
        list.TrellisSoil = 15;
        list.Suggest();
        Assert.Equal(new[] { 15 }, Takes(list));
    }

    [Fact]
    public void AnotherKindFillsTheRowsBetweenTrellises()
    {
        FetchList list = List(25, Seed("bean", 100, raised: true), Seed("parsnip", 50));
        list.TrellisSoil = 15;
        list.Suggest();
        Assert.Equal(25, Takes(list).Sum());
        Assert.InRange(list.Rows[0].Take, 1, 15);
    }

    [Fact]
    public void SeedsThatMayNotRipenAreListedButNotSuggested()
    {
        FetchList list = List(10, Seed("cauliflower", 50, late: true), Seed("parsnip", 4));
        list.Suggest();
        Assert.Equal(new[] { 0, 4 }, Takes(list));
        list.Rows[0].Ticked = true;
        list.Recount();
        Assert.Equal(10, Takes(list).Sum());
    }

    [Fact]
    public void WhatWasTurnedDownTodayIsNotSuggestedAgain()
    {
        FetchList list = List(10, Seed("parsnip", 50, no: true));
        list.Suggest();
        Assert.False(list.TakesAnything);
    }

    [Fact]
    public void FertilizerForWhatWillBePlanted()
    {
        FetchList list = List(40, Seed("parsnip", 12), Fert("basic", 100));
        list.Suggest();
        Assert.Equal(new[] { 12, 12 }, Takes(list));
        // Without the seeds there's nothing to fertilize.
        list.Rows[0].Ticked = false;
        list.Recount();
        Assert.Equal(new[] { 0, 0 }, Takes(list));
    }

    [Fact]
    public void FertilizerLessWhatIsHeldAndWhatIsDown()
    {
        FetchList list = List(40, Fert("basic", 100));
        list.SeedsHeld = 60;
        list.FertilizerHeld = 5;
        list.Fertilized = 8;
        list.Suggest();
        Assert.Equal(new[] { 27 }, Takes(list));
    }

    [Fact]
    public void ToolsComeOneEachAndTakeTheirSlotsFirst()
    {
        FetchList list = List(10, Seed("parsnip", 50), Tool("can"), Tool("hoe"));
        list.FreeSlots = 2;
        list.Suggest();
        Assert.Equal(new[] { 0, 1, 1 }, Takes(list));
        list.Rows[0].Ticked = true;
        list.Recount();
        Assert.True(list.Rows[0].NoSlot);
    }

    [Fact]
    public void SeedsTheBackpackHasNeedNoSlot()
    {
        FetchList list = List(10, Seed("parsnip", 50, held: 2));
        list.SeedsHeld = 2;
        list.FreeSlots = 0;
        list.Suggest();
        Assert.Equal(new[] { 8 }, Takes(list));
        Assert.False(list.Rows[0].NoSlot);
    }

    [Fact]
    public void AFullBackpackIsNotAskedToTakeAnything()
    {
        FetchList list = List(10, Seed("parsnip", 50), Tool("can"));
        list.FreeSlots = 0;
        list.Suggest();
        Assert.False(list.TakesAnything);
    }

    [Fact]
    public void NextChestIsTheOneThatFinishesTheMost()
    {
        int[] wanted = { 40, 1 };
        var stock = new[] { new[] { 10, 0 }, new[] { 50, 1 }, new[] { 0, 1 } };
        Assert.Equal(1, FetchList.NextChest(wanted, stock, new[] { 1f, 9f, 2f }));
    }

    [Fact]
    public void BetweenEqualChestsTheNearest()
    {
        int[] wanted = { 5 };
        var stock = new[] { new[] { 9 }, new[] { 9 }, new[] { 9 } };
        Assert.Equal(2, FetchList.NextChest(wanted, stock, new[] { 5f, float.PositiveInfinity, 2f }));
    }

    [Fact]
    public void NoChestWhenNothingIsLeftToWant()
    {
        var stock = new[] { new[] { 9, 0 } };
        Assert.Equal(-1, FetchList.NextChest(new[] { 0, 3 }, stock, new[] { 1f }));
        Assert.Equal(-1, FetchList.NextChest(new[] { 3, 3 }, stock, new[] { float.PositiveInfinity }));
    }

    [Theory]
    [InlineData(4, 24, 0, false)]    // parsnips on the 24th are ripe on the 28th
    [InlineData(4, 25, 0, true)]
    [InlineData(12, 25, 1, false)]   // a crop that also grows next season has 28 days more
    [InlineData(28, 1, 0, true)]
    public void RipensInTime(int days, int today, int seasonsAhead, bool late) =>
        Assert.Equal(late, FetchList.MayNotRipen(days, today, seasonsAhead));
}
