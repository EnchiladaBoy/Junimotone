using System;
using Junimotone.Core;
using Xunit;

namespace Tests;

/// <summary>What a clearing says it left, and what each thing needs.</summary>
public class LeftBehindTests
{
    [Fact]
    public void Nothing_left_says_nothing()
    {
        Assert.Equal("", LeftBehind.Describe(Array.Empty<LeftItem>()));
        Assert.Equal("", LeftBehind.Describe(new[] { new LeftItem("boulder", 0, "pickaxe", "steel") }));
    }

    [Fact]
    public void One_thing_needs_and_several_need()
    {
        Assert.Equal("left: 1 boulder (needs a steel pickaxe)", LeftBehind.Describe(new[] { new LeftItem("boulder", 1, "pickaxe", "steel") }));
        Assert.Equal("left: 2 boulders (need a steel pickaxe)", LeftBehind.Describe(new[] { new LeftItem("boulder", 2, "pickaxe", "steel") }));
    }

    [Fact]
    public void Each_kind_is_listed_with_its_own_tool()
    {
        string text = LeftBehind.Describe(new[]
        {
            new LeftItem("boulder", 2, "pickaxe", "steel"),
            new LeftItem("large stump", 1, "axe", "copper"),
            new LeftItem("large log", 3, "axe", "steel"),
        });
        Assert.Equal("left: 2 boulders (need a steel pickaxe), 1 large stump (needs a copper axe), 3 large logs (need a steel axe)", text);
    }

    [Fact]
    public void A_tool_thats_missing_altogether_has_no_grade_and_the_right_article()
    {
        Assert.Equal("left: 4 twigs (need an axe)", LeftBehind.Describe(new[] { new LeftItem("twig", 4, "axe", "") }));
        Assert.Equal("left: 1 stone (needs a pickaxe)", LeftBehind.Describe(new[] { new LeftItem("stone", 1, "pickaxe", "") }));
        Assert.Equal("left: 1 meteorite (needs a gold pickaxe)", LeftBehind.Describe(new[] { new LeftItem("meteorite", 1, "pickaxe", "gold") }));
        Assert.Equal("left: 1 tree (needs an iridium axe)", LeftBehind.Describe(new[] { new LeftItem("tree", 1, "axe", "iridium") }));
    }

    [Fact]
    public void Weeds_grass_and_bushes_are_counted_in_words_that_read_right()
    {
        Assert.Equal("left: 1 patch of grass (needs a scythe)", LeftBehind.Describe(new[] { new LeftItem("grass", 1, "scythe", "") }));
        Assert.Equal("left: 5 patches of grass (need a scythe)", LeftBehind.Describe(new[] { new LeftItem("grass", 5, "scythe", "") }));
        Assert.Equal("left: 3 clumps of weeds (need a scythe)", LeftBehind.Describe(new[] { new LeftItem("weeds", 3, "scythe", "") }));
        Assert.Equal("left: 2 bushes (need an axe)", LeftBehind.Describe(new[] { new LeftItem("bush", 2, "axe", "") }));
    }
}
