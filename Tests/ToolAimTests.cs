using System;
using Junimotone.Core;
using Xunit;

namespace Junimotone.Tests;

public class ToolAimTests
{
    // The farmer on tile 10,10, with their feet in the middle of it; a cow's udder is 56 by 72 pixels.
    private const int X = 10, Y = 10;
    private static readonly Vec Feet = new(X * 64 + 32, Y * 64 + 32);

    private static Box Udder(float middleX, float middleY) => new(middleX - 28, middleY - 36, 56, 72);

    /// <summary>What the tool takes hold of: half a tile round where it's aimed.</summary>
    private static bool Touches(Vec aim, Box thing) => new Box(aim.X - 32, aim.Y - 32, 64, 64).Intersects(thing);

    [Fact]
    public void An_animal_beside_the_farmer_is_aimed_at_in_the_middle()
    {
        Box cow = Udder(Feet.X + 70, Feet.Y - 10);
        Assert.Equal(cow.Center, ToolAim.At(cow, X, Y, Feet));
    }

    [Fact]
    public void One_that_stands_where_the_farmer_does_is_still_got_hold_of()
    {
        Box cow = Udder(Feet.X, Feet.Y - 20);
        Vec aim = ToolAim.At(cow, X, Y, Feet);
        Assert.True(ToolAim.Counts(aim, X, Y, Feet));
        Assert.True(Touches(aim, cow));
    }

    /// <summary>Wherever the farmer's feet are on their tile, and wherever the animal is within a step of them.</summary>
    [Fact]
    public void Wherever_the_two_stand_the_aim_counts_and_touches()
    {
        for (int footX = 12; footX <= 52; footX += 5)
        {
            for (int footY = 12; footY <= 52; footY += 5)
            {
                var feet = new Vec(X * 64 + footX, Y * 64 + footY);
                for (int dx = -72; dx <= 72; dx += 6)
                {
                    for (int dy = -72; dy <= 72; dy += 6)
                    {
                        Box cow = Udder(X * 64 + 32 + dx, Y * 64 + 32 + dy);
                        Vec aim = ToolAim.At(cow, X, Y, feet);
                        string where = $"feet {footX},{footY}, animal {dx},{dy}, aim {aim.X - X * 64},{aim.Y - Y * 64}";
                        Assert.True(ToolAim.Counts(aim, X, Y, feet), where);
                        Assert.True(Touches(aim, cow), where);
                        Assert.InRange(MathF.Floor(aim.X / 64), X - 1, X + 1);
                        Assert.InRange(MathF.Floor(aim.Y / 64), Y - 1, Y + 1);
                    }
                }
            }
        }
    }
}
