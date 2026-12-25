namespace Junimotone.Core;

/// <summary>What the fishing loop does this tick.</summary>
public enum LoopStep
{
    /// <summary>Nothing.</summary>
    Wait,

    /// <summary>Put away the catch that's being held up (what a click does).</summary>
    PutCatchAway,

    /// <summary>Take the next item out of the catch's item menu (treasure, or a catch that didn't fit).</summary>
    TakeItem,

    /// <summary>Close the emptied item menu.</summary>
    CloseMenu,

    /// <summary>Start the next cast.</summary>
    Cast,

    /// <summary>Eat something before the next cast.</summary>
    Eat,
}

/// <summary>Why the fishing loop ended.</summary>
public enum LoopEnd
{
    /// <summary>It didn't.</summary>
    None,

    /// <summary>The player took over: walked off, reeled in an empty line, opened a menu, put the rod away, or switched it off.</summary>
    TakenOver,

    /// <summary>Another cast would leave the player exhausted.</summary>
    Tired,

    /// <summary>Something from the catch doesn't fit in the pack.</summary>
    PackFull,

    /// <summary>The game didn't get back to a state a cast can start from.</summary>
    Stuck,
}

/// <summary>What the loop can see of the game on one tick.</summary>
public readonly record struct LoopInput
{
    /// <summary>Keep-fishing is switched on, and the player is in the same place with the same rod in hand.</summary>
    public bool Enabled { get; init; }

    /// <summary>The player is holding the catch up, waiting for a click.</summary>
    public bool HoldingCatch { get; init; }

    /// <summary>The reeling minigame is open.</summary>
    public bool Minigame { get; init; }

    /// <summary>This cast got a bite that was hooked (so its end isn't the player reeling in an empty line).</summary>
    public bool Hooked { get; init; }

    /// <summary>The rod's own item menu is open: the treasure, or a catch that didn't fit in the pack.</summary>
    public bool CatchMenu { get; init; }

    /// <summary>That menu still has items in it.</summary>
    public bool MenuHasItems { get; init; }

    /// <summary>The next of those items fits in the pack.</summary>
    public bool NextItemFits { get; init; }

    /// <summary>An item is stuck to the cursor in that menu.</summary>
    public bool CursorHoldsItem { get; init; }

    /// <summary>Some other menu or a dialogue is open.</summary>
    public bool OtherMenu { get; init; }

    /// <summary>The rod is in use: charging, in the air, waiting, hooking, reeling, or showing the chest.</summary>
    public bool RodBusy { get; init; }

    /// <summary>The player is no longer standing where they cast from.</summary>
    public bool Moved { get; init; }

    /// <summary>The player could start a cast right now.</summary>
    public bool Free { get; init; }

    /// <summary>There's enough energy for another cast without becoming exhausted.</summary>
    public bool EnoughEnergy { get; init; }

    /// <summary>Energy is low, and there's something to eat.</summary>
    public bool Hungry { get; init; }
}

/// <summary>
/// Keeps the player fishing after their own first cast: put the catch away, take the treasure, eat if need be, cast again.
/// This is only the decision of what to do each tick; the caller reads the game and carries the steps out.
/// It ends as soon as the player takes over or it can't go on, and only the player's next cast restarts it.
/// </summary>
public sealed class CastLoop
{
    /// <summary>How long a catch is held up before it's put away (ticks; 60 a second).</summary>
    public const int HoldTicks = 50;

    /// <summary>How long the item menu is open before the first item is taken.</summary>
    public const int FirstTakeTicks = 30;

    /// <summary>The time between items, and before the emptied menu is closed.</summary>
    public const int NextTakeTicks = 12;

    /// <summary>How long the player stands free before the next cast: their chance to walk away.</summary>
    public const int RecastTicks = 30;

    /// <summary>Unable to cast for this long between casts means something else is going on.</summary>
    public const int StuckTicks = 180;

    /// <summary>How many times to try putting a catch away before giving up.</summary>
    public const int MaxPutAwayTries = 3;

    private bool castOut;
    private bool hooked;
    private int held;
    private int putAwayTries;
    private int menuTicks;
    private int taken;
    private int idle;
    private int blocked;

    /// <summary>Whether the loop is running.</summary>
    public bool Active { get; private set; }

    /// <summary>A cast started charging. The player's own cast starts the loop; the loop's casts carry it on.</summary>
    public void CastStarted(bool byLoop)
    {
        if (!byLoop)
            Active = true;
        castOut = true;
        hooked = false;
        held = putAwayTries = menuTicks = taken = idle = blocked = 0;
    }

    /// <summary>End the loop (the caller found a reason of its own).</summary>
    public void Stop() => Active = false;

    /// <summary>Decide this tick's step. <paramref name="end"/> is set when the loop ends on this tick.</summary>
    public LoopStep Tick(in LoopInput game, out LoopEnd end)
    {
        end = LoopEnd.None;
        if (!Active)
            return LoopStep.Wait;
        if (!game.Enabled)
            return End(LoopEnd.TakenOver, out end);
        if (game.Hooked)
            hooked = true;

        // The catch is held up: give it a moment on screen, then put it away.
        if (game.HoldingCatch)
        {
            castOut = true;
            hooked = true;
            if (game.Minigame || game.CatchMenu || game.OtherMenu || ++held < HoldTicks)
                return LoopStep.Wait;
            held = 0;
            if (++putAwayTries > MaxPutAwayTries)
                return End(LoopEnd.Stuck, out end);
            return LoopStep.PutCatchAway;
        }
        held = 0;

        if (game.Minigame)
        {
            castOut = true;
            hooked = true;
            return LoopStep.Wait;
        }

        // The treasure (or a catch that didn't fit): take the items one at a time, then close the menu.
        if (game.CatchMenu)
        {
            if (++menuTicks < (taken == 0 ? FirstTakeTicks : NextTakeTicks))
                return LoopStep.Wait;
            menuTicks = 0;
            if (game.CursorHoldsItem)
                return End(LoopEnd.PackFull, out end);
            if (!game.MenuHasItems)
                return LoopStep.CloseMenu;
            if (!game.NextItemFits)
                return End(LoopEnd.PackFull, out end);
            taken++;
            return LoopStep.TakeItem;
        }
        menuTicks = taken = 0;

        if (game.RodBusy)
        {
            castOut = true;
            idle = blocked = 0;
            return LoopStep.Wait;
        }

        // The rod is at rest. If the cast that just ended never hooked anything, the player pulled the line
        // in (or the bobber missed the water): that's them taking over.
        if (castOut)
        {
            castOut = false;
            if (!hooked)
                return End(LoopEnd.TakenOver, out end);
            hooked = false;
        }
        if (game.OtherMenu || game.Moved)
            return End(LoopEnd.TakenOver, out end);
        if (!game.Free)
            return ++blocked > StuckTicks ? End(LoopEnd.Stuck, out end) : LoopStep.Wait;
        blocked = 0;
        if (++idle < RecastTicks)
            return LoopStep.Wait;
        idle = 0;
        if (game.Hungry)
            return LoopStep.Eat;
        if (!game.EnoughEnergy)
            return End(LoopEnd.Tired, out end);
        return LoopStep.Cast;
    }

    private LoopStep End(LoopEnd why, out LoopEnd end)
    {
        Active = false;
        end = why;
        return LoopStep.Wait;
    }
}
