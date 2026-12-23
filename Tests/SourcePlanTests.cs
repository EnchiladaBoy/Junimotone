using System.Collections.Generic;
using System.Linq;
using Junimotone.Core;
using Xunit;

namespace Tests;

/// <summary>Where to get an item from: which places, in what order, how many from each.</summary>
public class SourcePlanTests
{
    private static string Text(List<SourceStop> stops) => string.Join(", ", stops.Select(stop => $"{stop.Index}x{stop.Count}"));

    [Fact]
    public void ChestsComeFirstThenWhatIsFreeThenShopsThenWork()
    {
        var offers = new[]
        {
            new Offer(SourceKind.Mine, SourcePlan.NoEnd, 1), new Offer(SourceKind.Fish, SourcePlan.NoEnd, 1), new Offer(SourceKind.Shop, SourcePlan.NoEnd, 1, 10),
            new Offer(SourceKind.Tree, 9, 1), new Offer(SourceKind.Crop, 9, 1), new Offer(SourceKind.Machine, 9, 1),
            new Offer(SourceKind.Lying, 9, 1), new Offer(SourceKind.Lost, 9, 1), new Offer(SourceKind.Chest, 9, 500),
        };
        Assert.Equal(new[] { 8, 7, 6, 5, 4, 3, 2, 1, 0 }, SourcePlan.Order(offers, 1));
    }

    [Fact]
    public void OneChestWithEnoughBeatsANearerOneWithout()
    {
        var offers = new[] { new Offer(SourceKind.Chest, 3, 5), new Offer(SourceKind.Chest, 20, 60), new Offer(SourceKind.Chest, 20, 40) };
        Assert.Equal("2x10", Text(SourcePlan.Plan(10, offers, 0)));
        Assert.Equal("0x3", Text(SourcePlan.Plan(3, offers, 0)));
    }

    [Fact]
    public void SeveralPlacesTogether()
    {
        var offers = new[] { new Offer(SourceKind.Chest, 3, 5), new Offer(SourceKind.Chest, 4, 60), new Offer(SourceKind.Shop, SourcePlan.NoEnd, 100, 20) };
        // (After the first 3 the other chest hasn't got enough either: nearest first, then the shop for the rest.)
        Assert.Equal("0x3, 1x4, 2x3", Text(SourcePlan.Plan(10, offers, 1000)));
        // Once only 4 are missing, the chest that has 4 is as good as any.
        Assert.Equal("1x4", Text(SourcePlan.Plan(4, offers, 1000)));
    }

    [Fact]
    public void ShopsSellWhatTheMoneyCoversCheapestFirst()
    {
        var offers = new[] { new Offer(SourceKind.Shop, SourcePlan.NoEnd, 1, 50), new Offer(SourceKind.Shop, 5, 99, 20) };
        Assert.Equal("1x5, 0x5", Text(SourcePlan.Plan(10, offers, 1000)));
        Assert.Equal("1x5, 0x1", Text(SourcePlan.Plan(10, offers, 160)));
        Assert.Equal("1x4", Text(SourcePlan.Plan(10, offers, 99)));
        Assert.Equal("", Text(SourcePlan.Plan(10, offers, 19)));
        Assert.Equal("", Text(SourcePlan.Plan(10, offers, -5)));
    }

    [Fact]
    public void NoBuyingWithoutLeave()
    {
        var offers = new[] { new Offer(SourceKind.Shop, SourcePlan.NoEnd, 1, 1), new Offer(SourceKind.Chest, 2, 1), new Offer(SourceKind.Mine, SourcePlan.NoEnd, 9) };
        Assert.Equal("1x2, 2x8", Text(SourcePlan.Plan(10, offers, 1000, mayBuy: false)));
    }

    [Fact]
    public void WhatCannotBeUsedNowIsListedLastAndNeverPlanned()
    {
        var offers = new[] { new Offer(SourceKind.Shop, 5, 1, 1, Usable: false), new Offer(SourceKind.Fish, SourcePlan.NoEnd, 9), new Offer(SourceKind.Chest, 0, 1) };
        Assert.Equal(new[] { 1, 0 }, SourcePlan.Order(offers, 1));
        Assert.Equal("1x3", Text(SourcePlan.Plan(3, offers, 100)));
        Assert.Equal("", Text(SourcePlan.Plan(3, offers.Take(1).ToList(), 100)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void NothingMissingNothingPlanned(int missing) =>
        Assert.Empty(SourcePlan.Plan(missing, new[] { new Offer(SourceKind.Chest, 5, 1) }, 100));

    /// <summary>Any mix of offers: a plan never takes more than there is, than is missing, or than the money buys, and only stops short when nothing's left.</summary>
    [Fact]
    public void AnyPlanAddsUp()
    {
        var random = new System.Random(5);
        for (int round = 0; round < 4000; round++)
        {
            var offers = new List<Offer>();
            for (int i = random.Next(0, 9); i > 0; i--)
            {
                var kind = (SourceKind)random.Next(0, 9);
                offers.Add(new Offer(kind, random.Next(0, 5) == 0 ? SourcePlan.NoEnd : random.Next(0, 12), random.Next(1, 200), kind == SourceKind.Shop ? random.Next(0, 90) : 0, random.Next(0, 5) > 0));
            }
            int missing = random.Next(0, 40), money = random.Next(0, 900);
            List<SourceStop> plan = SourcePlan.Plan(missing, offers, money);
            Assert.True(SourcePlan.Covered(plan) <= missing);
            Assert.Equal(plan.Count, plan.Select(stop => stop.Index).Distinct().Count());
            Assert.All(plan, stop => Assert.True(stop.Count > 0 && stop.Count <= offers[stop.Index].Count && offers[stop.Index].Usable));
            long spent = plan.Sum(stop => (long)stop.Count * offers[stop.Index].Price);
            Assert.True(spent <= money);
            if (SourcePlan.Covered(plan) < missing)
            {
                // Everything free is used up, and nothing in a shop can be paid for any more.
                for (int i = 0; i < offers.Count; i++)
                {
                    int left = offers[i].Usable ? offers[i].Count - plan.Where(stop => stop.Index == i).Sum(stop => stop.Count) : 0;
                    Assert.True(left == 0 || (offers[i].Kind == SourceKind.Shop && offers[i].Price > money - spent));
                }
            }
        }
    }
}

/// <summary>Finding an item by what's typed.</summary>
public class NameSearchTests
{
    private static readonly string[] Names = { "Gold Ore", "Gold Bar", "Marigold", "Old Boot", "Fool's Gold", "Gold", "Iron Ore", "Golden Pumpkin" };

    private static string Found(string typed, int most = 99) => string.Join(", ", NameSearch.Find(typed, Names, most).Select(i => Names[i]));

    [Fact]
    public void TheNameItselfThenBeginningsThenWordsThenAnywhere() =>
        Assert.Equal("Gold, Gold Bar, Gold Ore, Golden Pumpkin, Fool's Gold, Marigold", Found("gold"));

    [Fact]
    public void WordsInAnyOrder() => Assert.Equal("Gold Ore", Found("ore gold"));

    [Fact]
    public void NoMoreThanAskedFor() => Assert.Equal("Gold, Gold Bar", Found(" gold ", 2));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("zucchini")]
    public void NothingForNothing(string typed) => Assert.Equal("", Found(typed));
}

/// <summary>What a Community Center bundle still takes, from the game's text for it.</summary>
public class BundleNeedsTests
{
    private const string Crops = "Spring Crops/O 465 20/24 1 0 188 1 0 190 1 0 192 1 0/0/4/0/Frühlingsfrüchte";

    [Fact]
    public void ReadsTheItemsAndTheNameInThePlayersLanguage()
    {
        BundleNeeds bundle = BundleNeeds.Parse(Crops)!;
        Assert.Equal("Frühlingsfrüchte", bundle.Name);
        Assert.Equal(4, bundle.Slots);
        Assert.Equal(new[] { "24", "188", "190", "192" }, bundle.Items.Select(item => item.Id));
        Assert.Equal("Spring Crops", BundleNeeds.Parse("Spring Crops/O 465 20/24 1 0/0/4")!.Name);
    }

    [Fact]
    public void QualityKindsOfItemAndMoney()
    {
        BundleNeeds bundle = BundleNeeds.Parse("Quality Crops/BO 15 1/24 5 2 -5 1 0 -1 2500 2500/6/3/0/x")!;
        Assert.Equal((5, 2, 0), (bundle.Items[0].Count, bundle.Items[0].Quality, bundle.Items[0].Category));
        Assert.Equal(-5, bundle.Items[1].Category);
        Assert.False(bundle.Items[1].IsMoney);
        Assert.True(bundle.Items[2].IsMoney);
    }

    [Fact]
    public void WhatHasBeenHandedInIsntMissing()
    {
        BundleNeeds bundle = BundleNeeds.Parse("Exotic/O 235 5/88 1 0 90 1 0 78 1 0/1/2/0/x")!;
        Assert.Equal(new[] { "88", "78" }, bundle.Missing(new[] { false, true, false }, out int open).Select(item => item.Id));
        Assert.Equal(1, open);
        // Two of the three are enough: with two in, nothing is missing.
        Assert.Empty(bundle.Missing(new[] { true, true, false }, out open));
        Assert.Equal(0, open);
        // (The game keeps three flags to an item: more than there are items is fine, and fewer.)
        Assert.Equal(3, bundle.Missing(new bool[9], out _).Count);
        Assert.Equal(3, bundle.Missing(new bool[0], out _).Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Name/reward")]
    [InlineData("Name/reward//0")]
    [InlineData("Name/reward/24 x 0/0")]
    public void NotABundle(string? text) => Assert.Null(BundleNeeds.Parse(text));
}

/// <summary>When a fish bites, from the game's text for it.</summary>
public class FishFactsTests
{
    [Fact]
    public void HoursWeatherAndLevel()
    {
        FishFacts eel = FishFacts.Parse("Eel/70/smooth/12/80/1600 2600/spring fall/rainy/689 .35 681 .1/3/.55/.1/3/false")!;
        Assert.False(eel.ByPot);
        Assert.Equal((70, 3), (eel.Difficulty, eel.Level));
        Assert.True(eel.BitesIn(rain: true));
        Assert.False(eel.BitesIn(rain: false));
        Assert.False(eel.BitesAt(1550));
        Assert.True(eel.BitesAt(1600));
        Assert.Equal(1600, eel.NextAfter(900));
        Assert.Equal(0, eel.NextAfter(1600));
        Assert.Equal(2600, eel.Until(1700));
    }

    [Fact]
    public void TwoSpellsADay()
    {
        FishFacts fish = FishFacts.Parse("Two/60/mixed/12/80/600 1000 1800 2600/spring/sunny/x/3/.4/.1/0/false")!;
        Assert.True(fish.BitesAt(900));
        Assert.False(fish.BitesAt(1000));
        Assert.Equal(1800, fish.NextAfter(1000));
        Assert.Equal(1000, fish.Until(900));
        Assert.False(fish.BitesIn(rain: true));
    }

    [Fact]
    public void CrabPotsAndNonsense()
    {
        Assert.True(FishFacts.Parse("Lobster/trap/.05/688 .45 689 .35 690 .35/ocean/2/20")!.ByPot);
        Assert.Null(FishFacts.Parse("Eel/70/smooth"));
        Assert.Null(FishFacts.Parse(null));
        Assert.Null(FishFacts.Parse("Eel/x/smooth/12/80/1600 2600/spring fall/rainy/x/3/.55/.1/3/false"));
    }
}

/// <summary>Which floors have what, and where the elevator stops for them.</summary>
public class MineGoodsTests
{
    [Theory]
    [InlineData("(O)378", 0, 0)]       // copper: from the top, whether or not anyone's been down
    [InlineData("(O)378", 120, 0)]
    [InlineData("(O)380", 120, 40)]    // iron starts at 41: the stop just above
    [InlineData("(O)380", 40, 40)]
    [InlineData("(O)380", 37, 35)]     // not there yet, but near enough to walk down
    [InlineData("(O)380", 34, -1)]
    [InlineData("(O)380", 0, -1)]
    [InlineData("(O)384", 119, 80)]
    [InlineData("(O)384", 300, 80)]    // (the Skull Cavern's floors count on from 120)
    [InlineData("(O)384", 60, -1)]
    [InlineData("(O)881", 75, 70)]
    public void TheElevatorStopsJustAboveTheFirstFloorThatHasIt(string item, int deepest, int stop) =>
        Assert.Equal(stop, MineGoods.Elevator(MineGoods.Find(item)!, deepest));

    [Fact]
    public void EveryEntryCanBeHad()
    {
        foreach (string item in MineGoods.All)
        {
            MineGood good = MineGoods.Find(item)!;
            Assert.InRange(good.From, 1, good.To);
            Assert.InRange(good.To, good.From, 119);
            Assert.True(good.How.Length > 0);
            // The way there starts no deeper than the item does, whatever has been reached.
            for (int deepest = 0; deepest <= 130; deepest++)
                Assert.True(MineGoods.Elevator(good, deepest) < good.From);
            Assert.True(MineGoods.Elevator(good, 120) >= 0);
        }
        Assert.Null(MineGoods.Find("(O)24"));
    }
}
