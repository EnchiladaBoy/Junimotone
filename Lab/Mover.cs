using System;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Monsters;
using StardewValley.Util;

namespace StardewAssistLab;

/// <summary>
/// Stands in for the player's hands on the movement keys. The game asks this each tick which movement
/// buttons are held (its own slot for simulated input), so the farmer walks exactly as with a keyboard.
/// It never presses the attack or action buttons: everything else is up to the mod under test.
/// </summary>
internal sealed class Mover : IInputSimulator
{
    public string Pattern = "still";
    public Vector2 Home;
    public int Tick;
    private Random random = new(1);
    private int wanderUntil;
    private int wanderX, wanderY;

    public void Reset(string pattern, Vector2 home, int seed)
    {
        Pattern = pattern;
        Home = home;
        Tick = 0;
        random = new Random(seed);
        wanderUntil = 0;
        wanderX = wanderY = 0;
    }

    public void SimulateInput(ref bool actionButtonPressed, ref bool switchToolButtonPressed, ref bool useToolButtonPressed, ref bool useToolButtonReleased,
        ref bool addItemToInventoryButtonPressed, ref bool cancelButtonPressed,
        ref bool moveUpPressed, ref bool moveRightPressed, ref bool moveLeftPressed, ref bool moveDownPressed,
        ref bool moveUpReleased, ref bool moveRightReleased, ref bool moveLeftReleased, ref bool moveDownReleased,
        ref bool moveUpHeld, ref bool moveRightHeld, ref bool moveLeftHeld, ref bool moveDownHeld)
    {
        (int x, int y) = Decide();
        moveUpHeld = y < 0;
        moveDownHeld = y > 0;
        moveRightHeld = x > 0;
        moveLeftHeld = x < 0;
    }

    private (int X, int Y) Decide()
    {
        Farmer player = Game1.player;
        Vector2 me = player.Position;
        Vector2 fromHome = me - Home;

        // Stay within a few tiles of the starting point whatever the pattern.
        if (fromHome.Length() > 5 * 64f && Pattern != "still")
            return (-Math.Sign((int)(fromHome.X / 32f)), -Math.Sign((int)(fromHome.Y / 32f)));

        switch (Pattern)
        {
            case "strafe":
                return ((Tick / 45) % 2 == 0 ? 1 : -1, 0);
            case "pace":
                return (0, (Tick / 45) % 2 == 0 ? 1 : -1);
            case "circle":
                return ((Tick / 40) % 4) switch { 0 => (1, 0), 1 => (0, 1), 2 => (-1, 0), _ => (0, -1) };
            case "advance":
            case "retreat":
            {
                Monster? nearest = null;
                float best = float.MaxValue;
                foreach (NPC npc in player.currentLocation.characters)
                {
                    if (npc is not Monster m || m.Health <= 0)
                        continue;
                    float d = Vector2.DistanceSquared(m.Position, me);
                    if (d < best)
                    {
                        best = d;
                        nearest = m;
                    }
                }
                if (nearest is null)
                    return (0, 0);
                Vector2 to = nearest.Position - me;
                int sx = Math.Abs(to.X) > 24f ? Math.Sign(to.X) : 0;
                int sy = Math.Abs(to.Y) > 24f ? Math.Sign(to.Y) : 0;
                return Pattern == "advance" ? (sx, sy) : (-sx, -sy);
            }
            case "wander":
                if (Tick >= wanderUntil)
                {
                    wanderUntil = Tick + random.Next(15, 70);
                    wanderX = random.Next(-1, 2);
                    wanderY = random.Next(-1, 2);
                }
                return (wanderX, wanderY);
            default:
                return (0, 0);
        }
    }
}
