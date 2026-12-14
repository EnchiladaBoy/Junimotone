using Junimotone.Core;
using Xunit;

namespace Tests;

/// <summary>The fields a player marks for farming: clearing and tilling never happen outside them.</summary>
public class FieldMarksTests
{
    [Fact]
    public void A_rectangle_is_the_tiles_between_two_corners_whichever_way_its_dragged()
    {
        TileRect field = TileRect.FromCorners(12, 9, 10, 5);
        Assert.Equal(new TileRect(10, 5, 3, 5), field);
        Assert.Equal(field, TileRect.FromCorners(10, 5, 12, 9));
        Assert.True(field.Contains(10, 5));
        Assert.True(field.Contains(12, 9));
        Assert.False(field.Contains(13, 9));
        Assert.False(field.Contains(12, 10));
        Assert.False(field.Contains(9, 5));
        // One tile is a field too.
        Assert.Equal(new TileRect(4, 4, 1, 1), TileRect.FromCorners(4, 4, 4, 4));
    }

    [Fact]
    public void A_tile_is_in_a_field_only_in_the_place_it_was_marked()
    {
        var marks = new FieldMarks();
        Assert.True(marks.IsEmpty);
        Assert.True(marks.Add("Farm", new TileRect(10, 10, 5, 4)));
        Assert.False(marks.IsEmpty);
        Assert.True(marks.Contains("Farm", 10, 10));
        Assert.True(marks.Contains("Farm", 14, 13));
        Assert.False(marks.Contains("Farm", 15, 13));
        Assert.False(marks.Contains("Farm", 14, 14));
        Assert.False(marks.Contains("Greenhouse", 10, 10));
        Assert.Empty(marks.In("Greenhouse"));
        Assert.Single(marks.In("Farm"));
    }

    [Fact]
    public void Fields_can_overlap_and_one_inside_another_adds_nothing()
    {
        var marks = new FieldMarks();
        marks.Add("Farm", new TileRect(10, 10, 6, 6));
        // Wholly inside what's there: nothing changes.
        Assert.False(marks.Add("Farm", new TileRect(11, 11, 2, 2)));
        Assert.Single(marks.In("Farm"));
        // Overlapping: both are kept.
        Assert.True(marks.Add("Farm", new TileRect(14, 14, 6, 6)));
        Assert.Equal(2, marks.In("Farm").Count);
        Assert.True(marks.Contains("Farm", 19, 19));
        // One that swallows them both replaces them.
        Assert.True(marks.Add("Farm", new TileRect(5, 5, 30, 30)));
        Assert.Equal(new[] { new TileRect(5, 5, 30, 30) }, marks.In("Farm"));
    }

    [Fact]
    public void A_field_with_no_size_or_an_absurd_one_isnt_marked()
    {
        var marks = new FieldMarks();
        Assert.False(marks.Add("Farm", new TileRect(1, 1, 0, 5)));
        Assert.False(marks.Add("Farm", new TileRect(1, 1, 5, -2)));
        Assert.False(marks.Add("Farm", new TileRect(1, 1, FieldMarks.MaxSide + 1, 5)));
        Assert.False(marks.Add("", new TileRect(1, 1, 5, 5)));
        Assert.True(marks.IsEmpty);
    }

    [Fact]
    public void Removing_takes_the_newest_field_under_the_tile()
    {
        var marks = new FieldMarks();
        marks.Add("Farm", new TileRect(10, 10, 6, 6));
        marks.Add("Farm", new TileRect(14, 14, 6, 6));
        Assert.False(marks.RemoveAt("Farm", 0, 0));
        Assert.False(marks.RemoveAt("Greenhouse", 15, 15));
        // Where the two overlap, the newer one goes.
        Assert.True(marks.RemoveAt("Farm", 15, 15));
        Assert.Equal(new[] { new TileRect(10, 10, 6, 6) }, marks.In("Farm"));
        Assert.True(marks.RemoveAt("Farm", 15, 15));
        Assert.True(marks.IsEmpty);
        Assert.False(marks.Contains("Farm", 15, 15));
    }

    [Fact]
    public void Forgetting_a_place_leaves_the_others()
    {
        var marks = new FieldMarks();
        marks.Add("Farm", new TileRect(10, 10, 6, 6));
        marks.Add("Greenhouse", new TileRect(4, 9, 12, 10));
        Assert.True(marks.Clear("Farm"));
        Assert.False(marks.Clear("Farm"));
        Assert.False(marks.Contains("Farm", 12, 12));
        Assert.True(marks.Contains("Greenhouse", 5, 10));
    }

    [Fact]
    public void What_is_saved_reads_back_the_same()
    {
        var marks = new FieldMarks();
        marks.Add("Farm", new TileRect(10, 10, 6, 6));
        marks.Add("Farm", new TileRect(40, -3, 2, 9));
        marks.Add("Greenhouse", new TileRect(4, 9, 12, 10));
        // A place named by another mod could have anything in it.
        marks.Add("Custom|Place=1;2,3", new TileRect(1, 2, 3, 4));

        string saved = marks.Save();
        FieldMarks back = FieldMarks.Load(saved);
        Assert.Equal(marks.In("Farm"), back.In("Farm"));
        Assert.Equal(marks.In("Greenhouse"), back.In("Greenhouse"));
        Assert.Equal(marks.In("Custom|Place=1;2,3"), back.In("Custom|Place=1;2,3"));
        Assert.Equal(saved, back.Save());
        Assert.Equal("", new FieldMarks().Save());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Farm")]
    [InlineData("=1,2,3,4")]
    [InlineData("Farm=")]
    [InlineData("Farm=1,2,3")]
    [InlineData("Farm=a,b,c,d")]
    [InlineData("Farm=1,2,0,4")]
    [InlineData("Farm=1,2,3,-4")]
    [InlineData("Farm=1,2,99999,4")]
    [InlineData("|||;;;===")]
    [InlineData("Farm=1.5,2,3,4")]
    public void Damaged_saved_text_marks_nothing_and_breaks_nothing(string? saved)
    {
        Assert.True(FieldMarks.Load(saved).IsEmpty);
    }

    [Fact]
    public void A_damaged_part_costs_only_that_field()
    {
        FieldMarks marks = FieldMarks.Load("Farm=1,2,3,4;oops;5,6,7,8|Broken|Greenhouse=9,9,2,2;x,y");
        Assert.Equal(new[] { new TileRect(1, 2, 3, 4), new TileRect(5, 6, 7, 8) }, marks.In("Farm"));
        Assert.Equal(new[] { new TileRect(9, 9, 2, 2) }, marks.In("Greenhouse"));
    }

    [Fact]
    public void One_field_can_be_unmarked_by_name_leaving_one_that_overlaps_it()
    {
        var marks = new FieldMarks();
        var first = new TileRect(0, 0, 6, 4);
        var second = new TileRect(4, 2, 6, 4);
        marks.Add("Farm", first);
        marks.Add("Farm", second);

        // Under a tile they share, the newest is the one found, and the one a right-click removes.
        Assert.Equal(second, marks.At("Farm", 5, 3));
        Assert.Equal(first, marks.At("Farm", 1, 1));
        Assert.Null(marks.At("Farm", 20, 20));
        Assert.Null(marks.At("Greenhouse", 1, 1));

        // Removing the older one by name leaves the newer.
        Assert.True(marks.Remove("Farm", first));
        Assert.Equal(new[] { second }, marks.In("Farm"));
        Assert.False(marks.Remove("Farm", first));
        Assert.False(marks.Remove("Greenhouse", second));
        Assert.True(marks.Remove("Farm", second));
        Assert.True(marks.IsEmpty);
    }
}
