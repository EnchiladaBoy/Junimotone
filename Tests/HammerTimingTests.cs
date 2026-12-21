using Junimotone.Core;
using Xunit;

namespace Tests;

/// <summary>The fair's strength test: when to press so the bar is at the top as the hammer lands.</summary>
public class HammerTimingTests
{
    [Fact]
    public void The_bar_climbs_by_its_speed_and_turns_at_the_top()
    {
        Assert.Equal(3f, HammerTiming.After(0f, 3f, 1));
        Assert.Equal(99f, HammerTiming.After(0f, 3f, 33));
        // One more would be 102: it stops at 100 and turns round.
        Assert.Equal(100f, HammerTiming.After(0f, 3f, 34));
        Assert.Equal(97f, HammerTiming.After(0f, 3f, 35));
    }

    [Fact]
    public void It_turns_at_the_bottom_too()
    {
        // From 100 going down by 3: 1 after 33 moves, then -2 becomes 0 and it climbs again.
        Assert.Equal(1f, HammerTiming.After(100f, -3f, 33));
        Assert.Equal(0f, HammerTiming.After(100f, -3f, 34));
        Assert.Equal(3f, HammerTiming.After(100f, -3f, 35));
    }

    [Fact]
    public void At_speed_four_it_reaches_the_top_exactly_and_stays_a_move()
    {
        Assert.Equal(100f, HammerTiming.After(0f, 4f, 25));
        // (100 isn't over 100, so it hasn't turned yet: the next move does that.)
        Assert.Equal(100f, HammerTiming.After(0f, 4f, 26));
        Assert.Equal(96f, HammerTiming.After(0f, 4f, 27));
    }

    [Theory]
    [InlineData(3f, 20)]
    [InlineData(4f, 20)]
    [InlineData(3f, 41)]
    [InlineData(4f, 41)]
    [InlineData(3f, 55)]
    [InlineData(4f, 55)]
    public void Pressing_when_its_said_to_wins_whatever_the_bars_speed_and_the_swings_length(float speed, int swing)
    {
        // From every state the bar passes through in its first two hundred moves.
        float power = 0f, moving = speed;
        for (int start = 0; start < 200; start++)
        {
            int wait = HammerTiming.WaitFor(power, moving, swing);
            Assert.True(wait >= 0, $"no moment found from {power} moving {moving}");
            // A full swing of the bar, up and down, is at most 2 * 100 / speed moves (and a couple for the turns).
            Assert.True(wait <= 2 * 100 / (int)speed + 4, $"waits {wait} moves from {power} moving {moving}");
            float landing = HammerTiming.After(power, moving, wait + swing);
            Assert.True(landing >= HammerTiming.Win, $"from {power} moving {moving}: lands at {landing}");

            power += moving;
            if (power > 100f)
            {
                power = 100f;
                moving = -moving;
            }
            else if (power < 0f)
            {
                power = 0f;
                moving = -moving;
            }
        }
    }

    [Fact]
    public void There_are_two_moves_in_each_swing_of_the_bar_that_win()
    {
        // Which is why the count of moves between the press and the hammer landing has to be exactly right.
        foreach (float speed in new[] { 3f, 4f })
        {
            float power = 0f, moving = speed;
            int winning = 0, moves = 0;
            // One full cycle: until it's back at the bottom.
            do
            {
                power += moving;
                if (power > 100f)
                {
                    power = 100f;
                    moving = -moving;
                }
                else if (power < 0f)
                {
                    power = 0f;
                    moving = -moving;
                }
                moves++;
                if (power >= HammerTiming.Win)
                    winning++;
            }
            while (power > 0f && moves < 1000);
            Assert.Equal(2, winning);
        }
    }

    [Fact]
    public void A_bar_that_has_stopped_is_never_pressed()
    {
        Assert.Equal(-1, HammerTiming.WaitFor(50f, 0f, 41));
    }
}
