using System.Reflection;
using StardewValley;
using StardewValley.Util;

namespace Junimotone.Mining;

/// <summary>
/// Holds the movement keys for the mine descent. The game asks this each tick which movement buttons are
/// down (its own slot for simulated input, <c>Game1.inputSimulator</c>), so the farmer walks exactly as
/// with a keyboard: the game's speed, the game's collisions. It presses nothing else. If the player is
/// holding a movement key themselves, theirs wins and <see cref="PlayerSteering"/> is set.
/// </summary>
internal sealed class PilotInput : IInputSimulator
{
    /// <summary>The game's slot for simulated input. Missing only if a game update removes it.</summary>
    private static readonly FieldInfo? SimulatorField = FindSimulatorField();

    /// <summary>The keys to hold: -1, 0 or 1 across and down.</summary>
    public int MoveX, MoveY;

    /// <summary>The player touched the movement keys since this was last cleared.</summary>
    public bool PlayerSteering;

    /// <summary>
    /// Let go of the tool button on the next tick the game reads input. An upgraded hoe or watering can
    /// charges for as long as the button is held and only acts when it's let go; letting go at once makes it
    /// act on the one tile.
    /// </summary>
    public bool ReleaseTool;

    /// <summary>Whether the game has the input slot at all.</summary>
    public static bool Available => SimulatorField is not null;

    /// <summary>Whether this is what the game is reading movement from right now.</summary>
    public bool Installed => SimulatorField is not null && ReferenceEquals(SimulatorField.GetValue(null), this);

    /// <summary>Whether something else (a debug command) has the slot.</summary>
    public bool SlotTaken => SimulatorField?.GetValue(null) is { } current && !ReferenceEquals(current, this);

    /// <summary>Start being read by the game. False if the slot is missing or taken.</summary>
    public bool Install()
    {
        if (SimulatorField is null || SlotTaken)
            return false;
        SimulatorField.SetValue(null, this);
        return true;
    }

    /// <summary>Stop holding anything and give the slot back.</summary>
    public void Remove()
    {
        MoveX = MoveY = 0;
        ReleaseTool = false;
        if (Installed)
            SimulatorField!.SetValue(null, null);
    }

    public void SimulateInput(ref bool actionButtonPressed, ref bool switchToolButtonPressed, ref bool useToolButtonPressed, ref bool useToolButtonReleased,
        ref bool addItemToInventoryButtonPressed, ref bool cancelButtonPressed,
        ref bool moveUpPressed, ref bool moveRightPressed, ref bool moveLeftPressed, ref bool moveDownPressed,
        ref bool moveUpReleased, ref bool moveRightReleased, ref bool moveLeftReleased, ref bool moveDownReleased,
        ref bool moveUpHeld, ref bool moveRightHeld, ref bool moveLeftHeld, ref bool moveDownHeld)
    {
        if (ReleaseTool)
        {
            ReleaseTool = false;
            useToolButtonReleased = true;
        }

        // The flags come in holding the player's real input. If they're steering, leave it all to them.
        if (moveUpHeld || moveRightHeld || moveLeftHeld || moveDownHeld)
        {
            PlayerSteering = true;
            return;
        }
        moveUpHeld = MoveY < 0;
        moveDownHeld = MoveY > 0;
        moveLeftHeld = MoveX < 0;
        moveRightHeld = MoveX > 0;
    }

    private static FieldInfo? FindSimulatorField()
    {
        try
        {
            FieldInfo? field = typeof(Game1).GetField("inputSimulator", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            return field is not null && field.FieldType == typeof(IInputSimulator) ? field : null;
        }
        catch
        {
            return null;
        }
    }
}
