namespace Junimotone.Core;

/// <summary>Why the mine descent wants something in the farmer's hands, least pressing first.</summary>
public enum HandUse
{
    /// <summary>The weapon, in case something turns up on a walk.</summary>
    Ready,

    /// <summary>The pickaxe at a rock, or the weapon at a barrel or a weed.</summary>
    Work,

    /// <summary>Food, with nothing close by.</summary>
    Meal,

    /// <summary>The weapon, with a monster to deal with.</summary>
    Fight,

    /// <summary>Food, when health won't wait for the fight to end.</summary>
    UrgentMeal,
}

/// <summary>
/// When the toolbar may be turned to another row of the backpack. Only the row in front can be held, so an
/// item on another row means turning the toolbar, a tick a row, and that takes whatever was in front away
/// again. Several parts of the descent ask for things (the pickaxe at a rock, the weapon for a fight, food
/// for a meal); left to themselves, two that take turns asking can turn the toolbar back and forth for good
/// with nothing ever swung. These rules stop that:
/// <list type="bullet">
/// <item>having the weapon ready on a walk is never worth a turn;</item>
/// <item>after a turn for one item, a turn for another has to wait until the first has been used (a swing,
/// a meal), or <see cref="Dwell"/> ticks have gone by, unless it's for something more pressing.</item>
/// </list>
/// No game types, so it can be tested on its own.
/// </summary>
public sealed class HandRules
{
    /// <summary>How long a turn made for one item stands before a no more pressing request can undo it (ticks).</summary>
    public const int Dwell = 45;

    /// <summary>For the lab: false turns the toolbar for whoever asks, as before 1.10.</summary>
    public static bool Arbitrate = true;

    private object? turnedFor;
    private HandUse turnedUse;
    private int turnedTick;
    private bool used;

    /// <summary>Forget the last turn (a new descent).</summary>
    public void Reset()
    {
        turnedFor = null;
        used = false;
    }

    /// <summary>Whether the toolbar may be turned now to bring this item to the front.</summary>
    public bool MayTurn(object item, HandUse use, int tick)
    {
        if (!Arbitrate)
            return true;
        if (use == HandUse.Ready)
            return false;
        if (turnedFor is null || ReferenceEquals(turnedFor, item) || used)
            return true;
        return use > turnedUse || tick - turnedTick >= Dwell;
    }

    /// <summary>The toolbar was turned for this item.</summary>
    public void Turned(object item, HandUse use, int tick)
    {
        if (!ReferenceEquals(turnedFor, item))
        {
            turnedFor = item;
            turnedUse = use;
            used = false;
        }
        else if (use > turnedUse)
            turnedUse = use;
        turnedTick = tick;
    }

    /// <summary>This item was put to use (swung, eaten). If the toolbar was last turned for it, that turn has done its job.</summary>
    public void Used(object item)
    {
        if (ReferenceEquals(turnedFor, item))
            used = true;
    }
}
