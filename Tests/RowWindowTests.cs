using System.Linq;
using Junimotone.Core;
using Xunit;

namespace Junimotone.Tests;

public class RowWindowTests
{
    private static RowWindow Of(int room, params int[] heights)
    {
        var window = new RowWindow();
        window.Set(heights, room);
        return window;
    }

    [Fact]
    public void A_short_list_shows_whole_and_does_not_scroll()
    {
        RowWindow window = Of(100, 40, 40, 20);
        Assert.Equal(3, window.Shown);
        Assert.True(window.Fits);
        Assert.False(window.MoveTo(1));
        Assert.Equal(0, window.Top);
    }

    [Fact]
    public void Only_whole_rows_are_shown()
    {
        RowWindow window = Of(99, 40, 40, 20);
        Assert.Equal(2, window.Shown);
        Assert.False(window.Fits);
    }

    [Fact]
    public void It_scrolls_no_further_than_the_last_row_at_the_bottom()
    {
        RowWindow window = Of(100, 40, 40, 40, 70, 30);
        Assert.True(window.MoveTo(50));
        Assert.Equal(3, window.Top);
        Assert.Equal(2, window.Shown);
        Assert.True(window.Shows(4));
        Assert.Equal(1f, window.Share);
    }

    [Fact]
    public void Revealing_scrolls_as_little_as_it_can()
    {
        RowWindow window = Of(100, 40, 40, 20, 40, 40, 20);
        Assert.False(window.Reveal(2));
        Assert.True(window.Reveal(3));
        Assert.Equal(1, window.Top);
        Assert.True(window.Shows(3));
        Assert.True(window.Reveal(0));
        Assert.Equal(0, window.Top);
    }

    [Fact]
    public void Every_row_can_be_brought_on_screen_whatever_the_heights()
    {
        int[] heights = { 48, 44, 44, 120, 60, 44, 72, 72, 48, 44, 96, 44 };
        for (int room = 40; room < 900; room += 13)
        {
            RowWindow window = Of(room, heights);
            for (int row = 0; row < heights.Length; row++)
            {
                window.Reveal(row);
                Assert.True(window.Shows(row), $"row {row} in {room}");
                window.Reveal(heights.Length - 1 - row);
                Assert.True(window.Shows(heights.Length - 1 - row), $"row {heights.Length - 1 - row} in {room}");
            }
        }
    }

    [Fact]
    public void A_row_taller_than_the_room_is_still_shown()
    {
        RowWindow window = Of(50, 40, 200, 40);
        Assert.True(window.Reveal(1));
        Assert.Equal(1, window.Shown);
        Assert.True(window.Shows(1));
        Assert.True(window.Reveal(2));
        Assert.True(window.Shows(2));
    }

    [Fact]
    public void Fewer_rows_than_before_pull_it_back_up()
    {
        RowWindow window = Of(100, Enumerable.Repeat(40, 20).ToArray());
        window.MoveTo(18);
        window.Set(Enumerable.Repeat(40, 5), 100);
        Assert.Equal(3, window.Top);
        window.Set(Enumerable.Empty<int>(), 100);
        Assert.Equal((0, 0), (window.Top, window.Shown));
        Assert.False(window.Reveal(3));
    }

    [Fact]
    public void Dragging_reaches_both_ends()
    {
        RowWindow window = Of(100, Enumerable.Repeat(40, 20).ToArray());
        window.MoveToShare(1.4f);
        Assert.Equal(18, window.Top);
        window.MoveToShare(0.5f);
        Assert.Equal(9, window.Top);
        window.MoveToShare(-3f);
        Assert.Equal(0, window.Top);
    }
}
