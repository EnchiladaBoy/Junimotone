using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using StardewAssist.Core;
using StardewValley;
using StardewValley.Monsters;
using StardewValley.Projectiles;

namespace StardewAssistLab;

/// <summary>
/// Checks the mod's predictions against what the game then does. Every tick it asks the mod where each
/// monster will be over the next ticks (only some monsters, in some states, have a known path) and what
/// shots are about to be fired, keeps the answers, and compares them with the real positions as the ticks
/// go by. A prediction stops being checked once the monster is hit, since that changes what it does.
/// </summary>
internal static class Checker
{
    private static readonly int[] Horizons = { 1, 2, 4, 8, 12, 16, 24 };
    private const float Bad = 4f;

    private sealed record Sample(Monster Monster, int Tick, Box[] Path, int Health, int Flash, string Kind, int KnownFor);
    private sealed record Pending(Monster Monster, int Tick, int FiresAt, Shot Shot, int Health);

    private static MethodInfo? predict;
    private static FieldInfo? known, fires, shot, surprise, knownFor;
    private static readonly List<Sample> samples = new();
    private static readonly List<Pending> pending = new();
    private static readonly Dictionary<Monster, Vector2> lastSpot = new(ReferenceEqualityComparer.Instance);
    private static readonly Dictionary<Monster, int> firePredicted = new(ReferenceEqualityComparer.Instance);

    /// <summary>For each kind of prediction and each look-ahead: how many checks, the worst miss in pixels, and how many were off by more than 4.</summary>
    public static readonly SortedDictionary<string, (int Count, float Worst, int Off)[]> Errors = new();

    public static int ShotsPredicted, ShotsSeen;
    public static readonly List<string> Notes = new();
    public static readonly List<string> ShotNotes = new();

    public static void Begin()
    {
        samples.Clear();
        pending.Clear();
        lastSpot.Clear();
        firePredicted.Clear();
        Errors.Clear();
        Notes.Clear();
        ShotNotes.Clear();
        ShotsPredicted = ShotsSeen = 0;
        if (predict is null)
        {
            Type? type = AccessTools.TypeByName("StardewAssist.Combat.Foresight");
            predict = type is null ? null : AccessTools.Method(type, "Predict");
            Type? outlook = AccessTools.TypeByName("StardewAssist.Combat.Outlook");
            if (outlook is not null)
            {
                known = AccessTools.Field(outlook, "Known");
                fires = AccessTools.Field(outlook, "Fires");
                shot = AccessTools.Field(outlook, "Shot");
                surprise = AccessTools.Field(outlook, "SurpriseFrom");
                knownFor = AccessTools.Field(outlook, "KnownFor");
            }
        }
    }

    /// <summary>Call at the end of every tick.</summary>
    public static void Tick(GameLocation location)
    {
        if (predict is null || known is null)
            return;
        int now = Game1.ticks;
        Farmer player = Game1.player;

        // Old predictions against where things are now.
        for (int i = samples.Count - 1; i >= 0; i--)
        {
            Sample s = samples[i];
            int n = now - s.Tick;
            Monster m = s.Monster;
            bool gone = m.Health <= 0 || !location.characters.Contains(m);
            // Hit or parried since: its flash is longer than it could be by just counting down.
            bool struck = m.Health < s.Health || m.invincibleCountdown > Math.Max(0, s.Flash - 16 * n) + 8;
            if (gone || struck || n >= s.Path.Length || n > s.KnownFor)
            {
                samples.RemoveAt(i);
                continue;
            }
            int slot = Array.IndexOf(Horizons, n);
            if (slot < 0)
                continue;
            Rectangle box = m.GetBoundingBox();
            float miss = Math.Max(Math.Abs(box.X - s.Path[n].X), Math.Abs(box.Y - s.Path[n].Y));
            if (!Errors.TryGetValue(s.Kind, out var row))
                Errors[s.Kind] = row = new (int, float, int)[Horizons.Length];
            row[slot] = (row[slot].Count + 1, Math.Max(row[slot].Worst, miss), row[slot].Off + (miss > Bad ? 1 : 0));
            if (miss > Bad && Notes.Count < 14)
                Notes.Add($"t{s.Tick}+{n} {s.Kind}: said [{s.Path[n].X:0},{s.Path[n].Y:0}], was [{box.X},{box.Y}] (started [{s.Path[0].X:0},{s.Path[0].Y:0}])");
        }

        // Shots that were due to be fired by now.
        for (int i = pending.Count - 1; i >= 0; i--)
        {
            Pending p = pending[i];
            if (p.Monster.Health < p.Health || p.Monster.Health <= 0)
            {
                pending.RemoveAt(i);   // hit in the meantime: it may have called the shot off
                continue;
            }
            if (now - p.Tick < p.FiresAt)
                continue;
            pending.RemoveAt(i);
            ShotsPredicted++;
            float best = float.MaxValue;
            Vector2 speed = default;
            foreach (Projectile projectile in location.projectiles)
            {
                Rectangle b = projectile.getBoundingBox();
                float d = Math.Max(Math.Abs(b.X - p.Shot.Box.X), Math.Abs(b.Y - p.Shot.Box.Y));
                if (d < best)
                {
                    best = d;
                    speed = new Vector2(projectile.xVelocity.Value, projectile.yVelocity.Value);
                }
            }
            bool sameWay = Math.Abs(speed.X - p.Shot.Velocity.X) < 0.5f && Math.Abs(speed.Y - p.Shot.Velocity.Y) < 0.5f;
            if (best <= Bad && sameWay)
                ShotsSeen++;
            else if (ShotNotes.Count < 6)
                ShotNotes.Add($"t{p.Tick}+{p.FiresAt} {p.Monster.Name}: shot said at [{p.Shot.Box.X:0},{p.Shot.Box.Y:0}] v({p.Shot.Velocity.X:0.#},{p.Shot.Velocity.Y:0.#}); nearest real one {(best == float.MaxValue ? "none" : $"{best:0} px off, v({speed.X:0.#},{speed.Y:0.#})")}");
        }

        // New predictions.
        var here = new HashSet<Monster>(ReferenceEqualityComparer.Instance);
        foreach (NPC npc in location.characters)
        {
            if (npc is not Monster m || m.Health <= 0)
                continue;
            here.Add(m);
            Rectangle box = m.GetBoundingBox();
            Vec lastMove = lastSpot.TryGetValue(m, out Vector2 was) ? new Vec(m.Position.X - was.X, m.Position.Y - was.Y) : default;
            lastSpot[m] = m.Position;

            var path = new Box[49];
            object?[] args = { m, player, lastMove, path, new[] { new Box[49], new Box[49] } };
            object outlook = predict.Invoke(null, args)!;
            if ((bool)known.GetValue(outlook)!)
                samples.Add(new Sample(m, now, path, m.Health, m.invincibleCountdown, Kind(m), (int)knownFor!.GetValue(outlook)!));
            if ((bool)fires!.GetValue(outlook)!)
            {
                var s = (Shot)shot!.GetValue(outlook)!;
                // One check per shot: the first time it's foreseen.
                if (!firePredicted.TryGetValue(m, out int due) || now >= due)
                {
                    firePredicted[m] = now + s.Delay + 2;
                    pending.Add(new Pending(m, now, s.Delay, s, m.Health));
                }
            }
        }
        foreach (Monster old in lastSpot.Keys.Where(k => !here.Contains(k)).ToList())
            lastSpot.Remove(old);
    }

    private static string Kind(Monster m) => m switch
    {
        Ghost g when g.currentState.Value >= 1 => $"{m.Name} state {g.currentState.Value}",
        Leaper l when l.leaping.Value => "spider leap",
        GreenSlime s when s.readyToJump > 0 => "slime crouch",
        BlueSquid => "squid",
        Bat b when b.canLunge.Value => b.lungeTimer > 0 ? "lunge (gathering)" : "lunge",
        Skeleton => "skeleton throwing",
        _ => m.invincibleCountdown > 0 ? "slide (knocked)" : "slide (own leap)",
    };

    public static Dictionary<string, string> Summary()
    {
        var result = new Dictionary<string, string>();
        foreach (var pair in Errors)
        {
            var parts = new List<string>();
            for (int i = 0; i < Horizons.Length; i++)
            {
                if (pair.Value[i].Count > 0)
                    parts.Add($"+{Horizons[i]}: worst {pair.Value[i].Worst:0}px, {pair.Value[i].Off}/{pair.Value[i].Count} off");
            }
            result[pair.Key] = string.Join("; ", parts);
        }
        if (ShotsPredicted > 0)
            result["shots foreseen"] = $"{ShotsSeen}/{ShotsPredicted} appeared where and when said";
        return result;
    }
}
