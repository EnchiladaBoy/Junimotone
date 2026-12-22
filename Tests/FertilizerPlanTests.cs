using Junimotone.Core;
using Xunit;

namespace Junimotone.Tests;

public class FertilizerPlanTests
{
    private const string Basic = "(O)368", Quality = "(O)369", Deluxe = "(O)919", Speed = "(O)465", FasterSpeed = "(O)466", HyperSpeed = "(O)918", Retaining = "(O)370", BetterRetaining = "(O)371";
    private static readonly int[] Parsnip = { 1, 1, 1, 1 }, Bean = { 1, 1, 1, 3, 4 }, Cauliflower = { 1, 2, 4, 4, 1 }, Melon = { 1, 2, 3, 3, 3 };

    private static CropOutlook Crop(int[] stages, int daysLeft, int regrow = 0, int stage = 0, int day = 0, bool growing = false, bool sprinkled = false) =>
        new() { Stages = stages, DaysLeft = daysLeft, Regrow = regrow, Stage = stage, Day = day, Growing = growing, Sprinkled = sprinkled };

    [Theory]
    [InlineData(0f, 4)]
    [InlineData(0.1f, 3)]
    [InlineData(0.25f, 3)]
    [InlineData(0.33f, 2)]
    public void SpeedGroTakesDaysOffAsTheGameDoes(float hurry, int days) => Assert.Equal(days, FertilizerPlan.DaysToRipe(Parsnip, 0, 0, hurry));

    [Fact]
    public void WhatsGrownAlreadyCounts()
    {
        Assert.Equal(12, FertilizerPlan.DaysToRipe(Cauliflower, 0, 0, 0f));
        Assert.Equal(7, FertilizerPlan.DaysToRipe(Cauliflower, 2, 2, 0f));
        Assert.Equal(1, FertilizerPlan.DaysToRipe(Cauliflower, 4, 0, 0f));
        // Days saved in stages that are over are lost: of 3, only those off the third and fourth stage help.
        Assert.Equal(5, FertilizerPlan.DaysToRipe(Cauliflower, 2, 2, 0.25f));
    }

    [Fact]
    public void QualityWhenThereIsTimeEnough() =>
        Assert.Equal(Quality, FertilizerPlan.Choose(new[] { Speed, Basic, Retaining, Quality }, Crop(Cauliflower, 20), FertilizerFirst.Best));

    [Fact]
    public void SpeedWhenItWouldntRipenOtherwise()
    {
        // 12 days to grow and 10 left: Speed-Gro (2 days off) is just enough.
        Assert.Equal(Speed, FertilizerPlan.Choose(new[] { Quality, HyperSpeed, Speed }, Crop(Cauliflower, 10), FertilizerFirst.Best));
        // 9 left: it takes the stronger one.
        Assert.Equal(FasterSpeed, FertilizerPlan.Choose(new[] { Quality, Speed, FasterSpeed }, Crop(Cauliflower, 9), FertilizerFirst.Best));
    }

    [Fact]
    public void SpeedForOneMorePicking()
    {
        // Beans: 10 days, then every 3. 26 days left: 6 pickings; with Speed-Gro (1 day off) still 6; with Deluxe Speed-Gro (3 off) 7, and no more with Hyper (4 off).
        Assert.Equal(6, FertilizerPlan.Pickings(Crop(Bean, 26, 3), 0f));
        Assert.Equal(6, FertilizerPlan.Pickings(Crop(Bean, 26, 3), 0.1f));
        Assert.Equal(7, FertilizerPlan.Pickings(Crop(Bean, 26, 3), 0.25f));
        Assert.Equal(FasterSpeed, FertilizerPlan.Choose(new[] { Quality, Speed, HyperSpeed, FasterSpeed }, Crop(Bean, 26, 3), FertilizerFirst.Best));
        Assert.Equal(Quality, FertilizerPlan.Choose(new[] { Quality, Speed }, Crop(Bean, 26, 3), FertilizerFirst.Best));
    }

    [Fact]
    public void NoEndOfSeasonNoHurry() =>
        Assert.Equal(Basic, FertilizerPlan.Choose(new[] { Speed, Basic }, Crop(Bean, -1, 3), FertilizerFirst.Best));

    [Fact]
    public void RetainingSoilOnlyWhereNoSprinklerReaches()
    {
        Assert.Equal(BetterRetaining, FertilizerPlan.Choose(new[] { Retaining, BetterRetaining }, Crop(Melon, 25), FertilizerFirst.Best));
        Assert.Null(FertilizerPlan.Choose(new[] { Retaining, BetterRetaining }, Crop(Melon, 25, sprinkled: true), FertilizerFirst.Best));
    }

    [Fact]
    public void AGrowingCropTakesWhatStillHelpsIt()
    {
        Assert.Null(FertilizerPlan.Choose(new[] { Basic, Quality }, Crop(Cauliflower, 20, stage: 2, growing: true), FertilizerFirst.Best));
        Assert.Equal(Quality, FertilizerPlan.Choose(new[] { Basic, Quality }, Crop(Cauliflower, 20, growing: true), FertilizerFirst.Best));
        Assert.Equal(Deluxe, FertilizerPlan.Choose(new[] { Deluxe, Quality }, Crop(Cauliflower, 20, stage: 2, growing: true), FertilizerFirst.Best));
        Assert.Equal(Speed, FertilizerPlan.Choose(new[] { Speed }, Crop(Cauliflower, 20, stage: 2, growing: true), FertilizerFirst.Best));
        // In its last stage of one day nothing hurries it any more.
        Assert.Null(FertilizerPlan.Choose(new[] { HyperSpeed }, Crop(Cauliflower, 20, stage: 4, growing: true), FertilizerFirst.Best));
    }

    [Theory]
    [InlineData(FertilizerFirst.Quality, Quality)]
    [InlineData(FertilizerFirst.Speed, FasterSpeed)]
    [InlineData(FertilizerFirst.Water, Retaining)]
    public void ThePlayersChoiceComesFirst(FertilizerFirst first, string expected) =>
        Assert.Equal(expected, FertilizerPlan.Choose(new[] { Basic, Retaining, Speed, FasterSpeed, Quality }, Crop(Cauliflower, 20), first));

    [Fact]
    public void AnotherModsFertilizerOnlyBeforePlanting()
    {
        Assert.Equal("(O)Other", FertilizerPlan.Choose(new[] { "(O)Other" }, Crop(Melon, 25), FertilizerFirst.Best));
        Assert.Null(FertilizerPlan.Choose(new[] { "(O)Other" }, Crop(Melon, 25, stage: 1, growing: true), FertilizerFirst.Best));
        Assert.Equal(Basic, FertilizerPlan.Choose(new[] { "(O)Other", Basic }, Crop(Melon, 25), FertilizerFirst.Best));
    }
}
