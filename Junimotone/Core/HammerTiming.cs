namespace Junimotone.Core;

/// <summary>
/// The fair's strength test: a bar that climbs and falls, and a hammer that lands some time after the
/// button is pressed, with the bar still moving while it swings. Winning is the bar being at the top when
/// the hammer lands, not when the button goes down. No game types: this is the bar's arithmetic, as the
/// game does it.
/// </summary>
public static class HammerTiming
{
    /// <summary>The least the bar has to show when the hammer lands for the bell to ring.</summary>
    public const float Win = 99f;

    /// <summary>Where the bar will be after it has moved a number of times: up or down by its speed each time, turning round at 100 and at 0.</summary>
    public static float After(float power, float speed, int moves)
    {
        for (int i = 0; i < moves; i++)
        {
            power += speed;
            if (power > 100f)
            {
                power = 100f;
                speed = -speed;
            }
            else if (power < 0f)
            {
                power = 0f;
                speed = -speed;
            }
        }
        return power;
    }

    /// <summary>How many moves from now until pressing would win (0 = press now), looking at most a given number ahead. -1 if it never would.</summary>
    public static int WaitFor(float power, float speed, int swingMoves, int lookAhead = 400)
    {
        if (speed == 0f)
            return -1;
        for (int wait = 0; wait <= lookAhead; wait++)
        {
            if (After(power, speed, swingMoves) >= Win)
                return wait;
            // One move on.
            power += speed;
            if (power > 100f)
            {
                power = 100f;
                speed = -speed;
            }
            else if (power < 0f)
            {
                power = 0f;
                speed = -speed;
            }
        }
        return -1;
    }
}
