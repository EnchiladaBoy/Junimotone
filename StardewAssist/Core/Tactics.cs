using System;
using System.Collections.Generic;

namespace StardewAssist.Core;

/// <summary>A monster, as the tactics see it.</summary>
/// <param name="Box">Its hitbox now.</param>
/// <param name="Velocity">How it moved last tick, in pixels per tick. A guess at what it does next: it may stop or turn.</param>
/// <param name="Hurts">Whether touching it hurts.</param>
/// <param name="CanBeHit">Whether a swing connects with it (it's visible and nothing solid is in the way).</param>
/// <param name="HarmlessFor">How many more ticks it flashes from the last hit. Until then it can't be hit and can't hurt.</param>
/// <param name="WorthHitting">Whether swings actually damage it. An armoured bug isn't, but a hit still stops it hurting for a moment.</param>
/// <param name="Path">Which of <see cref="Scene.Paths"/> says exactly where it will be after each move, or -1 if its moves aren't known and <paramref name="Velocity"/> is all there is.</param>
/// <param name="SurpriseFrom">The tick from which it may land on the player however it's moving now (a leap it's winding up for).</param>
/// <param name="KnownFor">How many ticks ahead <paramref name="Path"/> can be trusted.</param>
/// <param name="Drift">For a monster with no known path: how far off a straight line it may stray toward the player, in pixels per tick (it may speed up or turn in).</param>
/// <param name="Alt">The first of <paramref name="Alts"/> more of <see cref="Scene.Paths"/> it may take instead (it may start walking, or stop). It ends up somewhere among them.</param>
/// <param name="Alts">How many other paths there are from <paramref name="Alt"/> on.</param>
/// <param name="Fraction">How far past its hitbox's whole-pixel corner it really is. The hitbox only moves once this adds up to a pixel.</param>
/// <param name="Dies">Whether one hit from this weapon is sure to kill it.</param>
public readonly record struct Foe(Box Box, Vec Velocity, bool Hurts, bool CanBeHit, int HarmlessFor = 0, bool WorthHitting = true, int Path = -1, int SurpriseFrom = int.MaxValue, int KnownFor = int.MaxValue, float Drift = 0f, int Alt = -1, int Alts = 1, Vec Fraction = default, bool Dies = false);

/// <summary>A shot that can hurt the player: one in the air, or one a monster is about to fire.</summary>
/// <param name="Box">Its hitbox now, or where it will appear.</param>
/// <param name="Velocity">Pixels per tick. Shots fly straight.</param>
/// <param name="Swattable">Whether a swing destroys it.</param>
/// <param name="Grow">How much wider its hitbox gets each tick.</param>
/// <param name="Delay">How many ticks until it's fired (0 for a shot already in the air).</param>
/// <param name="Source">For a shot not yet fired: which foe fires it, or -1.</param>
/// <param name="CancelBefore">For a shot not yet fired: hitting <paramref name="Source"/> before this tick stops it being fired at all.</param>
/// <param name="Reach">How many more ticks it flies before it fades out.</param>
public readonly record struct Shot(Box Box, Vec Velocity, bool Swattable, float Grow = 0f, int Delay = 0, int Source = -1, int CancelBefore = 0, int Reach = int.MaxValue);

public enum Act
{
    None,
    Block,
    Swing,
}

/// <summary>What to do this tick.</summary>
/// <param name="Direction">Which way to swing (0 up, 1 right, 2 down, 3 left).</param>
/// <param name="Target">The foe the swing is mainly for (an index into <see cref="Scene.Foes"/>), or -1 for a shot.</param>
public readonly record struct Choice(Act Act, int Direction = -1, int Target = -1);

/// <summary>Everything the tactics need to know about one moment of a fight.</summary>
public sealed class Scene
{
    /// <summary>The player's hitbox.</summary>
    public Box Player;

    /// <summary>The swing's hit checks for each direction, if a swing started now.</summary>
    public IReadOnlyList<IReadOnlyList<SwingFrame>> Frames = Array.Empty<IReadOnlyList<SwingFrame>>();

    /// <summary>How many ticks a swing holds the player before they can act again.</summary>
    public int SwingLock = 18;

    /// <summary>How long a monster flashes after this weapon hits it (ticks). It can't hurt until that ends.</summary>
    public int HitStun = 14;

    /// <summary>Whether a sword block could start right now.</summary>
    public bool BlockReady;

    /// <summary>With no block ready: how many ticks until one is (never, for a weapon that can't block).</summary>
    public int BlockReadyIn = int.MaxValue;

    /// <summary>Whether shots are swung at.</summary>
    public bool SwatShots = true;

    /// <summary>Which way the player faces now.</summary>
    public int Facing;

    /// <summary>How many more ticks the player can't be hurt (they flash after taking a hit).</summary>
    public int SafeFor;

    public readonly List<Foe> Foes = new();
    public readonly List<Shot> Shots = new();

    /// <summary>
    /// Known paths, for <see cref="Foe.Path"/>: entry n is the hitbox after n moves (entry 0 is now). Past
    /// the end, the monster is taken to stay where the path ends.
    /// </summary>
    public readonly List<Box[]> Paths = new();
}

/// <summary>
/// Decides when to block and when to swing. The ideas:
/// <list type="bullet">
/// <item>A block is never guessed. It starts on the tick a monster actually touches the player, so it can't
/// be wasted and the player is never stuck in one when something else arrives.</item>
/// <item>A swing holds the player still until it ends, and nothing can be blocked or knocked away in that
/// time. So a swing only starts when nothing it won't hit can reach the player before it's over.</item>
/// <item>A monster that has just been hit can't hurt for a moment. So when a monster touches the player and
/// no block is ready, a swing that hits it on its very first check stops that hit too.</item>
/// <item>With no block to fall back on, a swing also mustn't end just before something arrives that the
/// next swing couldn't reach in time.</item>
/// </list>
/// No game types, so it can be tested on its own.
/// </summary>
public static class Tactics
{
    /// <summary>How many ticks a block holds the player.</summary>
    public const int BlockLock = 31;

    /// <summary>How far ahead contact is looked for (ticks).</summary>
    public const int Horizon = 48;

    /// <summary>
    /// A monster within this many pixels counts as touching, whichever way it's drifting: a swing shifts the
    /// player a few pixels, which is enough to close the gap.
    /// </summary>
    public const float NearGap = 6f;

    /// <summary>Extra room around the player when timing shots: a swing shifts the player a few pixels.</summary>
    public const float ShotMargin = 3f;

    /// <summary>How deep into a swing's area a shot, or a monster on a known path, must be for the hit to count on.</summary>
    public const float Depth = 2f;

    /// <summary>
    /// When a monster touches the player and both a block and a clean counter-swing would stop it: swing,
    /// keeping the block for later (true), or block (false).
    /// </summary>
    public static bool PreferCounter = true;

    /// <summary>
    /// A swing started on a touch runs a tick longer than the flash it gives the monster, so a monster that
    /// comes straight back lands a hit as the swing ends. When that's so and a block is ready, block.
    /// </summary>
    public static bool BlockWhenExposed = true;

    /// <summary>
    /// A hit only keeps a monster harmless while it flashes. If that ends before the swing does (a slow
    /// sword, a club), a monster that was coming at the player may be back first. Between swings that are
    /// otherwise as good, take the one whose hit lands late enough in the swing that this can't happen.
    /// </summary>
    public static bool CountExposure = true;

    /// <summary>With no block ready: how soon a monster must be about to touch before a swing that merely should land is tried (ticks).</summary>
    public const int LikelyWindow = 9;

    private const int None = int.MaxValue;

    [ThreadStatic] private static int[]? foeContact;
    [ThreadStatic] private static int[]? foeLikely;
    [ThreadStatic] private static bool[]? foeLate;
    [ThreadStatic] private static int[]? shotContact;
    [ThreadStatic] private static bool[]? shotSavable;
    [ThreadStatic] private static bool[]? shotLater;
    [ThreadStatic] private static bool[]? shotNow;
    [ThreadStatic] private static bool[]? shotNext;

    /// <summary>
    /// How many of its moves until a box touches the player (0 = touching now), keeping its velocity, or
    /// <see cref="int.MaxValue"/> if it doesn't within <paramref name="horizon"/>.
    /// </summary>
    public static int MovesToContact(Box player, Box box, Vec velocity, int from, int horizon, float margin = 0f)
    {
        Box me = margin > 0f ? player.Inflate(margin) : player;
        for (int n = from; n <= horizon; n++)
        {
            if (me.Intersects(box.Offset(velocity * n)))
                return n;
        }
        return None;
    }

    /// <summary>Where a shot's hitbox is after <paramref name="n"/> ticks.</summary>
    public static Box ShotAt(in Shot shot, int n)
    {
        int flown = Math.Max(0, n - shot.Delay);
        float grow = shot.Grow * flown;
        return new Box(shot.Box.X + shot.Velocity.X * flown - grow / 2f, shot.Box.Y + shot.Velocity.Y * flown - grow / 2f, shot.Box.W + grow, shot.Box.H + grow);
    }

    /// <summary>Where a monster's hitbox is after <paramref name="n"/> of its moves, as far as is known.</summary>
    public static Box FoeAt(Scene s, in Foe foe, int n)
    {
        if (foe.Path >= 0)
            return OnPath(s, foe.Path, n);
        // Hitboxes sit on whole pixels.
        float x = MathF.Floor(foe.Box.X + foe.Fraction.X + foe.Velocity.X * n);
        float y = MathF.Floor(foe.Box.Y + foe.Fraction.Y + foe.Velocity.Y * n);
        return new Box(x, y, foe.Box.W, foe.Box.H);
    }

    private static Box OnPath(Scene s, int path, int n)
    {
        Box[] boxes = s.Paths[path];
        return boxes[Math.Min(n, boxes.Length - 1)];
    }

    /// <summary>The part two boxes share (empty, with no width or height, if they don't touch).</summary>
    private static Box Shared(Box a, Box b)
    {
        float x = Math.Max(a.X, b.X), y = Math.Max(a.Y, b.Y);
        return new Box(x, y, Math.Max(0f, Math.Min(a.X + a.W, b.X + b.W) - x), Math.Max(0f, Math.Min(a.Y + a.H, b.Y + b.H) - y));
    }

    /// <summary>
    /// The player is free to act and nothing is touching them: swing, or wait? Swings at monsters that are
    /// sure to be hit and at shots about to land, but not if that would leave the player stuck in the swing
    /// when something else arrives.
    /// </summary>
    public static Choice WhenFree(Scene s)
    {
        Prepare(s);
        int best = -1, bestHarm = 0, bestSaves = 0, bestTarget = -1;
        (int, int, int, int) bestKey = default;
        float bestDistance = float.MaxValue;
        for (int dir = 0; dir < s.Frames.Count; dir++)
        {
            Rate(s, dir, likely: false, out int worth, out int saves, out int harm, out int exposed, out int target, out float distance);
            if (worth == 0 && saves == 0)
                continue;
            // Least let through, then most stopped, then fewest that may be back before it ends, then most hit.
            var key = (harm, -saves, exposed, -worth);
            int order = best < 0 ? -1 : key.CompareTo(bestKey);
            bool better = order < 0
                || (order == 0 && dir == s.Facing && best != s.Facing)
                || (order == 0 && best != s.Facing && distance < bestDistance);
            if (better)
            {
                best = dir;
                bestKey = key;
                bestHarm = harm;
                bestSaves = saves;
                bestTarget = target;
                bestDistance = distance;
            }
        }

        if (best >= 0 && bestHarm == 0)
            return new Choice(Act.Swing, best, bestTarget);

        // Waiting has a price too: a shot that can be knocked away now but not by any later swing. Swing if
        // that lets less through than waiting would.
        int lost = 0;
        for (int i = 0; i < s.Shots.Count; i++)
        {
            if (shotContact![i] != None && shotNow![i] && !shotNext![i])
                lost++;
        }
        if (best >= 0 && bestHarm < lost)
            return new Choice(Act.Swing, best, bestTarget);

        // Something the swing won't stop would get through because of it. With a block ready, wait for the
        // touch and block it.
        if (s.BlockReady)
            return default;

        // No block to fall back on. Either the surest swing, if it stops at least as much as it lets
        // through; or the one that stops the most if every monster keeps coming as it is.
        int now = -1, nowTarget = -1, nowValue = 0;
        if (best >= 0 && bestSaves > 0 && bestSaves >= bestHarm)
        {
            now = best;
            nowTarget = bestTarget;
            nowValue = bestSaves - bestHarm;
        }
        for (int dir = 0; dir < s.Frames.Count; dir++)
        {
            Rate(s, dir, likely: true, out _, out int saves, out int harm, out _, out int target, out _);
            if (saves == 0 || saves < harm)
                continue;
            int value = saves - harm;
            if (now < 0 || value > nowValue)
            {
                now = dir;
                nowTarget = target;
                nowValue = value;
            }
        }
        if (now < 0)
            return default;

        return new Choice(Act.Swing, now, nowTarget);
    }

    /// <summary>
    /// A monster is touching the player right now and is about to hurt them. Block if a block is ready.
    /// Otherwise, or if a swing does the job as well, swing so the first check hits it: a monster that has
    /// just been hit can't hurt.
    /// </summary>
    /// <param name="toucher">Which foe is touching.</param>
    public static Choice OnContact(Scene s, int toucher)
    {
        Prepare(s);
        Foe foe = s.Foes[toucher];

        // The swing has to hit the toucher as it starts.
        int best = -1, bestHarm = 0;
        (int, int, int, int) bestKey = default;
        if (foe.CanBeHit && foe.HarmlessFor <= 0)
        {
            for (int dir = 0; dir < s.Frames.Count; dir++)
            {
                IReadOnlyList<SwingFrame> frames = s.Frames[dir];
                if (frames.Count == 0 || frames[0].Tick != 0 || !frames[0].Area.Intersects(foe.Box))
                    continue;
                Rate(s, dir, likely: false, out int worth, out int saves, out int harm, out int back, out _, out _);
                var key = (harm, -saves, back, -worth);
                int order = best < 0 ? -1 : key.CompareTo(bestKey);
                if (order < 0 || (order == 0 && dir == s.Facing))
                {
                    best = dir;
                    bestKey = key;
                    bestHarm = harm;
                }
            }
        }

        if (!s.BlockReady)
            return best >= 0 ? new Choice(Act.Swing, best, toucher) : default;

        // A block stops every monster for as long as it lasts, but not shots: count the ones it would let
        // through that could otherwise have been knocked away.
        int blockHarm = 0;
        for (int i = 0; i < s.Shots.Count; i++)
        {
            int contact = shotContact![i];
            if (contact == None || !shotSavable![i])
                continue;
            if (contact - 1 <= BlockLock || !CanSwatLater(s, i, BlockLock + 1))
                blockHarm++;
        }
        bool exposed = BlockWhenExposed && !foe.Dies && s.HitStun < s.SwingLock;
        if (best >= 0 && (bestHarm < blockHarm || (bestHarm == 0 && PreferCounter && !exposed)))
            return new Choice(Act.Swing, best, toucher);
        return new Choice(Act.Block);
    }

    /// <summary>
    /// The player is swinging themselves: which way should the swing go? The direction sure to hit the most
    /// monsters, or failing that, the one that reaches the most where they are right now. Returns no choice
    /// if nothing is in reach (the swing then goes where the player aimed it).
    /// </summary>
    public static Choice Aim(Scene s)
    {
        Choice sure = BestAim(s, stopped: false);
        return sure.Act == Act.Swing ? sure : BestAim(s, stopped: true);
    }

    private static Choice BestAim(Scene s, bool stopped)
    {
        int best = -1, bestCount = 0, bestTarget = -1;
        float bestDistance = float.MaxValue;
        Vec me = s.Player.Center;
        for (int dir = 0; dir < s.Frames.Count; dir++)
        {
            int count = 0, target = -1;
            float distance = float.MaxValue;
            for (int i = 0; i < s.Foes.Count; i++)
            {
                Foe foe = s.Foes[i];
                if (!foe.CanBeHit || !foe.WorthHitting)
                    continue;
                bool hit;
                if (stopped)
                {
                    var still = new Target(foe.Box, default);
                    hit = SwingMath.FirstSureHit(s.Frames[dir], in still, Math.Max(0, foe.HarmlessFor)) >= 0;
                }
                else
                {
                    hit = FirstHit(s, i, s.Frames[dir], 0) >= 0;
                }
                if (!hit)
                    continue;
                count++;
                float d = (foe.Box.Center - me).Length;
                if (d < distance)
                {
                    distance = d;
                    target = i;
                }
            }
            if (count == 0)
                continue;
            bool better = count > bestCount
                || (count == bestCount && dir == s.Facing && best != s.Facing)
                || (count == bestCount && best != s.Facing && distance < bestDistance);
            if (better)
            {
                best = dir;
                bestCount = count;
                bestTarget = target;
                bestDistance = distance;
            }
        }
        return best >= 0 ? new Choice(Act.Swing, best, bestTarget) : default;
    }

    /// <summary>
    /// The tick of the first hit check, in a swing started <paramref name="start"/> ticks from now, that is
    /// sure to reach a foe; or -1. A foe on a known path is hit where the path puts it (with two possible
    /// paths, where both put it). Any other must be inside the check's area whether it stops or keeps
    /// going, and only a swing started now can promise that.
    /// </summary>
    /// <param name="sure">False to go by the likelier path alone.</param>
    private static int FirstHit(Scene s, int index, IReadOnlyList<SwingFrame> frames, int start, bool sure = true)
    {
        Foe foe = s.Foes[index];
        if (!foe.CanBeHit)
            return -1;
        int notBefore = Math.Max(0, foe.HarmlessFor);
        if (foe.Path < 0)
        {
            if (start != 0)
                return -1;
            var asTarget = new Target(foe.Box, foe.Velocity);
            return SwingMath.FirstSureHit(frames, in asTarget, notBefore);
        }
        for (int i = 0; i < frames.Count; i++)
        {
            int tick = start + frames[i].Tick;
            if (tick < notBefore || tick > foe.KnownFor)
                continue;
            Box at = OnPath(s, foe.Path, tick);
            if (sure && foe.Alt >= 0)
            {
                for (int other = 0; other < foe.Alts; other++)
                    at = Shared(at, OnPath(s, foe.Alt + other, tick));
                if (at.W <= 0f || at.H <= 0f)
                    continue;
            }
            if (tick > 0)
            {
                if (at.W <= 2 * Depth || at.H <= 2 * Depth)
                    continue;
                at = at.Inflate(-Depth);
            }
            if (frames[i].Area.Intersects(at))
                return tick;
        }
        return -1;
    }

    /// <summary>
    /// Whether a swing started once this one is over could still reach a foe by the time it touches. For a
    /// foe with no known path that's a fair guess, not a promise.
    /// </summary>
    /// <param name="free">
    /// The tick this swing ends on. A swing can start on that very tick only as the answer to a touch, with
    /// its first check; from the tick after, any swing can start.
    /// </param>
    private static bool CanHitLater(Scene s, int index, int free, int contact)
    {
        Foe foe = s.Foes[index];
        if (!foe.CanBeHit)
            return false;
        int notBefore = Math.Max(0, foe.HarmlessFor);
        for (int start = free; start <= contact; start++)
        {
            bool answer = start == free;
            if (answer && contact != free)
                continue;
            for (int dir = 0; dir < s.Frames.Count; dir++)
            {
                IReadOnlyList<SwingFrame> frames = s.Frames[dir];
                if (foe.Path >= 0)
                {
                    int hit = FirstHit(s, index, frames, start);
                    if (hit >= 0 && hit <= contact && (!answer || hit == start))
                        return true;
                    continue;
                }
                for (int i = 0; i < frames.Count; i++)
                {
                    int tick = start + frames[i].Tick;
                    if (tick < notBefore || tick > contact || (answer && frames[i].Tick != 0))
                        continue;
                    if (frames[i].Area.Intersects(foe.Box.Offset(foe.Velocity * tick).Inflate(-Depth)))
                        return true;
                }
            }
        }
        return false;
    }

    /// <summary>
    /// Whether a swing started <paramref name="start"/> ticks from now stops a shot: by knocking it out of
    /// the air before it lands, or by hitting the monster about to fire it before it does.
    /// </summary>
    private static bool Stops(Scene s, int index, IReadOnlyList<SwingFrame> frames, int start)
    {
        Shot shot = s.Shots[index];
        int contact = shotContact![index];
        if (shot.Source >= 0 && shot.Delay > 0)
        {
            int hit = FirstHit(s, shot.Source, frames, start);
            if (hit >= 0 && (hit < shot.CancelBefore || (hit < shot.Delay && s.Foes[shot.Source].Dies)))
                return true;
            // Too late to call the shot off but before it leaves: the knock moves the monster, the shot
            // starts from somewhere else, and this swing can't be counted on to meet it.
            if (MayHitBefore(s, shot.Source, frames, start, shot.Delay))
                return false;
        }
        if (!shot.Swattable || !s.SwatShots)
            return false;
        for (int i = 0; i < frames.Count; i++)
        {
            // The check at tick k sees the shot after k of its moves; it lands on the move after that.
            int tick = start + frames[i].Tick;
            if (tick < shot.Delay || tick > contact - 1)
                continue;
            if (frames[i].Area.Intersects(ShotAt(in shot, tick).Inflate(-Depth)))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Whether any hit check of a swing started <paramref name="start"/> ticks from now might touch a foe
    /// before tick <paramref name="before"/>. Errs on the side of yes.
    /// </summary>
    private static bool MayHitBefore(Scene s, int index, IReadOnlyList<SwingFrame> frames, int start, int before)
    {
        Foe foe = s.Foes[index];
        if (!foe.CanBeHit)
            return false;
        int notBefore = Math.Max(0, foe.HarmlessFor);
        for (int i = 0; i < frames.Count; i++)
        {
            int tick = start + frames[i].Tick;
            if (tick < notBefore || tick >= before)
                continue;
            Box at = foe.Path >= 0 ? OnPath(s, foe.Path, tick) : foe.Box.Offset(foe.Velocity * tick);
            if (frames[i].Area.Intersects(at.Inflate(Depth)))
                return true;
        }
        return false;
    }

    /// <summary>Whether some swing started <paramref name="from"/> ticks from now or later still stops a shot.</summary>
    private static bool CanSwatLater(Scene s, int index, int from)
    {
        int contact = shotContact![index];
        for (int start = Math.Max(1, from); start <= contact - 1; start++)
        {
            for (int dir = 0; dir < s.Frames.Count; dir++)
            {
                if (Stops(s, index, s.Frames[dir], start))
                    return true;
            }
        }
        return false;
    }

    /// <summary>Work out when each monster and shot would reach the player if nothing is done, and which shots can be stopped at all.</summary>
    private static void Prepare(Scene s)
    {
        if (foeContact is null || foeContact.Length < s.Foes.Count)
        {
            int size = Math.Max(16, s.Foes.Count * 2);
            foeContact = new int[size];
            foeLikely = new int[size];
            foeLate = new bool[size];
        }
        if (shotContact is null || shotContact.Length < s.Shots.Count)
        {
            int size = Math.Max(16, s.Shots.Count * 2);
            shotContact = new int[size];
            shotSavable = new bool[size];
            shotLater = new bool[size];
            shotNow = new bool[size];
            shotNext = new bool[size];
        }

        // A swing's last check comes this long after it starts: the least warning needed to reach
        // something coming from the far side.
        int follow = 0;
        for (int dir = 0; dir < s.Frames.Count; dir++)
        {
            if (s.Frames[dir].Count > 0)
                follow = Math.Max(follow, s.Frames[dir][s.Frames[dir].Count - 1].Tick);
        }
        int blockIn = s.BlockReady ? 0 : s.BlockReadyIn;

        for (int i = 0; i < s.Foes.Count; i++)
        {
            Foe foe = s.Foes[i];
            foeLate![i] = false;
            if (!foe.Hurts)
            {
                foeContact[i] = foeLikely![i] = None;
                continue;
            }
            int from = Math.Max(Math.Max(0, foe.HarmlessFor), s.SafeFor);
            int likely = None, moves = None;
            for (int n = from; n <= Horizon; n++)
            {
                Box at = FoeAt(s, in foe, n);
                if (s.Player.Intersects(at))
                    likely = n;
                if (moves == None)
                {
                    // At the soonest: by its other path, or straying in from a straight line.
                    bool touches = likely != None
                        || (foe.Path < 0 && foe.Drift > 0f && s.Player.Intersects(at.Inflate(foe.Drift * n)));
                    for (int other = 0; !touches && foe.Path >= 0 && foe.Alt >= 0 && other < foe.Alts; other++)
                        touches = s.Player.Intersects(OnPath(s, foe.Alt + other, n));
                    if (touches)
                        moves = n;
                }
                if (likely != None)
                    break;
            }
            // Close enough to touch whichever way it turns.
            if (likely > from && s.Player.Inflate(NearGap).Intersects(foe.Box))
                likely = from;
            moves = Math.Min(moves, likely);
            bool surprise = foe.SurpriseFrom != None && Math.Max(from, foe.SurpriseFrom) < moves;
            if (surprise)
                moves = Math.Max(from, foe.SurpriseFrom);
            foeContact[i] = moves;
            foeLikely![i] = likely;

            // It arrives soon after a swing started now would end, with no block ready by then. Unless the
            // next swing could reach it in time, this one must deal with it or not start.
            if (moves != None && moves >= s.SwingLock && moves < s.SwingLock + follow && blockIn > moves)
                foeLate[i] = surprise || !CanHitLater(s, i, s.SwingLock, moves);
        }

        Box me = s.Player.Inflate(ShotMargin);
        for (int i = 0; i < s.Shots.Count; i++)
        {
            shotContact[i] = LandsAfter(s, s.Shots[i], me);
            JudgeShot(s, i);
            if (shotContact[i] == None || shotSavable![i])
                continue;
            // Allowing for the player shifting, nothing gets to it in time. Going by where the player
            // stands right now, something might, and trying costs nothing.
            int exact = LandsAfter(s, s.Shots[i], s.Player);
            if (exact != shotContact[i])
            {
                shotContact[i] = exact;
                JudgeShot(s, i);
            }
        }
    }

    /// <summary>
    /// How many of its moves until a shot lands on the player, or <see cref="int.MaxValue"/>. A shot lands on
    /// the move that first brings it onto them; one that isn't headed their way never does.
    /// </summary>
    private static int LandsAfter(Scene s, in Shot shot, Box me)
    {
        int first = Math.Max(shot.Delay + 1, s.SafeFor + 1);
        long last = Math.Min((long)shot.Delay + Math.Min(shot.Reach, Horizon), int.MaxValue - 1);
        for (int n = first; n <= last; n++)
        {
            if (me.Intersects(ShotAt(in shot, n)))
                return n;
        }
        return None;
    }

    /// <summary>Work out when a shot can still be stopped: by a swing now, by a later one, by one after a swing started now.</summary>
    private static void JudgeShot(Scene s, int i)
    {
        if (shotContact![i] == None)
        {
            shotSavable![i] = shotLater![i] = shotNow![i] = shotNext![i] = false;
            return;
        }
        // Nothing answers a shot as it lands, so after a swing the next one starts a tick after it ends.
        shotLater![i] = CanSwatLater(s, i, s.SwingLock + 1);
        shotNext![i] = shotLater[i] || CanSwatLater(s, i, 1);
        bool now = false;
        for (int dir = 0; dir < s.Frames.Count && !now; dir++)
            now = Stops(s, i, s.Frames[dir], 0);
        shotNow![i] = now;
        shotSavable![i] = now || shotNext[i];
    }

    /// <summary>
    /// The tick of the first hit check, in a swing started <paramref name="start"/> ticks from now, that
    /// reaches a foe by the time it touches if it keeps moving as it is; or -1. A foe with no known path
    /// is only counted on this way when it's about to touch, or already close enough to.
    /// </summary>
    private static int LikelyHit(Scene s, int index, IReadOnlyList<SwingFrame> frames, int start, int contact)
    {
        Foe foe = s.Foes[index];
        if (!foe.CanBeHit)
            return -1;
        if (foe.Path >= 0)
        {
            int onPath = FirstHit(s, index, frames, start, sure: false);
            return onPath >= 0 && onPath <= contact ? onPath : -1;
        }
        if (contact - start > LikelyWindow && !s.Player.Inflate(NearGap).Intersects(foe.Box))
            return -1;
        int notBefore = Math.Max(0, foe.HarmlessFor);
        for (int i = 0; i < frames.Count; i++)
        {
            int tick = start + frames[i].Tick;
            if (tick < notBefore || tick > contact)
                continue;
            if (frames[i].Area.Intersects(foe.Box.Offset(foe.Velocity * tick)))
                return tick;
        }
        return -1;
    }

    /// <summary>What a swing in one direction, started now, would do.</summary>
    /// <param name="likely">Go by what each monster most likely does (it keeps moving as it is) rather than by the worst it could do.</param>
    /// <param name="worth">How many monsters worth hitting it's sure to hit.</param>
    /// <param name="saves">How many things on their way to the player it stops in time.</param>
    /// <param name="harm">How many things get through because of it: they arrive before it ends, or just after with no way left to stop them.</param>
    /// <param name="exposed">How many of the monsters it stops could be back before it ends (see <see cref="CountExposure"/>).</param>
    /// <param name="target">The nearest monster it hits, or -1.</param>
    private static void Rate(Scene s, int dir, bool likely, out int worth, out int saves, out int harm, out int exposed, out int target, out float distance)
    {
        worth = saves = harm = exposed = 0;
        target = -1;
        distance = float.MaxValue;
        IReadOnlyList<SwingFrame> frames = s.Frames[dir];
        Vec me = s.Player.Center;

        for (int i = 0; i < s.Foes.Count; i++)
        {
            Foe foe = s.Foes[i];
            int contact = likely ? foeLikely![i] : foeContact![i];
            bool threat = contact != None && (contact < s.SwingLock || (!likely && foeLate![i]));
            int hit;
            if (likely && foe.Path < 0)
                hit = threat ? LikelyHit(s, i, frames, 0, contact) : -1;
            else
                hit = FirstHit(s, i, frames, 0, sure: !likely);

            if (hit >= 0)
            {
                if (foe.WorthHitting)
                    worth++;
                float d = (foe.Box.Center - me).Length;
                if (d < distance && (foe.WorthHitting || threat))
                {
                    distance = d;
                    target = i;
                }
            }
            if (threat)
            {
                // Hit in time, it can't hurt until the flash ends. If the swing goes on past that, it may be back.
                if (hit >= 0 && hit <= contact)
                {
                    saves++;
                    if (CountExposure && !foe.Dies && hit + s.HitStun < s.SwingLock)
                        exposed++;
                }
                else
                {
                    harm++;
                }
            }
        }

        for (int i = 0; i < s.Shots.Count; i++)
        {
            int contact = shotContact![i];
            if (contact == None)
                continue;
            if (Stops(s, i, frames, 0))
                saves++;
            else if (shotSavable![i] && (contact - 1 <= s.SwingLock || !shotLater![i]))
                harm++;   // it could have been stopped, but not by this swing and not after it
        }
    }
}
