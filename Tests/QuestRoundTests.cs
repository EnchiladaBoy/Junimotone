using System.Linq;
using Junimotone.Core;
using Xunit;

namespace Junimotone.Tests;

public class QuestRoundTests
{
    [Fact]
    public void NothingToDo() => Assert.Equal(-1, QuestRound.Next(new Job[0]));

    [Fact]
    public void NothingThatCanBeDone() => Assert.Equal(-1, QuestRound.Next(new Job[]
    {
        new(JobKind.HandIn, 3, Usable: false),
        new(JobKind.Fetch, float.PositiveInfinity),
    }));

    [Fact]
    public void WhatIsDoneSoonestGoesFirst()
    {
        Job[] jobs = { new(JobKind.Mine, 10), new(JobKind.Fetch, 80), new(JobKind.HandIn, 90) };
        Assert.Equal(2, QuestRound.Next(jobs));
        // (The way there counts as much as the work.)
        jobs[2] = new(JobKind.HandIn, 200);
        Assert.Equal(1, QuestRound.Next(jobs));
    }

    [Fact]
    public void TheMinesComeLastEvenFromNextDoor() =>
        Assert.Equal(1, QuestRound.Next(new Job[] { new(JobKind.Mine, 0), new(JobKind.Fish, 400), new(JobKind.Mine, 1) }));

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void AQuestOnItsLastDayGoesBeforeEverything(int left)
    {
        Assert.Equal(1, QuestRound.Next(new Job[] { new(JobKind.HandIn, 1), new(JobKind.Mine, 300, left), new(JobKind.HandIn, 2) }));
        Assert.Equal(0, QuestRound.Next(new Job[] { new(JobKind.Mine, 300, left), new(JobKind.HandIn, 1), new(JobKind.HandIn, 2) }));
    }

    [Fact]
    public void OfTwoOnTheirLastDayTheNearer() =>
        Assert.Equal(2, QuestRound.Next(new Job[] { new(JobKind.Fetch, 90, 1), new(JobKind.HandIn, 1, 5), new(JobKind.Fetch, 40, 1) }));

    [Fact]
    public void ALastDayThatCantBeDoneDoesntHoldAnythingUp() =>
        Assert.Equal(1, QuestRound.Next(new Job[] { new(JobKind.HandIn, 1, 1, Usable: false), new(JobKind.Mine, 300) }));

    [Fact]
    public void OfTwoAlikeTheFirst() =>
        Assert.Equal(0, QuestRound.Next(new Job[] { new(JobKind.HandIn, 7), new(JobKind.HandIn, 7) }));
}

public class SetAsideTests
{
    [Fact]
    public void NothingIsPromisedTwice()
    {
        var aside = new SetAside();
        object stack = new();
        Assert.Equal(5, aside.Left(stack, 5));
        Assert.Equal(3, aside.Take(stack, 5, 3));
        Assert.Equal(2, aside.Left(stack, 5));
        Assert.Equal(2, aside.Take(stack, 5, 4));
        Assert.Equal(0, aside.Take(stack, 5, 1));
        Assert.Equal(0, aside.Left(stack, 5));
    }

    [Fact]
    public void TwoStacksOfTheSameAreTwoThings()
    {
        // (Equal, but not the same one.)
        string one = new('x', 3), other = new('x', 3);
        var aside = new SetAside();
        aside.Take(one, 1, 1);
        Assert.Equal(1, aside.Left(other, 1));
    }

    [Fact]
    public void AskingForNothingTakesNothing()
    {
        var aside = new SetAside();
        object stack = new();
        Assert.Equal(0, aside.Take(stack, 5, 0));
        Assert.Equal(0, aside.Take(stack, 5, -2));
        Assert.Equal(5, aside.Left(stack, 5));
    }

    [Fact]
    public void MoneyIsOnlySpentOnce()
    {
        var aside = new SetAside();
        Assert.Equal(500, aside.MoneyLeft(500));
        aside.Pay(300);
        Assert.Equal(200, aside.MoneyLeft(500));
        aside.Pay(300);
        Assert.Equal(0, aside.MoneyLeft(500));
        Assert.Equal(600, aside.Spent);
    }
}

public class MonsterFloorsTests
{
    [Fact]
    public void EveryEntryIsSomewhereInTheMines()
    {
        foreach (string monster in MonsterFloors.All)
        {
            MineGood floors = MonsterFloors.Find(monster)!;
            Assert.InRange(floors.From, 1, 119);
            Assert.InRange(floors.To, floors.From, 119);
            Assert.True(floors.Hunt);
            // (No stretch over a stop with nothing on it but a chest or the lake's edge: 10, 20, 30 and so on are met inside, never as the only floor.)
            Assert.True(floors.To > floors.From);
        }
    }

    [Theory]
    [InlineData("Pepper Rex")]
    [InlineData("Duggy")]
    [InlineData("Prismatic Slime")]
    [InlineData("")]
    public void WhatCantBeHuntedHasNone(string monster) => Assert.Null(MonsterFloors.Find(monster));

    [Theory]
    [InlineData("Bat", "Bat", true)]
    [InlineData("Frost Bat", "Bat", true)]
    [InlineData("Bat", "Frost Bat", false)]
    [InlineData("Dust Spirit", "Dust Spirit", true)]
    [InlineData("Lava Crab", "Rock Crab", false)]
    [InlineData("Frost Jelly", "Green Slime", false)]
    public void TheGameGoesByPartOfTheName(string met, string wanted, bool counts) => Assert.Equal(counts, MonsterFloors.Counts(met, wanted));

    [Theory]
    [InlineData("Green Slime", true)]
    [InlineData("Frost Jelly", true)]
    [InlineData("Sludge", true)]
    [InlineData("Bug", false)]
    public void ForTheGuildAnySlimeWillDo(string met, bool counts) => Assert.Equal(counts, MonsterFloors.Counts(met, "Green Slime", anySlime: true));
}

public class MineLiftTests
{
    private static MineGood On(int from, int to) => new(from, to, new string[0], AnyRock: false, Hunt: true, "");

    [Theory]
    [InlineData(40, 0, -1, 0)]
    [InlineData(40, 38, 35, 35)]
    [InlineData(40, 60, 35, 35)]
    [InlineData(120, 80, -1, 80)]
    [InlineData(120, 200, 115, 115)]
    [InlineData(5, 0, 0, 0)]
    public void OnFootItGoesHoweverFarTheElevatorDoesnt(int floor, int deepest, int otherwise, int onFoot)
    {
        Assert.Equal(otherwise, MineGoods.Elevator(On(floor, floor), deepest));
        Assert.Equal(onFoot, MineGoods.Elevator(On(floor, floor), deepest, onFoot: true));
    }
}
