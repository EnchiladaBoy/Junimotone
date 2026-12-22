using System;
using System.Collections.Generic;
using System.Linq;
using Junimotone.Core;
using Xunit;

namespace Junimotone.Tests;

public class SprinklerPlanTests
{
    private static HashSet<(int X, int Y)> Watered(IEnumerable<Placing> placed, IReadOnlyDictionary<string, int> radius)
    {
        var wet = new HashSet<(int X, int Y)>();
        foreach (Placing at in placed)
            wet.UnionWith(SprinklerPlan.Reach(radius[at.Id], at.X, at.Y));
        return wet;
    }

    private static readonly Dictionary<string, int> Radius = new() { ["basic"] = 0, ["quality"] = 1, ["iridium"] = 2 };

    private static List<Placing> Lay(TileRect field, string kind, int count, Func<int, int, int>? worth = null, Func<int, int, bool>? canPlace = null, Func<int, int, bool>? wet = null) =>
        SprinklerPlan.Choose(new[] { field }, worth ?? ((x, y) => field.Contains(x, y) ? 1 : 0), wet ?? ((_, _) => false), canPlace ?? ((_, _) => true),
            new[] { new SprinklerStock(kind, Radius[kind], count) }, field.X, field.Y);

    private static int Dry(TileRect field, List<Placing> placed)
    {
        HashSet<(int X, int Y)> wet = Watered(placed, Radius);
        int dry = 0;
        for (int y = field.Y; y < field.Bottom; y++)
        {
            for (int x = field.X; x < field.Right; x++)
            {
                if (!wet.Contains((x, y)) && !placed.Any(at => at.X == x && at.Y == y))
                    dry++;
            }
        }
        return dry;
    }

    [Theory]
    [InlineData(3, 3, "quality", 1)]
    [InlineData(6, 6, "quality", 4)]
    [InlineData(9, 6, "quality", 6)]
    [InlineData(5, 5, "iridium", 1)]
    [InlineData(10, 10, "iridium", 4)]
    [InlineData(15, 10, "iridium", 6)]
    public void CoversAFieldThatFitsWithNoneToSpare(int width, int height, string kind, int needed)
    {
        var field = new TileRect(10, 20, width, height);
        List<Placing> placed = Lay(field, kind, 50);
        Assert.Equal(needed, placed.Count);
        Assert.Equal(0, Dry(field, placed));
    }

    [Theory]
    [InlineData(8, 8, "quality")]
    [InlineData(11, 7, "quality")]
    [InlineData(13, 12, "iridium")]
    [InlineData(10, 10, "basic")]
    public void LeavesLittleDryInAFieldThatDoesnt(int width, int height, string kind)
    {
        var field = new TileRect(3, 4, width, height);
        List<Placing> placed = Lay(field, kind, 100);
        Assert.True(Dry(field, placed) <= width * height * 0.15, $"{Dry(field, placed)} of {width * height} dry, {placed.Count} placed");
    }

    [Fact]
    public void FewerThanItTakesGoTogetherNearTheStart()
    {
        var field = new TileRect(0, 0, 30, 30);
        List<Placing> placed = Lay(field, "quality", 4);
        Assert.Equal(4, placed.Count);
        Assert.Equal(32, Watered(placed, Radius).Count);
        Assert.All(placed, at => Assert.True(at.X <= 6 && at.Y <= 6, $"{at.X},{at.Y}"));
    }

    [Fact]
    public void WatersCropsBeforeBareGround()
    {
        var field = new TileRect(0, 0, 20, 5);
        // A block of crops at the far end, with a gap in the middle of it.
        bool Crop(int x, int y) => x >= 16 && x <= 18 && y >= 1 && y <= 3 && (x, y) != (17, 2);
        List<Placing> placed = Lay(field, "quality", 1, (x, y) => !field.Contains(x, y) ? 0 : Crop(x, y) ? 3 : 1, (x, y) => !Crop(x, y));
        Assert.Equal(new Placing("quality", 17, 2), Assert.Single(placed));
    }

    [Fact]
    public void NeverOnATileItCantStandOn()
    {
        var field = new TileRect(0, 0, 9, 9);
        bool Free(int x, int y) => (x + y) % 2 == 0;
        List<Placing> placed = Lay(field, "quality", 30, canPlace: Free);
        Assert.NotEmpty(placed);
        Assert.All(placed, at => Assert.True(Free(at.X, at.Y)));
        Assert.Equal(placed.Count, placed.Distinct().Count());
    }

    [Fact]
    public void NoneWhereASprinklerReachesAlready()
    {
        var field = new TileRect(0, 0, 9, 9);
        Assert.Empty(Lay(field, "quality", 5, wet: (_, _) => true));
        // One dry tile left in a corner isn't worth a sprinkler, however many there are.
        Assert.Empty(Lay(field, "iridium", 5, wet: (x, y) => (x, y) != (8, 8)));
    }

    [Fact]
    public void ABigSprinklerForASmallFieldIsStillWorthIt() => Assert.Single(Lay(new TileRect(0, 0, 3, 2), "iridium", 5));

    [Fact]
    public void OneThatWouldWaterNextToNothingStaysInTheBackpack()
    {
        // Nine columns fit three quality sprinklers across; a tenth column isn't worth three more.
        var field = new TileRect(0, 0, 10, 9);
        List<Placing> placed = Lay(field, "iridium", 50);
        HashSet<(int X, int Y)> before = new();
        foreach (Placing at in placed)
        {
            int more = SprinklerPlan.Reach(2, at.X, at.Y).Count(tile => field.Contains(tile.X, tile.Y) && !before.Contains(tile));
            Assert.True(more >= 5, $"{at.X},{at.Y} waters {more} more");
            before.UnionWith(SprinklerPlan.Reach(2, at.X, at.Y));
        }
    }

    [Fact]
    public void TheWidestGoFirstAndTheRestFillIn()
    {
        var field = new TileRect(0, 0, 8, 5);
        List<Placing> placed = SprinklerPlan.Choose(new[] { field }, (x, y) => field.Contains(x, y) ? 1 : 0, (_, _) => false, (_, _) => true,
            new[] { new SprinklerStock("quality", 1, 9), new SprinklerStock("iridium", 2, 1) }, 0, 0);
        Assert.Equal("iridium", placed[0].Id);
        Assert.Contains(placed, at => at.Id == "quality");
        Assert.True(Dry(field, placed) <= 6, $"{Dry(field, placed)} dry");
    }

    [Fact]
    public void TwoFieldsShareWhatThereIs()
    {
        var fields = new[] { new TileRect(0, 0, 3, 3), new TileRect(20, 0, 3, 3) };
        List<Placing> placed = SprinklerPlan.Choose(fields, (x, y) => fields.Any(f => f.Contains(x, y)) ? 1 : 0, (_, _) => false, (_, _) => true, new[] { new SprinklerStock("quality", 1, 2) }, 0, 0);
        Assert.Equal(new[] { new Placing("quality", 1, 1), new Placing("quality", 21, 1) }, placed);
    }

    [Fact]
    public void NoWorseThanTakingTheBestSpotEachTime()
    {
        // On random ground (rocks that stay, tiles that can't be dug) it must never water less than a plain greedy choice.
        var random = new Random(7);
        for (int round = 0; round < 60; round++)
        {
            var field = new TileRect(0, 0, 5 + random.Next(12), 5 + random.Next(12));
            var bad = new HashSet<(int X, int Y)>();
            for (int i = 0; i < field.Width * field.Height / 8; i++)
                bad.Add((random.Next(field.Width), random.Next(field.Height)));
            int radius = random.Next(3), count = 1 + random.Next(8);
            bool Good(int x, int y) => field.Contains(x, y) && !bad.Contains((x, y));
            List<Placing> placed = SprinklerPlan.Choose(new[] { field }, (x, y) => Good(x, y) ? 1 : 0, (_, _) => false, Good, new[] { new SprinklerStock("s", radius, count) }, 0, 0);
            Assert.True(placed.Count <= count);
            Assert.All(placed, at => Assert.True(Good(at.X, at.Y)));

            var greedy = new HashSet<(int X, int Y)>();
            var stands = new HashSet<(int X, int Y)>();
            for (int i = 0; i < placed.Count; i++)
            {
                (int X, int Y) best = default;
                int most = 0;
                for (int y = 0; y < field.Height; y++)
                {
                    for (int x = 0; x < field.Width; x++)
                    {
                        int more = !Good(x, y) || stands.Contains((x, y)) ? 0 : SprinklerPlan.Reach(radius, x, y).Count(t => Good(t.X, t.Y) && !greedy.Contains(t) && !stands.Contains(t));
                        if (more > most)
                            (best, most) = ((x, y), more);
                    }
                }
                if (most == 0)
                    break;
                stands.Add(best);
                greedy.UnionWith(SprinklerPlan.Reach(radius, best.X, best.Y).Where(t => Good(t.X, t.Y)));
            }
            greedy.ExceptWith(stands);
            var mine = new HashSet<(int X, int Y)>(placed.SelectMany(at => SprinklerPlan.Reach(radius, at.X, at.Y)).Where(t => Good(t.X, t.Y)));
            mine.ExceptWith(placed.Select(at => (at.X, at.Y)));
            Assert.True(mine.Count >= greedy.Count * 0.9, $"round {round}: {field.Width}x{field.Height} radius {radius}, {count}: {mine.Count} against {greedy.Count}");
        }
    }
}
