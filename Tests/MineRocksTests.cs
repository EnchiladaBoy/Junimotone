using System;
using System.Linq;
using Junimotone.Core;
using Xunit;

namespace Tests;

public class MineRocksTests
{
    private const string Copper = "(O)378", Iron = "(O)380", Gold = "(O)384", Iridium = "(O)386", Radioactive = "(O)909", Amethyst = "(O)66", Ruby = "(O)64";

    /// <summary>With no empty slot and room only on stacks of these.</summary>
    private static bool Room(int floor, string[] stacks, Func<RockHolds, bool>? wanted = null, bool hard = false) =>
        MineRocks.RoomForSome(floor, hard, wanted ?? (_ => true), stacks.Contains);

    [Theory]
    [InlineData("764", RockHolds.Ore, Gold)]
    [InlineData("751", RockHolds.Ore, Copper)]
    [InlineData("290", RockHolds.Ore, Iron)]
    [InlineData("765", RockHolds.Ore, Iridium)]
    [InlineData("8", RockHolds.Gem, Amethyst)]
    [InlineData("77", RockHolds.Geode, "(O)537")]
    public void ARock_HoldsWhatTheGameTakesOutOfIt(string rock, RockHolds holds, string item)
    {
        Assert.Equal(holds, MineRocks.Holds(rock));
        Assert.Equal(new[] { item }, MineRocks.Gives(rock));
    }

    [Fact]
    public void APlainRock_HoldsNothing()
    {
        Assert.Equal(RockHolds.Nothing, MineRocks.Holds("668"));
        Assert.Empty(MineRocks.Gives("668"));
    }

    /// <summary>The errands' list of what's where names the same rocks for the same things.</summary>
    [Fact]
    public void TheErrandsList_AgreesWithThisOne()
    {
        foreach (string item in MineGoods.All)
        {
            foreach (string rock in MineGoods.Find(item)!.Rocks)
                Assert.Contains(item, MineRocks.Gives(rock));
        }
    }

    [Fact]
    public void AFewGoldOre_AreRoomForMore_WhereThereIsGold()
    {
        Assert.True(Room(85, new[] { Gold }));
        Assert.True(Room(119, new[] { Gold }));
        Assert.True(Room(150, new[] { Gold }));
        // Not further up, but on the last few floors before it.
        Assert.False(Room(50, new[] { Gold }));
        Assert.True(Room(76, new[] { Gold }));
    }

    [Fact]
    public void WhatIsOnlyFurtherUp_IsNoReasonToStay()
    {
        Assert.False(Room(95, new[] { Copper, Iron }));
        Assert.True(Room(60, new[] { Copper }));    // the frozen floors have some of it
        Assert.True(Room(130, new[] { Copper }));   // and so has the Skull Cavern
    }

    [Fact]
    public void TheSkullCavern_IsNotBelowTheMines()
    {
        Assert.False(Room(118, new[] { Iridium }));
        Assert.False(Room(120, new[] { Iridium }));
        Assert.True(Room(121, new[] { Iridium }));
    }

    [Fact]
    public void OnlyWhatThePlayerHasCollected_Counts()
    {
        Assert.False(Room(85, new[] { Gold }, what => what != RockHolds.Ore));
        Assert.True(Room(85, new[] { Gold, Ruby }, what => what != RockHolds.Ore));
        Assert.False(Room(85, new[] { Gold, Ruby }, _ => false));
    }

    [Fact]
    public void NothingThatStacks_IsNoRoom()
    {
        Assert.False(Room(85, Array.Empty<string>()));
        Assert.False(Room(85, new[] { "(O)388", "(O)390" }));
    }

    [Fact]
    public void RadioactiveOre_OnlyCountsInTheHarderMines()
    {
        Assert.False(Room(30, new[] { Radioactive }));
        Assert.True(Room(30, new[] { Radioactive }, hard: true));
    }
}
