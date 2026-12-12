using System;
using Microsoft.Xna.Framework;
using StardewAssist.Core;
using StardewValley;
using StardewValley.Monsters;

namespace StardewAssist.Combat;

/// <summary>What a monster is about to do, as far as the game's own rules settle it.</summary>
internal struct Outlook
{
    /// <summary>Whether the path was filled in: where the monster's hitbox will be after each of its moves.</summary>
    public bool Known;

    /// <summary>The tick from which it may land on the player however it's moving now, or <see cref="int.MaxValue"/>.</summary>
    public int SurpriseFrom;

    /// <summary>If not negative: how many ticks until it can be hit and can hurt (a spider is neither while it's in the air).</summary>
    public int HarmlessFor;

    /// <summary>How many ticks ahead the path can be trusted. Past that the monster may do something else.</summary>
    public int KnownFor;

    /// <summary>How many more paths were filled in: other things it may do (start walking one way or the other, or stop). It ends up among them.</summary>
    public int Alts;

    /// <summary>The path is a slide from a knock or a leap, going by the speed the monster carries.</summary>
    public bool Slides;

    /// <summary>Whether it is about to fire <see cref="Shot"/>.</summary>
    public bool Fires;

    /// <summary>The shot it's about to fire. <see cref="Core.Shot.Source"/> is left for the caller to fill in.</summary>
    public Shot Shot;
}

/// <summary>
/// Reads ahead from what monsters are doing right now. Most monsters only have a speed and a direction, and
/// where they go next is a guess. But some moves are settled once they start: a slime crouching to leap, a
/// spider in the air, a squid's dash, a Putrid Ghost's charge and the spit that follows, and any monster
/// sliding from a knock. For those this works out exactly where the monster will be, tick by tick, by
/// following the same steps the game does.
/// </summary>
internal static class Foresight
{
    /// <summary>The game counts these timers down by whole milliseconds, 16 each tick.</summary>
    public const int TimerStep = 16;

    /// <summary>One tick as animations count it (they use the exact frame time, not whole milliseconds).</summary>
    private const float FrameMs = 16.666668f;

    /// <summary>The same step in seconds, for timers kept that way.</summary>
    private const float FrameSeconds = 0.0166667f;

    /// <summary>One tick in seconds, as the game's timers that count in seconds see it.</summary>
    private const float TickSeconds = 0.0166667f;

    private const double TickMs = 16.6667;
    private const int None = int.MaxValue;

    /// <summary>How fast a slime's leap can start (pixels per tick), and how far it can carry.</summary>
    private const float SlimeLeapSpeed = 36f;

    /// <summary>How fast a Blue Squid's dash can start (pixels per tick).</summary>
    private const float SquidDashSpeed = 50f;

    /// <summary>
    /// Work out what a monster does next. If its moves are settled, <paramref name="path"/> is filled in:
    /// entry n is its hitbox after n moves, entry 0 being now.
    /// </summary>
    /// <param name="lastMove">How far it moved last tick.</param>
    /// <param name="alts">Two more paths, filled in when there are other things it may do (see <see cref="Outlook.Alts"/>).</param>
    public static Outlook Predict(Monster monster, Farmer player, Vec lastMove, Box[] path, Box[][] alts)
    {
        var outlook = new Outlook { SurpriseFrom = None, HarmlessFor = -1, KnownFor = None };
        // Only the host runs monsters' thinking; on a farmhand's game their timers aren't kept up to date.
        if (!Game1.IsMasterGame)
            return outlook;

        Rectangle box = monster.GetBoundingBox();
        if (monster.stunTime.Value > 0 && (int)(monster.stunTime.Value / TickMs) >= path.Length)
        {
            // Frozen in place for as far ahead as matters.
            Hold(path, MonsterTracker.ToBox(box), 0);
            outlook.Known = true;
            return outlook;
        }

        switch (monster)
        {
            case Ghost ghost when ghost.variant.Value == Ghost.GhostVariant.Putrid && ghost.currentState.Value >= 1:
                PutridGhost(ghost, player, box, path, ref outlook);
                return outlook;

            case Leaper spider when spider.leaping.Value:
                SpiderLeap(spider, box, path, ref outlook);
                return outlook;

            case GreenSlime slime when slime.readyToJump > 0:
                SlimeWindUp(slime, player, box, path, ref outlook);
                return outlook;

            case BlueSquid squid:
                Squid(squid, player, box, path, ref outlook);
                return outlook;

            case Bat bat when bat.canLunge.Value && (bat.lungeTimer > 0 || bat.lungeVelocity.LengthSquared() > 0f):
                Lunge(bat, player, lastMove, box, path, ref outlook);
                return outlook;

            case Skeleton skeleton when skeleton.throwing.Value:
                Throw(skeleton, player, box, path, ref outlook);
                return outlook;

            case Shooter sniper when sniper.shooting.Value && sniper.shotsLeft > 0 && sniper.nextShot > 0f:
                TakeAim(sniper, box, path, ref outlook);
                return outlook;
        }

        // Thrown by a knock or its own leap: it slides on, slowing by a fixed share each tick. Flying
        // monsters steer by the same numbers all the time, so for them it says nothing; and a few kinds
        // move by rules of their own and never slide.
        if (!monster.isGlider.Value && monster is not (Leaper or Spiker or LavaLurk or Shooter)
            && (Math.Abs(monster.xVelocity) >= 2f || Math.Abs(monster.yVelocity) >= 2f))
        {
            Slide(monster, player, lastMove, box, path, alts[0], alts[1]);
            outlook.Known = true;
            outlook.Alts = 2;
            outlook.Slides = true;
        }
        return outlook;
    }

    /// <summary>
    /// A Putrid Ghost that has croaked: it waits half a second, charges straight at the player at 10 pixels
    /// a tick until it's within 80 pixels both ways, stops for three ticks and spits where it's facing.
    /// Hitting it before it stops calls the whole thing off.
    /// </summary>
    private static void PutridGhost(Ghost ghost, Farmer player, Rectangle box, Box[] path, ref Outlook outlook)
    {
        int state = ghost.currentState.Value;
        float timer = ghost.stateTimer;
        Vector2 position = ghost.Position;
        Vector2 boxOffset = new(box.X - position.X, box.Y - position.Y);
        Vector2 standOffset = ghost.getStandingPosition() - position;
        Vector2 playerPosition = player.Position;
        Vector2 playerStanding = player.getStandingPosition();
        Vector2 velocity = new(ghost.xVelocity, -ghost.yVelocity);
        float keep = ghost.Slipperiness < 1000 ? 1f - 1f / Math.Max(1, ghost.Slipperiness) : 1f;
        int stops = state >= 3 ? 0 : -1;
        int fires = -1;
        int spentUntil = -1;
        Vector2 firedFrom = default;

        path[0] = MonsterTracker.ToBox(box);
        for (int n = 1; n < path.Length; n++)
        {
            // Each tick it first moves at the speed set the tick before, then thinks.
            position += velocity;
            if (timer > 0f)
            {
                timer -= TickSeconds;
                if (timer <= 0f)
                    timer = 0f;
            }
            switch (state)
            {
                case 1:
                    velocity = Vector2.Zero;
                    if (timer <= 0f)
                        state = 2;
                    break;

                case 2:
                    if (Math.Abs(playerPosition.X - position.X) < 80f && Math.Abs(playerPosition.Y - position.Y) < 80f)
                    {
                        state = 3;
                        timer = 0.05f;
                        velocity = Vector2.Zero;
                        stops = n;
                    }
                    else
                    {
                        Vector2 toPlayer = playerStanding - (position + standOffset);
                        if (toPlayer.LengthSquared() == 0f)
                        {
                            state = 3;
                            timer = 0.15f;
                            stops = n;
                        }
                        else
                        {
                            toPlayer.Normalize();
                            velocity = toPlayer * 10f;
                        }
                    }
                    break;

                case 3:
                    velocity = Vector2.Zero;
                    if (timer <= 0f && fires < 0)
                    {
                        state = 4;
                        timer = 1f;
                        fires = n;
                        firedFrom = position;
                    }
                    break;

                default:
                    // Spent. It hangs there for a second (sliding on if it was knocked), then goes back to
                    // drifting after the player.
                    velocity *= keep;
                    if (state == 4 && timer <= 0f && spentUntil < 0)
                        spentUntil = n;
                    break;
            }
            path[n] = new Box((int)position.X + boxOffset.X, (int)position.Y + boxOffset.Y, box.Width, box.Height);
        }
        outlook.Known = true;
        if (spentUntil >= 0)
            outlook.KnownFor = spentUntil;

        if (fires < 0)
            return;
        // The spit: a 21-pixel shot from the ghost's own position, 6 pixels a tick along whichever of the
        // four directions points most nearly at the player, growing as it goes and fading after 192 pixels.
        Vector2 standing = firedFrom + standOffset;
        int dx = (int)(playerStanding.X - (int)standing.X);
        int dy = (int)(playerStanding.Y - (int)standing.Y);
        Vec direction = dx > Math.Abs(dy) ? new Vec(1, 0)
            : Math.Abs(dx) > Math.Abs(dy) ? new Vec(-1, 0)
            : dy > 0 ? new Vec(0, 1)
            : new Vec(0, -1);
        outlook.Fires = true;
        outlook.Shot = new Shot(
            Box: new Box((int)firedFrom.X + 22, (int)firedFrom.Y + 22, 21, 21),
            Velocity: direction * 6f,
            Swattable: true,
            Grow: 1.05f,
            Delay: fires,
            Source: -1,
            CancelBefore: Math.Max(0, stops - 1),   // a tick in hand: the charge's end can't be told to the pixel
            Reach: 32);
    }

    /// <summary>A spider in the air: it glides in a straight line to where it will land, and until then nothing can touch it and it can't hurt.</summary>
    private static void SpiderLeap(Leaper spider, Rectangle box, Box[] path, ref Outlook outlook)
    {
        Vector2 position = spider.Position;
        Vector2 boxOffset = new(box.X - position.X, box.Y - position.Y);
        Vector2 from = spider.leapStartPosition.Value;
        Vector2 to = spider.leapEndPosition.Value;
        float progress = spider.leapProgress.Value;
        float duration = Math.Max(0.01f, spider.leapDuration.Value);
        int lands = -1;

        path[0] = MonsterTracker.ToBox(box);
        for (int n = 1; n < path.Length; n++)
        {
            if (lands < 0)
            {
                progress += TickSeconds / duration;
                if (progress >= 1f)
                {
                    progress = 1f;
                    lands = n;
                }
                position = new Vector2(from.X + (to.X - from.X) * progress, from.Y + (to.Y - from.Y) * progress);
            }
            path[n] = new Box((int)position.X + boxOffset.X, (int)position.Y + boxOffset.Y, box.Width, box.Height);
        }
        outlook.Known = true;
        outlook.HarmlessFor = lands < 0 ? path.Length : lands;
    }

    /// <summary>
    /// A slime crouched to leap: it stays put until the crouch ends, then flies at the player, anywhere from
    /// slowly to very fast. Hitting it first calls the leap off.
    /// </summary>
    private static void SlimeWindUp(GreenSlime slime, Farmer player, Rectangle box, Box[] path, ref Outlook outlook)
    {
        // It doesn't walk while crouched, but it may still be sliding from before.
        Slide(slime, player, default, box, path, null, null);
        outlook.Known = true;
        int leapsAt = (slime.readyToJump + TimerStep - 1) / TimerStep;
        outlook.KnownFor = leapsAt;
        outlook.SurpriseFrom = EarliestArrival(box, player.GetBoundingBox(), leapsAt + 1, SlimeLeapSpeed, SlimeLeapSpeed * 10f);
    }

    /// <summary>
    /// A Blue Squid moves only by dashing: it thrusts at the player at 25 to 50 pixels a tick, glides to a
    /// stop, and can't thrust again for half a second after.
    /// </summary>
    private static void Squid(BlueSquid squid, Farmer player, Rectangle box, Box[] path, ref Outlook outlook)
    {
        Vector2 velocity = new(squid.xVelocity, -squid.yVelocity);
        float keep = squid.Slipperiness < 1000 ? 1f - 1f / Math.Max(1, squid.Slipperiness) : 1f;
        Vector2 position = new(box.X, box.Y);
        int rests = Math.Abs(velocity.X) <= 1f && Math.Abs(velocity.Y) <= 1f ? 0 : -1;

        path[0] = MonsterTracker.ToBox(box);
        for (int n = 1; n < path.Length; n++)
        {
            position += velocity;
            velocity *= keep;
            if (Math.Abs(velocity.X) <= 0.05f)
                velocity.X = 0f;
            if (Math.Abs(velocity.Y) <= 0.05f)
                velocity.Y = 0f;
            if (rests < 0 && Math.Abs(velocity.X) <= 1f && Math.Abs(velocity.Y) <= 1f)
                rests = n;
            path[n] = new Box((int)position.X, (int)position.Y, box.Width, box.Height);
        }
        outlook.Known = true;
        if (rests < 0)
            return;
        // Its wait before the next thrust only counts down while it's at rest.
        int wait = (int)(Math.Max(0f, squid.canMoveTimer) / TickMs);
        outlook.KnownFor = rests + wait;
        Rectangle restingBox = new((int)path[rests].X, (int)path[rests].Y, box.Width, box.Height);
        float reach = SquidDashSpeed * Math.Max(1, squid.Slipperiness);
        outlook.SurpriseFrom = EarliestArrival(restingBox, player.GetBoundingBox(), rests + wait + 1, SquidDashSpeed, reach);
    }

    /// <summary>
    /// A Magma Sprite or Sparker gathering itself (half a second, creeping closer) or already lunging: it
    /// shoots off at 25 pixels a tick straight at where the player was, losing half a pixel of speed a tick.
    /// </summary>
    private static void Lunge(Bat bat, Farmer player, Vec lastMove, Rectangle box, Box[] path, ref Outlook outlook)
    {
        const float Launch = 25f;
        float slow = bat.lungeSpeed / (float)Math.Max(1, bat.lungeDecelerationTicks);
        Vector2 position = bat.Position;
        Vector2 boxOffset = new(box.X - (int)position.X, box.Y - (int)position.Y);
        Vector2 velocity = new(bat.xVelocity, -bat.yVelocity);
        path[0] = MonsterTracker.ToBox(box);
        outlook.Known = true;

        if (bat.lungeVelocity.LengthSquared() > 0f)
        {
            Vector2 lunge = bat.lungeVelocity;
            int ends = -1;
            for (int n = 1; n < path.Length; n++)
            {
                position += velocity;
                if (ends < 0)
                {
                    lunge = new Vector2(Utility.MoveTowards(lunge.X, 0f, slow), Utility.MoveTowards(lunge.Y, 0f, slow));
                    velocity = lunge;
                    if (lunge.LengthSquared() <= 0f)
                        ends = n;
                }
                path[n] = new Box((int)position.X + boxOffset.X, (int)position.Y + boxOffset.Y, box.Width, box.Height);
            }
            if (ends >= 0)
                outlook.KnownFor = ends;
            return;
        }

        // Gathering: it creeps at the player, then goes on the tick its timer runs out, straight at where
        // the player stands at that moment. Where exactly it will be by then isn't known to the pixel, and
        // at 25 pixels a tick that matters: the path from the launch on is a fair guess, no more.
        // (Its ordinary steering still runs while it gathers, so go by how fast it's really creeping.)
        int goes = bat.lungeTimer / TimerStep + 1;
        Point me = player.GetBoundingBox().Center;
        float creep = Math.Clamp(lastMove.Length, 0.5f, 3f);
        velocity = new Vector2(lastMove.X, lastMove.Y);
        Vector2 lungeNow = Vector2.Zero;
        bool over = false;
        for (int n = 1; n < path.Length; n++)
        {
            position += velocity;
            if (n <= goes)
            {
                Vector2 toward = new(me.X - (position.X + boxOffset.X + box.Width / 2f), me.Y - (position.Y + boxOffset.Y + box.Height / 2f));
                if (toward.LengthSquared() < 0.01f)
                    toward = new Vector2(1f, 0f);
                toward.Normalize();
                velocity = toward * creep;
                if (n == goes)
                    lungeNow = toward * Launch;
            }
            else if (!over)
            {
                lungeNow = new Vector2(Utility.MoveTowards(lungeNow.X, 0f, slow), Utility.MoveTowards(lungeNow.Y, 0f, slow));
                velocity = lungeNow;
                over = lungeNow.LengthSquared() <= 0f;
            }
            path[n] = new Box((int)position.X + boxOffset.X, (int)position.Y + boxOffset.Y, box.Width, box.Height);
        }
        outlook.KnownFor = goes;
        outlook.SurpriseFrom = EarliestArrival(box, player.GetBoundingBox(), goes + 2, Launch, Launch * Launch / (2f * slow));
    }

    /// <summary>
    /// A skeleton winding up a throw: four frames of 150 ms standing still, then a bone (or a mage's spell)
    /// at 8 pixels a tick straight at the player. Any hit before then stops the throw.
    /// </summary>
    private static void Throw(Skeleton skeleton, Farmer player, Rectangle box, Box[] path, ref Outlook outlook)
    {
        Hold(path, MonsterTracker.ToBox(box), 0);
        outlook.Known = true;
        AnimatedSprite sprite = skeleton.Sprite;
        // Replay the animation's own timer: it adds a frame's time each tick and steps on once past 150 ms.
        int frame = Math.Clamp(sprite.currentFrame, 20, 23);
        float timer = sprite.timer;
        int fires = 0;
        while (frame < 24 && fires < path.Length)
        {
            fires++;
            timer += FrameMs;
            if (timer > 150f)
            {
                frame++;
                timer = 0f;
            }
        }
        outlook.KnownFor = fires;

        Rectangle me = player.GetBoundingBox();
        Vector2 from = skeleton.Position;
        double dx = me.X - (int)from.X, dy = me.Y - (int)from.Y;
        double length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 0.1)
            return;
        outlook.Fires = true;
        outlook.Shot = new Shot(
            Box: new Box((int)from.X + 22, (int)from.Y + 22, 21, 21),
            Velocity: new Vec((float)(dx / length * 8.0), (float)(dy / length * 8.0)),
            Swattable: true,
            Delay: fires,
            Source: -1,
            CancelBefore: fires);
    }

    /// <summary>
    /// A Shadow Sniper taking aim: it stands still for a quarter of a second, then fires the way it's facing
    /// at 12 pixels a tick. Any hit before then calls the shot off.
    /// </summary>
    private static void TakeAim(Shooter sniper, Rectangle box, Box[] path, ref Outlook outlook)
    {
        Hold(path, MonsterTracker.ToBox(box), 0);
        outlook.Known = true;
        // Replay its own countdown, which is kept in seconds.
        float left = sniper.nextShot;
        int fires = 0;
        while (left > 0f && fires < path.Length)
        {
            fires++;
            left -= FrameSeconds;
        }
        outlook.KnownFor = fires;

        Vector2 way = sniper.FacingDirection switch
        {
            0 => new Vector2(0f, -1f),
            1 => new Vector2(1f, 0f),
            2 => new Vector2(0f, 1f),
            3 => new Vector2(-1f, 0f),
            _ => Vector2.Zero,
        };
        int speed = sniper.projectileSpeed;
        if (way == Vector2.Zero || speed <= 0)
            return;
        Vector2 from = sniper.Position;
        outlook.Fires = true;
        outlook.Shot = new Shot(
            Box: new Box((int)from.X + 22, (int)from.Y + 22, 21, 21),
            Velocity: new Vec(way.X * speed, way.Y * speed),
            Swattable: true,
            Delay: fires,
            Source: -1,
            CancelBefore: fires,
            Reach: sniper.projectileRange * 64 / speed);
    }

    /// <summary>
    /// A monster thrown by a knock or by its own leap: the throw carries it on, losing a fixed share of its
    /// speed each tick. Meanwhile it may also walk, along one axis at a time. <paramref name="path"/> has it
    /// keep walking as it is now; the two others (if given) have it do the other things it might: not walk,
    /// walk at the player sideways, or walk at the player up or down.
    /// </summary>
    private static void Slide(Monster monster, Farmer player, Vec lastMove, Rectangle box, Box[] path, Box[]? alt, Box[]? alt2)
    {
        Vector2 velocity = new(monster.xVelocity, -monster.yVelocity);
        int slipperiness = Math.Max(1, monster.Slipperiness);
        float keep = slipperiness < 1000 ? 1f - 1f / slipperiness : 1f;
        float pace = monster.speed + monster.addedSpeed;

        Vector2 walk = Vector2.Zero;
        if (alt is not null)
        {
            // Its own walking is whatever part of the last move the throw doesn't account for.
            Vector2 thrownLastTick = keep > 0.01f ? velocity / keep : velocity;
            walk = new Vector2(lastMove.X - thrownLastTick.X, lastMove.Y - thrownLastTick.Y);
            if (walk.Length() > (pace + 1f) * 1.5f)
                walk = Vector2.Zero;   // the throw only just started, or it hit something: no telling
        }
        // What it's doing now (0 not walking, 1 walking sideways, 2 walking up or down) and the two others.
        int now = walk.Length() < 0.5f ? 0 : Math.Abs(walk.X) >= Math.Abs(walk.Y) ? 1 : 2;
        int modeA = now == 0 ? 1 : 0, modeB = now == 2 ? 1 : 2;

        // The hitbox follows the position, whole pixels only.
        Vector2 position = monster.Position, positionA = position, positionB = position;
        Vector2 boxOffset = new(box.X - (int)position.X, box.Y - (int)position.Y);
        Rectangle me = player.GetBoundingBox();
        path[0] = MonsterTracker.ToBox(box);
        if (alt is not null && alt2 is not null)
            alt[0] = alt2[0] = path[0];
        for (int n = 1; n < path.Length; n++)
        {
            position += velocity + walk;
            path[n] = new Box((int)position.X + boxOffset.X, (int)position.Y + boxOffset.Y, box.Width, box.Height);
            if (alt is not null && alt2 is not null)
            {
                positionA += velocity + Walk(positionA, modeA);
                positionB += velocity + Walk(positionB, modeB);
                alt[n] = new Box((int)positionA.X + boxOffset.X, (int)positionA.Y + boxOffset.Y, box.Width, box.Height);
                alt2[n] = new Box((int)positionB.X + boxOffset.X, (int)positionB.Y + boxOffset.Y, box.Width, box.Height);
            }
            velocity *= keep;
            if (Math.Abs(velocity.X) <= 0.05f)
                velocity.X = 0f;
            if (Math.Abs(velocity.Y) <= 0.05f)
                velocity.Y = 0f;
        }

        Vector2 Walk(Vector2 at, int mode)
        {
            if (mode == 1)
            {
                float dx = me.Center.X - (at.X + boxOffset.X + box.Width / 2f);
                return new Vector2(Math.Sign(dx) * Math.Min(pace, Math.Abs(dx)), 0f);
            }
            if (mode == 2)
            {
                float dy = me.Center.Y - (at.Y + boxOffset.Y + box.Height / 2f);
                return new Vector2(0f, Math.Sign(dy) * Math.Min(pace, Math.Abs(dy)));
            }
            return Vector2.Zero;
        }
    }

    /// <summary>
    /// The first tick a monster could be on the player if it sets off at tick <paramref name="startsAt"/> at
    /// up to <paramref name="speed"/> pixels a tick, or <see cref="int.MaxValue"/> if it's out of reach.
    /// </summary>
    private static int EarliestArrival(Rectangle monster, Rectangle player, int startsAt, float speed, float reach)
    {
        float gapX = Math.Max(0, Math.Max(player.Left - monster.Right, monster.Left - player.Right));
        float gapY = Math.Max(0, Math.Max(player.Top - monster.Bottom, monster.Top - player.Bottom));
        float gap = MathF.Sqrt(gapX * gapX + gapY * gapY);
        if (gap > reach)
            return None;
        return startsAt + (int)(gap / speed);
    }

    /// <summary>Fill a path with a monster that stays where it is.</summary>
    public static void Stay(Box[] path, Rectangle box) => Hold(path, MonsterTracker.ToBox(box), 0);

    private static void Hold(Box[] path, Box box, int from)
    {
        for (int n = from; n < path.Length; n++)
            path[n] = box;
    }
}
