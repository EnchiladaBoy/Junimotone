using Junimotone.Core;
using Junimotone.Mining;
using Microsoft.Xna.Framework;
using StardewValley;

namespace Junimotone.Walking;

/// <summary>
/// Takes the farmer through the gates in the player's fences: opens a shut one with the action button when
/// the way goes through it, and shuts it again once the farmer is past, so that no animal gets out. A gate
/// that stood open already is left open.
/// </summary>
internal sealed class GateKeeper
{
    /// <summary>What a shut gate costs on the way, in tiles of walking.</summary>
    public const float Work = 2f;

    /// <summary>How often a gate is pressed before it's taken for one that doesn't move.</summary>
    private const int Tries = 3;

    /// <summary>The gate this one opened and hasn't shut yet, and whether the farmer has been in it since.</summary>
    private Point? opened;
    private bool stoodIn;
    private Point pressed;
    private int tries;

    /// <summary>How many gates were gone through.</summary>
    public int Opened { get; private set; }

    public void Reset()
    {
        opened = null;
        tries = 0;
        Opened = 0;
    }

    /// <summary>The gate this one opened, while the farmer is still in the way of it shutting.</summary>
    public Point? InTheWayOf(GameLocation place, Farmer player) =>
        opened is Point gate && stoodIn && !IsShut(place, gate) && Utility.doesRectangleIntersectTile(player.GetBoundingBox(), gate.X, gate.Y) ? gate : null;

    /// <summary>Whether an object is a gate that's shut, and that the game would open: it needs a fence on both sides of it.</summary>
    public static bool IsShut(StardewValley.Object? thing) =>
        thing is Fence { isGate.Value: true } gate && !gate.isPassable() && gate.health.Value > 1f
        && gate.getDrawSum() is 110 or 1500 or 1000 or 500 or 100 or 10;

    private static bool IsShut(GameLocation place, Point tile) =>
        !place.objects.TryGetValue(new Vector2(tile.X, tile.Y), out StardewValley.Object? thing) || thing is not Fence { isGate.Value: true } || !thing.isPassable();

    /// <summary>Press a shut gate beside the farmer. False once it has been pressed a few times and stays shut.</summary>
    public bool Open(GameLocation place, Farmer player, Point tile)
    {
        if (tile != pressed)
        {
            pressed = tile;
            tries = 0;
        }
        if (++tries > Tries)
            return false;
        MineActions.Check(player, tile);
        if (!IsShut(place, tile))
        {
            opened = tile;
            stoodIn = false;
            tries = 0;
            Opened++;
        }
        return true;
    }

    /// <summary>Once the farmer is out of a gate this one opened: shut it. True while that's being done, and nothing else should be.</summary>
    public bool ShutBehind(GameLocation place, Farmer player)
    {
        if (opened is not Point gate)
            return false;
        if (IsShut(place, gate))
        {
            opened = null;   // somebody else has shut it, or it's gone
            return false;
        }
        if (Utility.doesRectangleIntersectTile(player.GetBoundingBox(), gate.X, gate.Y))
        {
            stoodIn = true;
            return false;
        }
        Point at = player.TilePoint;
        bool beside = FieldPlan.Steps(at.X, at.Y, gate.X, gate.Y) <= 1;
        if (!beside || tries >= Tries)
        {
            opened = null;
            tries = 0;
            return false;
        }
        if (!stoodIn)
            return false;   // about to go through
        if (!MineActions.CanAct(player))
            return true;
        tries++;
        MineActions.Check(player, gate);
        if (IsShut(place, gate))
        {
            opened = null;
            tries = 0;
        }
        return true;
    }
}
