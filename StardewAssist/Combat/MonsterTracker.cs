using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewAssist.Core;
using StardewValley;
using StardewValley.Monsters;

namespace StardewAssist.Combat;

/// <summary>
/// Follows how monsters and the player move from tick to tick. A monster's velocity is simply its last
/// move: a leap or a charge shows up the tick it starts.
/// </summary>
internal sealed class MonsterTracker
{
    /// <summary>A move bigger than this in one tick is a teleport, not a speed.</summary>
    private const float MaxSpeed = 96f;

    /// <summary>An average speed under this (pixels per tick) is as good as standing still: a crab creeping in its shell.</summary>
    private const float IdleSpeed = 0.15f;

    private readonly Dictionary<Monster, (Vec Center, Vec Velocity, int Still, float Pace, int Held, bool Thrown)> monsters = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Monster> seen = new(ReferenceEqualityComparer.Instance);
    private readonly List<Monster> stale = new();
    private GameLocation? location;
    private Vec? lastPlayer;

    /// <summary>The player's velocity, in pixels per tick.</summary>
    public Vec PlayerVelocity { get; private set; }

    /// <summary>Record this tick's positions. Call once per tick, after the game has moved everything.</summary>
    public void Update(Farmer player, GameLocation? where)
    {
        if (!ReferenceEquals(where, location))
        {
            monsters.Clear();
            location = where;
            lastPlayer = null;
            PlayerVelocity = default;
        }
        if (where is null)
            return;

        Vec playerCenter = ToBox(player.GetBoundingBox()).Center;
        PlayerVelocity = lastPlayer is { } last ? Step(playerCenter - last) : default;
        lastPlayer = playerCenter;

        seen.Clear();
        foreach (NPC npc in where.characters)
        {
            if (npc is not Monster monster)
                continue;
            seen.Add(monster);
            // The exact position, not the hitbox: that sits on whole pixels, which makes a steady 7.6
            // pixels a tick look like 7, 8, 8, 7.
            var center = new Vec(monster.Position.X, monster.Position.Y);
            if (monsters.TryGetValue(monster, out var track))
            {
                Vec move = Step(center - track.Center);
                // A running average of its speed: one real step lifts it over the idle mark at once.
                bool still = move.Length < 0.01f;
                // Held up: it had the speed of a throw or a leap going into this tick and still went nowhere.
                // (A leap that only just began doesn't count: the speed is set a tick before the first move.)
                bool thrown = Math.Abs(monster.xVelocity) >= 2f || Math.Abs(monster.yVelocity) >= 2f;
                int held = still && thrown && track.Thrown ? track.Held + 1 : 0;
                monsters[monster] = (center, move, still ? track.Still + 1 : 0, track.Pace * 0.9f + move.Length * 0.1f, held, thrown);
            }
            else
                monsters[monster] = (center, default, 0, 1f, 0, false);
        }

        if (seen.Count != monsters.Count)
        {
            stale.Clear();
            foreach (Monster monster in monsters.Keys)
            {
                if (!seen.Contains(monster))
                    stale.Add(monster);
            }
            foreach (Monster monster in stale)
                monsters.Remove(monster);
        }
    }

    /// <summary>A monster's velocity in pixels per tick (zero if it was only just seen).</summary>
    public Vec VelocityOf(Monster monster) => monsters.TryGetValue(monster, out var track) ? track.Velocity : default;

    /// <summary>How many ticks in a row a monster hasn't moved at all.</summary>
    public int StillFor(Monster monster) => monsters.TryGetValue(monster, out var track) ? track.Still : 0;

    /// <summary>How many ticks in a row a monster has carried the speed of a throw or a leap without moving: something is in its way.</summary>
    public int HeldFor(Monster monster) => monsters.TryGetValue(monster, out var track) ? track.Held : 0;

    /// <summary>Whether a monster has been all but standing still for a while.</summary>
    public bool IsIdle(Monster monster) => monsters.TryGetValue(monster, out var track) && track.Pace < IdleSpeed;

    public static Box ToBox(Rectangle r) => new(r.X, r.Y, r.Width, r.Height);

    private static Vec Step(Vec move) => move.Length > MaxSpeed ? default : move;
}
