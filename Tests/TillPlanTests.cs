using System;
using System.Collections.Generic;
using System.Linq;
using Junimotone.Core;
using Xunit;

namespace Tests;

/// <summary>Which bare ground gets hoed for the seeds that are left over.</summary>
public class TillPlanTests
{
    private static bool Never(int x, int y) => false;
    private static bool Always(int x, int y) => true;

    private static readonly TileRect Field = new(10, 10, 8, 6);

    [Fact]
    public void With_no_field_marked_nothing_is_hoed()
    {
        Assert.Empty(TillPlan.Choose(Array.Empty<TileRect>(), Always, Never, Never, 50, 0, 0));
    }

    [Fact]
    public void With_no_seeds_left_over_nothing_is_hoed()
    {
        Assert.Empty(TillPlan.Choose(new[] { Field }, Always, Never, Never, 0, 0, 0));
        Assert.Empty(TillPlan.Choose(new[] { Field }, Always, Never, Never, -3, 0, 0));
    }

    [Fact]
    public void Never_more_tiles_than_asked_for_and_never_outside_the_field()
    {
        for (int count = 1; count <= 60; count += 7)
        {
            List<(int X, int Y)> tiles = TillPlan.Choose(new[] { Field }, Always, Never, Never, count, 0, 0);
            Assert.Equal(Math.Min(count, Field.Width * Field.Height), tiles.Count);
            Assert.All(tiles, tile => Assert.True(Field.Contains(tile.X, tile.Y)));
            Assert.Equal(tiles.Count, tiles.Distinct().Count());
        }
    }

    [Fact]
    public void Only_ground_that_can_be_dug_is_chosen()
    {
        // A path down the middle of the field, and a building in one corner.
        bool CanTill(int x, int y) => x != 13 && !(x >= 16 && y >= 14);
        List<(int X, int Y)> tiles = TillPlan.Choose(new[] { Field }, CanTill, Never, Never, 1000, 0, 0);
        Assert.All(tiles, tile => Assert.True(CanTill(tile.X, tile.Y)));
        Assert.Equal(Field.Width * Field.Height - 6 - 4, tiles.Count);
    }

    [Fact]
    public void A_new_field_is_started_from_the_corner_nearest_the_player_and_filled_row_by_row()
    {
        // Standing above and to the left: the top-left corner, along the top row.
        List<(int X, int Y)> tiles = TillPlan.Choose(new[] { Field }, Always, Never, Never, 10, 8, 8);
        Assert.Equal(Enumerable.Range(10, 8).Select(x => (x, 10)).Concat(new[] { (10, 11), (11, 11) }), tiles);

        // Standing below and to the right: the bottom-right corner, along the bottom row leftwards.
        tiles = TillPlan.Choose(new[] { Field }, Always, Never, Never, 9, 30, 30);
        Assert.Equal(Enumerable.Range(0, 8).Select(i => (17 - i, 15)).Concat(new[] { (17, 14) }), tiles);
    }

    [Fact]
    public void Soil_thats_there_is_grown_outwards_ring_by_ring()
    {
        // A 2 by 2 patch of soil in the middle of the field.
        bool IsSoil(int x, int y) => x is 13 or 14 && y is 12 or 13;
        bool CanTill(int x, int y) => !IsSoil(x, y);
        List<(int X, int Y)> tiles = TillPlan.Choose(new[] { Field }, CanTill, IsSoil, Never, 40, 0, 0);

        // The twelve tiles around the patch come first (top row first), then the ring around those.
        Assert.All(tiles.Take(12), tile => Assert.True(tile.X is >= 12 and <= 15 && tile.Y is >= 11 and <= 14));
        Assert.Equal(new[] { (12, 11), (13, 11), (14, 11), (15, 11) }, tiles.Take(4));
        Assert.All(tiles.Skip(12).Take(20), tile => Assert.True(tile.X is >= 11 and <= 16 && tile.Y is >= 10 and <= 15));
        Assert.DoesNotContain(tiles, tile => IsSoil(tile.X, tile.Y));
    }

    [Fact]
    public void Where_a_sprinkler_reaches_comes_first()
    {
        // A sprinkler at (16,14) reaching the four tiles beside it, far from the corner the rows start at.
        bool Sprinkled(int x, int y) => Math.Abs(x - 16) + Math.Abs(y - 14) == 1;
        List<(int X, int Y)> tiles = TillPlan.Choose(new[] { Field }, Always, Never, Sprinkled, 6, 0, 0);
        Assert.All(tiles.Take(4), tile => Assert.True(Sprinkled(tile.X, tile.Y)));
        Assert.Equal(new[] { (10, 10), (11, 10) }, tiles.Skip(4));

        // With fewer seeds than sprinkled tiles, only sprinkled tiles.
        tiles = TillPlan.Choose(new[] { Field }, Always, Never, Sprinkled, 3, 0, 0);
        Assert.Equal(3, tiles.Count);
        Assert.All(tiles, tile => Assert.True(Sprinkled(tile.X, tile.Y)));
    }

    [Fact]
    public void A_field_with_soil_in_it_is_filled_before_one_without()
    {
        var empty = new TileRect(0, 0, 4, 4);
        var started = new TileRect(40, 40, 4, 4);
        bool IsSoil(int x, int y) => x == 41 && y == 41;
        bool CanTill(int x, int y) => !IsSoil(x, y);
        // The player stands right by the empty one, and it still comes second.
        List<(int X, int Y)> tiles = TillPlan.Choose(new[] { empty, started }, CanTill, IsSoil, Never, 20, 0, 0);
        Assert.All(tiles.Take(15), tile => Assert.True(started.Contains(tile.X, tile.Y)));
        Assert.All(tiles.Skip(15), tile => Assert.True(empty.Contains(tile.X, tile.Y)));
    }

    [Fact]
    public void Fields_that_overlap_give_each_tile_once()
    {
        var one = new TileRect(0, 0, 6, 6);
        var two = new TileRect(3, 3, 6, 6);
        List<(int X, int Y)> tiles = TillPlan.Choose(new[] { one, two }, Always, Never, Never, 1000, 0, 0);
        Assert.Equal(36 + 36 - 9, tiles.Count);
        Assert.Equal(tiles.Count, tiles.Distinct().Count());
    }
}
