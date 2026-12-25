using Junimotone.Core;
using Xunit;

namespace Junimotone.Tests;

public class BarPlaceTests
{
    /// <summary>The game's toolbar on a screen of this size: 800 wide, in the middle, 96 high and 8 from the edge it's at.</summary>
    private static (int Left, int Top, int Right, int Bottom) Tools(int width, int height, bool top) =>
        (width / 2 - 400, top ? 8 : height - 104, width / 2 + 400, top ? 104 : height - 8);

    [Theory]
    [InlineData(1280, 720)]
    [InlineData(1920, 1080)]
    [InlineData(2560, 1440)]
    [InlineData(1024, 640)]
    public void ItGoesUnderTheToolbarWhenThatIsAtTheTop(int width, int height)
    {
        foreach (int bar in new[] { 200, 420, 650, 900 })
        {
            int left = BarPlace.Left(width, bar);
            Assert.Equal(112, BarPlace.Down(left, bar, 82, Tools(width, height, top: true)));
            Assert.Equal(BarPlace.Top, BarPlace.Down(left, bar, 82, Tools(width, height, top: false)));
        }
    }

    [Fact]
    public void ItStaysAtTheTopWhenTheToolbarIsBesideIt() =>
        Assert.Equal(BarPlace.Top, BarPlace.Down(8, 300, 82, Tools(1920, 1080, top: true)));

    [Fact]
    public void OnAVeryLowScreenItIsNotPushedOffTheBottom() =>
        Assert.Equal(BarPlace.Top, BarPlace.Down(100, 600, 224, Tools(1280, 300, top: false)));

    [Fact]
    public void ItKeepsClearOfTheClock()
    {
        Assert.Equal((1920 - 600) / 2, BarPlace.Left(1920, 600));
        Assert.Equal(1280 - BarPlace.Clock - 800, BarPlace.Left(1280, 800));
        Assert.Equal(8, BarPlace.Left(1000, 900));
    }
}
