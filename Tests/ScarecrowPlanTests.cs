using System.Collections.Generic;
using System.Linq;
using Junimotone.Core;
using Xunit;

namespace Junimotone.Tests;

public class ScarecrowPlanTests
{
    private static List<(int X, int Y, int Worth)> Block(int x, int y, int width, int height, int worth = 1)
    {
        var tiles = new List<(int X, int Y, int Worth)>();
        for (int dy = 0; dy < height; dy++)
        {
            for (int dx = 0; dx < width; dx++)
                tiles.Add((x + dx, y + dy, worth));
        }
        return tiles;
    }

    private static List<(int X, int Y, int Cost)> Anywhere(List<(int X, int Y, int Worth)> needs) => needs.Select(n => (n.X, n.Y, 1)).ToList();

    private static int All(List<(int X, int Y, int Worth)> needs) => needs.Sum(n => n.Worth);

    private static int Unguarded(List<(int X, int Y, int Worth)> needs, List<Placing> placed, int radius) =>
        needs.Count(n => !placed.Any(at => ScarecrowPlan.Guards(radius, at.X, at.Y, n.X, n.Y)));

    [Fact]
    public void OneInTheMiddleOfASmallField()
    {
        List<(int X, int Y, int Worth)> needs = Block(0, 0, 9, 9);
        Assert.Equal(new Placing("s", 4, 4), Assert.Single(ScarecrowPlan.Choose(needs, Anywhere(needs), new[] { new ScarecrowStock("s", 9, 5) }, All(needs))));
    }

    [Fact]
    public void AsManyAsABigFieldTakes()
    {
        List<(int X, int Y, int Worth)> needs = Block(0, 0, 30, 20);
        List<Placing> placed = ScarecrowPlan.Choose(needs, Anywhere(needs), new[] { new ScarecrowStock("s", 9, 20) }, All(needs));
        Assert.InRange(placed.Count, 4, 6);
        Assert.True(Unguarded(needs, placed, 9) < 12, $"{Unguarded(needs, placed, 9)} unguarded with {placed.Count}");
    }

    [Fact]
    public void ADeluxeOneDoesTheWorkOfSeveral()
    {
        List<(int X, int Y, int Worth)> needs = Block(0, 0, 22, 22);
        List<Placing> placed = ScarecrowPlan.Choose(needs, Anywhere(needs), new[] { new ScarecrowStock("plain", 9, 9), new ScarecrowStock("deluxe", 17, 1) }, All(needs));
        Assert.Equal("deluxe", Assert.Single(placed).Id);
    }

    [Fact]
    public void StandsWhereNothingGrowsIfThatGuardsAsMuch()
    {
        List<(int X, int Y, int Worth)> needs = Block(0, 0, 6, 6, worth: 3);
        List<(int X, int Y, int Cost)> spots = Anywhere(needs);
        spots.Add((6, 3, 0));
        Assert.Equal(new Placing("s", 6, 3), Assert.Single(ScarecrowPlan.Choose(needs, spots, new[] { new ScarecrowStock("s", 9, 1) }, All(needs))));
    }

    [Fact]
    public void CropsComeBeforeBareGround()
    {
        List<(int X, int Y, int Worth)> needs = Block(0, 0, 9, 9, worth: 1);
        needs.AddRange(Block(40, 0, 9, 9, worth: 3));
        Placing one = Assert.Single(ScarecrowPlan.Choose(needs, Anywhere(needs), new[] { new ScarecrowStock("s", 9, 1) }, All(needs)));
        Assert.InRange(one.X, 40, 48);
    }

    [Fact]
    public void NoneForAFewTilesLeftOver()
    {
        // All but a sliver of it is guarded by the first two.
        List<(int X, int Y, int Worth)> needs = Block(0, 0, 9, 9);
        needs.Add((30, 0, 1));
        List<Placing> placed = ScarecrowPlan.Choose(needs, Anywhere(needs).Where(s => s.X < 20).ToList(), new[] { new ScarecrowStock("s", 9, 5) }, All(needs));
        Assert.Single(placed);
    }

    [Fact]
    public void NothingToGuardNothingPlaced() =>
        Assert.Empty(ScarecrowPlan.Choose(new List<(int, int, int)>(), new List<(int, int, int)> { (0, 0, 0) }, new[] { new ScarecrowStock("s", 9, 5) }, 0));

    [Fact]
    public void TheRadiusItselfIsOutOfReach()
    {
        Assert.True(ScarecrowPlan.Guards(9, 0, 0, 8, 0));
        Assert.False(ScarecrowPlan.Guards(9, 0, 0, 9, 0));
        Assert.True(ScarecrowPlan.Guards(9, 0, 0, 6, 6));
        Assert.False(ScarecrowPlan.Guards(9, 0, 0, 7, 6));
    }
}
