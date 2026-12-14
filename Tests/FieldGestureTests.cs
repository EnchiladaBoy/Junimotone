using System.Collections.Generic;
using Junimotone.Core;
using Xunit;

namespace Tests;

/// <summary>
/// Marking a rectangle on the ground: by dragging, or by clicking two corners. (1.11.0 could do neither:
/// it took the button for let go a tick after it went down, and so only ever marked one tile.)
/// </summary>
public class FieldGestureTests
{
    private static readonly TileRect Old = new(20, 20, 4, 3);

    private static TileRect? FieldAt(int x, int y) => Old.Contains(x, y) ? Old : null;

    [Theory]
    [InlineData(3, 4, 8, 6)]
    [InlineData(8, 6, 3, 4)]
    [InlineData(8, 4, 3, 6)]
    [InlineData(3, 6, 8, 4)]
    public void Pressing_on_one_tile_and_letting_go_on_another_marks_the_rectangle_between_them(int x1, int y1, int x2, int y2)
    {
        var gesture = new FieldGesture();
        gesture.Press(x1, y1);
        Assert.True(gesture.Busy);
        GestureResult result = gesture.Release(x2, y2, FieldAt);
        Assert.Equal(GestureKind.Field, result.Kind);
        Assert.Equal(new TileRect(3, 4, 6, 3), result.Rect);
        Assert.False(gesture.Busy);
    }

    [Fact]
    public void While_its_held_the_rectangle_follows_the_pointer()
    {
        var gesture = new FieldGesture();
        Assert.Null(gesture.Preview(5, 5));
        gesture.Press(5, 5);
        Assert.Equal(new TileRect(5, 5, 1, 1), gesture.Preview(5, 5));
        Assert.Equal(new TileRect(5, 5, 3, 2), gesture.Preview(7, 6));
        Assert.Equal(new TileRect(2, 3, 4, 3), gesture.Preview(2, 3));
    }

    [Fact]
    public void A_click_sets_a_corner_and_the_next_click_the_opposite_one()
    {
        var gesture = new FieldGesture();
        gesture.Press(3, 4);
        GestureResult first = gesture.Release(3, 4, FieldAt);
        Assert.Equal(GestureKind.Corner, first.Kind);
        Assert.Equal(new TileRect(3, 4, 1, 1), first.Rect);
        Assert.True(gesture.Busy);

        // Nothing is held now, and the rectangle still follows the pointer.
        Assert.Null(gesture.HeldFrom);
        Assert.Equal(new TileRect(3, 4, 5, 2), gesture.Preview(7, 5));

        gesture.Press(8, 6);
        Assert.Equal(new TileRect(3, 4, 6, 3), gesture.Preview(8, 6));
        GestureResult second = gesture.Release(8, 6, FieldAt);
        Assert.Equal(GestureKind.Field, second.Kind);
        Assert.Equal(new TileRect(3, 4, 6, 3), second.Rect);
        Assert.False(gesture.Busy);
    }

    [Fact]
    public void Clicking_the_same_tile_twice_marks_that_one_tile()
    {
        var gesture = new FieldGesture();
        gesture.Press(6, 6);
        gesture.Release(6, 6, FieldAt);
        gesture.Press(6, 6);
        GestureResult result = gesture.Release(6, 6, FieldAt);
        Assert.Equal(GestureKind.Field, result.Kind);
        Assert.Equal(new TileRect(6, 6, 1, 1), result.Rect);
    }

    [Fact]
    public void One_click_never_marks_a_field()
    {
        // What 1.11.0 did with every click.
        var gesture = new FieldGesture();
        gesture.Press(6, 6);
        Assert.NotEqual(GestureKind.Field, gesture.Release(6, 6, FieldAt).Kind);
    }

    [Fact]
    public void A_click_in_a_field_thats_there_selects_it_and_starts_nothing()
    {
        var gesture = new FieldGesture();
        gesture.Press(21, 21);
        GestureResult result = gesture.Release(21, 21, FieldAt);
        Assert.Equal(GestureKind.Select, result.Kind);
        Assert.Equal(Old, result.Rect);
        Assert.False(gesture.Busy);
    }

    [Fact]
    public void A_second_click_in_a_field_thats_there_still_finishes_the_rectangle()
    {
        // The first corner is outside; the opposite one may be anywhere.
        var gesture = new FieldGesture();
        gesture.Press(18, 19);
        gesture.Release(18, 19, FieldAt);
        gesture.Press(21, 21);
        GestureResult result = gesture.Release(21, 21, FieldAt);
        Assert.Equal(GestureKind.Field, result.Kind);
        Assert.Equal(new TileRect(18, 19, 4, 3), result.Rect);
    }

    [Fact]
    public void A_drag_can_start_inside_a_field_thats_there()
    {
        var gesture = new FieldGesture();
        gesture.Press(22, 21);
        GestureResult result = gesture.Release(27, 24, FieldAt);
        Assert.Equal(GestureKind.Field, result.Kind);
        Assert.Equal(new TileRect(22, 21, 6, 4), result.Rect);
    }

    [Fact]
    public void A_drag_made_while_a_corner_is_waiting_is_its_own_rectangle()
    {
        var gesture = new FieldGesture();
        gesture.Press(1, 1);
        gesture.Release(1, 1, FieldAt);
        gesture.Press(10, 10);
        GestureResult result = gesture.Release(12, 11, FieldAt);
        Assert.Equal(GestureKind.Field, result.Kind);
        Assert.Equal(new TileRect(10, 10, 3, 2), result.Rect);
        Assert.False(gesture.Busy);
    }

    [Fact]
    public void Backing_out_drops_a_corner_or_a_hold()
    {
        var gesture = new FieldGesture();
        Assert.False(gesture.Cancel());

        gesture.Press(1, 1);
        gesture.Release(1, 1, FieldAt);
        Assert.True(gesture.Cancel());
        Assert.False(gesture.Busy);
        Assert.Null(gesture.Preview(5, 5));

        gesture.Press(2, 2);
        Assert.True(gesture.Cancel());
        Assert.Equal(GestureKind.None, gesture.Release(6, 6, FieldAt).Kind);
    }

    [Fact]
    public void Letting_go_of_nothing_is_nothing()
    {
        var gesture = new FieldGesture();
        Assert.Equal(GestureKind.None, gesture.Release(4, 4, FieldAt).Kind);
        Assert.False(gesture.Busy);
    }

    [Fact]
    public void A_key_held_in_place_of_a_button_drags_but_doesnt_click()
    {
        // Control: held while the pointer slides, with nothing clicked. Tapping it isn't a click.
        var gesture = new FieldGesture();
        gesture.Press(4, 4);
        Assert.Equal(GestureKind.None, gesture.Release(4, 4, FieldAt, clicks: false).Kind);
        Assert.False(gesture.Busy);

        gesture.Press(4, 4);
        GestureResult result = gesture.Release(9, 7, FieldAt, clicks: false);
        Assert.Equal(GestureKind.Field, result.Kind);
        Assert.Equal(new TileRect(4, 4, 6, 4), result.Rect);
    }

    [Fact]
    public void With_nothing_to_select_a_click_in_a_field_sets_a_corner()
    {
        // Clearing an area once: the fields that are marked are beside the point.
        var gesture = new FieldGesture();
        gesture.Press(21, 21);
        Assert.Equal(GestureKind.Corner, gesture.Release(21, 21).Kind);
    }

    [Fact]
    public void Fields_marked_either_way_go_into_the_marks_the_same()
    {
        var marks = new FieldMarks();
        var gesture = new FieldGesture();
        var made = new List<TileRect>();
        void Take(GestureResult result)
        {
            if (result.Kind == GestureKind.Field && marks.Add("Farm", result.Rect))
                made.Add(result.Rect);
        }
        TileRect? At(int x, int y)
        {
            foreach (TileRect field in marks.In("Farm"))
            {
                if (field.Contains(x, y))
                    return field;
            }
            return null;
        }

        gesture.Press(0, 0);
        Take(gesture.Release(4, 2, At));
        gesture.Press(10, 0);
        Take(gesture.Release(10, 0, At));
        gesture.Press(12, 3);
        Take(gesture.Release(12, 3, At));

        Assert.Equal(new[] { new TileRect(0, 0, 5, 3), new TileRect(10, 0, 3, 4) }, made);
        Assert.Equal(2, marks.In("Farm").Count);

        // A click on the first one now selects it.
        gesture.Press(2, 1);
        Assert.Equal(new GestureResult(GestureKind.Select, new TileRect(0, 0, 5, 3)), gesture.Release(2, 1, At));
    }
}
