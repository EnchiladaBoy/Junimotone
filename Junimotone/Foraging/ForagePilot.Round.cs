using System;
using System.Collections.Generic;
using System.Linq;
using Junimotone.Core;
using Junimotone.Farming;
using Junimotone.Homing;
using Junimotone.Items;
using Junimotone.Mining;
using Junimotone.Walking;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;

namespace Junimotone.Foraging;

/// <summary>The part of foraging that decides: what's worth going for, which place is next, and the way past everything in it.</summary>
internal sealed partial class ForagePilot
{
    private const string OutOfReach = "out of reach", NoRoom = "no room in the backpack", NoHoe = "you have no hoe", NoTime = "no time for them today",
        Tired = "too tired to dig", NoWeapon = "the Secret Woods have slimes, and you have no weapon";

    /// <summary>How long to wait for the way home to be known, before going without (ticks).</summary>
    private const int ChartWait = 900;

    /// <summary>The most things measured in one place at a time; when they're gathered the rest are.</summary>
    private const int MostThings = 48;

    /// <summary>How long measuring may take in any one tick (ms).</summary>
    private const double MeasureBudget = 4.0;

    /// <summary>How long gathering one takes once there, in ticks: the animation, and what falls being drawn in.</summary>
    private const float PickTicks = 30f, ShakeTicks = 75f, DigTicks = 95f;

    /// <summary>What walking round things adds to the distance as the crow flies.</summary>
    private const float Detours = 1.3f;

    /// <summary>What a farmhand expects of a place their game knows nothing about.</summary>
    private const int Guess = 4;
    private const float GuessTicks = 900f;

    /// <summary>What's lying about or on the bushes today, for the menu's list, and what the player has said to leave.</summary>
    /// <param name="look">Whether there's a farm to look at.</param>
    public static List<ForageKind> OutToday(ForagingSettings settings, bool look)
    {
        var kinds = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        if (look)
        {
            foreach (GameLocation place in new Items.Finder(Game1.player, look: false).Places())
            {
                if (!FarmPilot.Known(place))
                    continue;
                foreach (Wild wild in Wilds.In(place, Game1.player))
                {
                    if (wild.Gives is null)
                        continue;
                    if (!kinds.TryGetValue(wild.Gives.QualifiedItemId, out List<string>? where))
                        kinds[wild.Gives.QualifiedItemId] = where = new List<string>();
                    where.Add(WalkPilot.InASentence(People.Whereabouts.PlaceName(place)));
                }
            }
        }
        foreach (string id in settings.LeaveAlone)
            kinds.TryAdd(id, new List<string>());
        return kinds.Where(pair => ItemRegistry.Exists(pair.Key)).Select(pair =>
        {
            string where = string.Join(", ", pair.Value.GroupBy(name => name).OrderByDescending(group => group.Count()).Select(group => $"{group.Count()} in {group.Key}"));
            return new ForageKind(pair.Key, ItemRegistry.GetDataOrErrorItem(pair.Key).DisplayName, where.Length > 0 ? $"Out today: {where}." : "None that it knows of today.");
        }).OrderBy(kind => kind.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Whether it's gathered at all, by the player's settings.</summary>
    internal static bool Wanted(Wild wild, ForagingSettings settings) => wild.Kind switch
    {
        WildKind.Buried => settings.Dig,
        WildKind.Berries when !settings.Berries => false,
        _ => wild.Gives is null || !settings.LeaveAlone.Contains(wild.Gives.QualifiedItemId),
    };

    /// <summary>Why a thing can't be had just now, or null.</summary>
    private string? WhyNot(Run run, Wild wild, Farmer player)
    {
        if (run.Failed.TryGetValue(wild.Key, out string? why) || run.Closed.TryGetValue(wild.Place.NameOrUniqueName, out why))
            return why;
        if (wild.Kind == WildKind.Buried)
        {
            if (FarmScanner.FindTool(player, FarmTool.Hoe) < 0)
                return NoHoe;
            if (player.Stamina < Math.Max(1, getConfig().Farming.StopEnergy))
                return Tired;
            if (player.freeSpotsInInventory() == 0)
                return NoRoom;
        }
        else if (!player.couldInventoryAcceptThisItem(wild.Gives))
            return NoRoom;
        return wild.Place is Woods && MineActions.FindWeapon(player) < 0 ? NoWeapon : null;
    }

    private float TileTicks(Run run) => run.Home?.TileTicks ?? HomeRules.TileTicks(5f);

    /// <summary>How long home is from a tile, with what's allowed for things in the way. 0 while nobody knows.</summary>
    private static float HomeFrom(Run run, GameLocation place, Point tile)
    {
        float ticks = run.Home?.Ticks(place.NameOrUniqueName, tile.X, tile.Y) ?? 0f;
        return float.IsFinite(ticks) ? HomeRules.Trip(ticks) : 0f;
    }

    /// <summary>The same from beside a thing, wherever that can be stood; infinity if it can't be, or there's no way home from there.</summary>
    private static float HomeBeside(Run run, Wild wild)
    {
        float best = float.PositiveInfinity;
        for (int x = 0; x < wild.Width; x++)
            best = Math.Min(best, run.Home!.Beside(wild.Place.NameOrUniqueName, wild.Tile.X + x, wild.Tile.Y, straight: wild.Kind == WildKind.Buried));
        return best;
    }

    private static float HomeFrom(Run run, Wild wild) => run.Home is not null && HomeBeside(run, wild) is var ticks && float.IsFinite(ticks) ? HomeRules.Trip(ticks) : 0f;

    private static float TimeLeft => HomePilot.Instance?.TimeUntilHome ?? float.MaxValue;

    private static float Takes(Wild wild) => wild.Kind switch
    {
        WildKind.Berries => ShakeTicks,
        WildKind.Buried => DigTicks,
        _ => PickTicks,
    };

    /*********
    ** Which place
    *********/
    /// <summary>Look at every place from here, and choose the round that gets the most in the time there is. The first place of it is next.</summary>
    private void Weigh(Run run, Farmer player, GameLocation here)
    {
        ForagingSettings settings = getConfig().Foraging;
        run.Seen.Add(here.NameOrUniqueName);
        run.LookedIn = here.NameOrUniqueName;

        // What there is, place by place. (Where there's a way home from here at all, somewhere there's none from can't be got to:
        // behind the log in front of the Secret Woods, or over the broken bridge on the beach.)
        Point at = player.TilePoint;
        bool homeCounts = run.Home is not null && float.IsFinite(run.Home.Ticks(here.NameOrUniqueName, at.X, at.Y));
        if (!ReferenceEquals(run.RouteIn, here))
            run.Apart.Clear();
        var places = new List<(GameLocation Place, List<Wild> Things, bool Apart)>();
        foreach (GameLocation place in run.Finder!.Places())
        {
            string name = place.NameOrUniqueName;
            if (run.Only is not null && name != run.Only)
                continue;
            if (!FarmPilot.Known(place))
            {
                // (A farmhand's game isn't told: go and see, once.)
                if (!run.Seen.Contains(name) && !run.Closed.ContainsKey(name) && Wilds.MayGrowIn(place) && (place is not Woods || MineActions.FindWeapon(player) >= 0))
                    places.Add((place, new List<Wild>(), false));
                continue;
            }
            List<Wild> things = new(), apart = new();
            run.LeftIn[name] = new Dictionary<string, int>();
            foreach (Wild wild in Wilds.In(place, player))
            {
                if (!Wanted(wild, settings))
                    continue;
                string? why = WhyNot(run, wild, player);
                if (why is null && homeCounts && !HasWayHome(run, wild))
                    why = OutOfReach;
                if (why is null)
                    (run.Apart.Contains(wild.Key) ? apart : things).Add(wild);
                else
                    Leave(run, name, why);
            }
            if (things.Count > 0)
                places.Add((place, things, false));
            if (apart.Count > 0)
                places.Add((place, apart, true));
        }

        float tile = TileTicks(run);
        List<int> round = Round(run, here, at, places, tile, out float[] from);
        // (A farmhand's game forgets what's here on leaving: so first what's here.)
        if (!Context.IsMainPlayer && places.FindIndex(p => p.Place.NameOrUniqueName == here.NameOrUniqueName && !p.Apart && p.Things.Count > 0) is >= 0 and int mine && round.Remove(mine))
            round.Insert(0, mine);
        run.Tally.Rounds++;
        Log?.Invoke($"{places.Sum(p => p.Things.Count)} things in {places.Count} places; {TimeLeft:0} ticks; round: {string.Join(", ", round.Select(i => $"{places[i].Place.NameOrUniqueName}{(places[i].Apart ? ", the other part" : "")} ({places[i].Things.Count})"))}");
        if (round.Count == 0)
        {
            for (int i = 0; i < places.Count; i++)
            {
                if (places[i].Things.Count > 0)
                    Leave(run, places[i].Place.NameOrUniqueName, float.IsFinite(from[i]) ? NoTime : OutOfReach, places[i].Things.Count);
            }
            End(run, here);
            return;
        }

        (GameLocation next, List<Wild> there, bool goRound) = places[round[0]];
        run.Target = next;
        run.Waiting = there.Count;
        run.After = round.Count > 1 ? places[round[1]].Place.NameOrUniqueName : null;
        run.MeasuredIn = null;
        if (next.NameOrUniqueName == here.NameOrUniqueName && !goRound)
        {
            run.Phase = Phase.Measure;
            return;
        }
        if (!FarmPilot.AlwaysKnown(here) && places.Find(p => p.Apart) is { Things: { Count: > 0 } other })
        {
            // (Out of sight is out of mind, for a farmhand's game: whether that's next or later, it has to look again, and at that end.)
            run.GoBack[here.NameOrUniqueName] = other[0].Tile;
            run.Seen.Remove(here.NameOrUniqueName);
        }
        if (goRound)
            WayRound(run, here, run.Finder.Graph.Reach(here.NameOrUniqueName, at.X, at.Y, run.Shut.Contains), there, out next);
        if (there.Count == 0 || goRound)
        {
            // (Into the next place, to see from there. To the other part of this one that's the first half of the way.)
            run.Around = goRound;
            run.ToLook = true;
            run.Now = null;
            run.Phase = Phase.Walk;
            run.Input.Remove();
            run.Tally.Walks++;
            if (!goRound && run.GoBack.Remove(next.NameOrUniqueName, out Point more)
                ? WalkPilot.Instance!.StartTo(next, more, onTile: false, straight: false, run.Finder.Graph, brave: true, run.Shut, run.Grounds)
                : WalkPilot.Instance!.StartFor(next, run.Finder.Graph, run.Grounds))
                run.Walking = true;
            else
                Finish(run, "Foraging stopped: can't walk right now", ForageEnd.Interrupted);
            return;
        }

        run.There = there;
        run.Phase = Phase.Check;
    }

    /// <summary>
    /// Look at the place that's next, a little each tick. Some of what's there may be on the far side of water, or
    /// of a fence. If not, on to the nearest of it: the rest of the way is worked out there.
    /// </summary>
    private void Check(Run run, Farmer player)
    {
        GameLocation next = run.Target!;
        List<Wild> there = run.There;
        if (!GroundOf(run, next).Prepare(next, player, Budget(MeasureBudget)))
            return;
        List<Wild> left = TrainIn(next) ? new() : Unreached(run, next, there, round: false);
        if (left.Count > 0)
        {
            foreach (Wild wild in left)
                run.Failed[wild.Key] = OutOfReach;
            Log?.Invoke($"{left.Count} of {there.Count} in {next.NameOrUniqueName} can't be walked up to");
            run.Phase = Phase.Weigh;   // (and choose again)
            return;
        }
        run.Side = run.Attempts = run.Unreached = 0;
        run.BothSides = false;
        GoTo(run, there.OrderBy(wild => run.Finder!.Distance(next, wild.Tile)).First());
    }

    /// <summary>Which of some things in a place can't be walked up to from any way into it.</summary>
    private static List<Wild> Unreached(Run run, GameLocation place, List<Wild> things, bool round)
    {
        var left = new List<Wild>();
        foreach (IGrouping<bool, Wild> kind in things.GroupBy(wild => wild.Kind == WildKind.Buried))
        {
            var tiles = kind.Select(wild => (wild.Tile, wild.Width)).ToList();
            run.Finder!.KeepUnreached(place, tiles, round, straight: kind.Key);
            left.AddRange(kind.Where(wild => tiles.Contains((wild.Tile, wild.Width))));
        }
        return left;
    }

    private static void Leave(Run run, string place, string why, int count = 1)
    {
        Dictionary<string, int> left = run.LeftIn[place];
        left[why] = left.GetValueOrDefault(why) + count;
    }

    private static bool HasWayHome(Run run, Wild wild) => float.IsFinite(HomeBeside(run, wild));

    /// <summary>The places to go to, in order, by their number in the list.</summary>
    private static List<int> Round(Run run, GameLocation here, Point at, List<(GameLocation Place, List<Wild> Things, bool Apart)> places, float tile, out float[] from)
    {
        int n = places.Count;
        var patches = new ForagePatch[n];
        from = new float[n];
        var home = new float[n];
        var middle = new Point[n];
        PlaceGraph graph = run.Finder!.Graph;
        Dictionary<string, (int Length, Way By)> Reach(string name, Point start) => graph.Reach(name, start.X, start.Y, run.Shut.Contains);

        // (How long the ways are is a guess, from straight lines. It's asked again after every place. But it can't be less
        // than the difference in how far home is from either end, and that's known.)
        float Raw(GameLocation place, Point tile) => run.Home?.Ticks(place.NameOrUniqueName, tile.X, tile.Y) ?? float.NaN;
        float AtLeast(float guess, float oneEnd, float otherEnd) => float.IsFinite(oneEnd) && float.IsFinite(otherEnd) ? Math.Max(guess, Math.Abs(oneEnd - otherEnd)) : guess;
        var raw = new float[n];
        float Between(Dictionary<string, (int Length, Way By)> reach, string start, Point first, int to)
        {
            string name = places[to].Place.NameOrUniqueName;
            if (places[to].Apart && name == start)
                return WayRound(run, here, reach, places[to].Things, out _) * Detours * tile;
            if (name == start)
                return FieldPlan.Steps(first.X, first.Y, middle[to].X, middle[to].Y) * Detours * tile;
            if (!reach.TryGetValue(name, out (int Length, Way By) way))
                return float.PositiveInfinity;
            int inside = places[to].Things.Count == 0 ? 0 : places[to].Things.Min(wild => FieldPlan.Steps(way.By.ArriveX, way.By.ArriveY, wild.Tile.X, wild.Tile.Y));
            return (way.Length + inside) * Detours * tile;
        }

        Dictionary<string, (int Length, Way By)> fromHere = Reach(here.NameOrUniqueName, at);
        for (int i = 0; i < n; i++)
        {
            (GameLocation place, List<Wild> things, bool apart) = places[i];
            string name = place.NameOrUniqueName;
            if (things.Count == 0)
            {
                Point landing = fromHere.TryGetValue(name, out (int Length, Way By) way) ? new Point(way.By.ArriveX, way.By.ArriveY) : Point.Zero;
                middle[i] = landing;
                patches[i] = new ForagePatch(Guess, GuessTicks);
                home[i] = HomeFrom(run, place, landing);
                raw[i] = Raw(place, landing);
            }
            else
            {
                middle[i] = new Point((int)things.Average(wild => wild.Tile.X), (int)things.Average(wild => wild.Tile.Y));
                bool isHere = name == here.NameOrUniqueName && !apart;
                patches[i] = new ForagePatch(things.Count, Tour(things, isHere ? at : null) * Detours * tile + things.Sum(Takes));
                home[i] = things.Max(wild => HomeFrom(run, wild));
                raw[i] = run.Home is null ? float.NaN : things.Min(wild => HomeBeside(run, wild));
            }
            from[i] = name == here.NameOrUniqueName && !apart ? 0f : AtLeast(Between(fromHere, here.NameOrUniqueName, at, i), Raw(here, at), raw[i]);
        }
        var reaches = new Dictionary<int, Dictionary<string, (int Length, Way By)>>();
        return ForageRound.Places(patches, from, (a, b) =>
        {
            if (!reaches.TryGetValue(a, out Dictionary<string, (int Length, Way By)>? reach))
                reaches[a] = reach = Reach(places[a].Place.NameOrUniqueName, middle[a]);
            return AtLeast(Between(reach, places[a].Place.NameOrUniqueName, middle[a], b), raw[a], raw[b]);
        }, home, TimeLeft);
    }

    /// <summary>How far it is to the other part of this place: out of it, and in again by a way that lands there (tiles, as the crow flies).</summary>
    /// <param name="by">The place it's come back in from.</param>
    private static float WayRound(Run run, GameLocation here, Dictionary<string, (int Length, Way By)> reach, List<Wild> things, out GameLocation by)
    {
        float best = float.PositiveInfinity;
        by = here;
        foreach (Way way in run.Finder!.Graph.All)
        {
            if (way.To != here.NameOrUniqueName || way.From == way.To || run.Shut.Contains(way) || !reach.TryGetValue(way.From, out (int Length, Way By) there) || float.IsFinite(run.Route.CostTo(way.ArriveX, way.ArriveY)))
                continue;
            float length = there.Length + FieldPlan.Steps(there.By.ArriveX, there.By.ArriveY, way.X, way.Y) + things.Min(wild => FieldPlan.Steps(way.ArriveX, way.ArriveY, wild.Tile.X, wild.Tile.Y));
            if (length < best && Game1.getLocationFromName(way.From) is { } next)
            {
                best = length;
                by = next;
            }
        }
        return best;
    }

    /// <summary>About how far it is past some things, going to the nearest each time (tiles, as the crow flies).</summary>
    private static float Tour(List<Wild> things, Point? start)
    {
        var left = things.ConvertAll(wild => wild.Tile);
        Point at = start ?? left[0];
        float length = 0f;
        while (left.Count > 0)
        {
            int best = 0, least = int.MaxValue;
            for (int i = 0; i < left.Count; i++)
            {
                int steps = FieldPlan.Steps(at.X, at.Y, left[i].X, left[i].Y);
                if (steps < least)
                    (best, least) = (i, steps);
            }
            length += least;
            at = left[best];
            left.RemoveAt(best);
        }
        return length;
    }

    /// <summary>It's time to be going home: what's still out there stays there.</summary>
    private void OutOfTime(Run run, Farmer player, GameLocation here)
    {
        Log?.Invoke($"out of time in {here.NameOrUniqueName}, {TimeLeft:0} ticks to spare");
        if (run.Walking)
            TakeOver(run);
        run.ToLook = run.ToDrops = false;
        ForagingSettings settings = getConfig().Foraging;
        foreach (GameLocation place in run.Finder?.Places() ?? Enumerable.Empty<GameLocation>())
        {
            if ((run.Only is not null && place.NameOrUniqueName != run.Only) || !FarmPilot.Known(place))
                continue;
            run.LeftIn[place.NameOrUniqueName] = new Dictionary<string, int>();
            foreach (Wild wild in Wilds.In(place, player).Where(wild => Wanted(wild, settings)))
            {
                string why = WhyNot(run, wild, player) ?? (run.Home is not null && !HasWayHome(run, wild) ? OutOfReach : NoTime);
                Leave(run, place.NameOrUniqueName, why);
            }
        }
        End(run, here);
    }

    /// <summary>Nothing more to be had. Not among monsters, though: that's no place to be left standing.</summary>
    private void End(Run run, GameLocation here)
    {
        run.Tally.Left = run.LeftIn.Values.SelectMany(left => left).GroupBy(pair => pair.Key).ToDictionary(same => same.Key, same => same.Sum(pair => pair.Value));
        if (here is Woods && run.Finder!.Graph.From(here.NameOrUniqueName).FirstOrDefault() is { To: not null } way && Game1.getLocationFromName(way.To) is { } outside)
        {
            run.Leaving = true;
            run.Now = null;
            run.Phase = Phase.Walk;
            run.Input.Remove();
            if (WalkPilot.Instance!.StartTo(outside, new Point(way.ArriveX, way.ArriveY), onTile: false, straight: false, run.Finder.Graph, brave: true, run.Shut, run.Grounds))
            {
                run.Walking = true;
                return;
            }
        }
        Finish(run, "", ForageEnd.Done);
    }

    /*********
    ** The way through a place
    *********/
    /// <summary>Measure how far it is between everything in this place, a little each tick, and then put it in order.</summary>
    private void Measure(Run run, Farmer player, GameLocation place)
    {
        Func<bool> over = Budget(MeasureBudget);
        GroundScanner ground = GroundOf(run, place);
        float tile = TileTicks(run);

        if (!ReferenceEquals(run.MeasuredIn, place))
        {
            run.MeasuredIn = place;
            run.GroundRead = false;
            run.Things.Clear();
            run.Queue.Clear();
            run.Now = null;
            run.Seen.Add(place.NameOrUniqueName);
        }
        if (!run.GroundRead)
        {
            if (TrainIn(place) || !ground.Prepare(place, player, over))
                return;
            ground.Read(place, player);
            run.Route.Build(ground.Grid, player.TilePoint.X, player.TilePoint.Y);
            run.RouteIn = place;
            run.GroundRead = true;
            Gather(run, player, place, tile);
            return;
        }

        while (run.Measured < run.Things.Count && !over())
        {
            int i = run.Measured++;
            Wild one = run.Things[i];
            run.Scratch.Build(ground.Grid, one.Tile.X, one.Tile.Y);
            for (int j = 0; j < run.Things.Count; j++)
                run.Between[i, j] = i == j ? 0f : Beside(run.Scratch, run.Things[j], out float walk, out _) ? walk * tile : float.PositiveInfinity;
            if (run.WayOut is Point end)
            {
                float there = Math.Min(run.Scratch.CostTo(end.X, end.Y), run.Scratch.BestSide(end.X, end.Y, straightOnly: false, out int x, out int y) ? run.Scratch.CostTo(x, y) : float.PositiveInfinity);
                run.ToEnd[i] = float.IsFinite(there) ? there * tile : 0f;
            }
        }
        if (run.Measured < run.Things.Count)
            return;
        if (run.Things.Count == 0)
        {
            run.Phase = Phase.Look;
            return;
        }

        float home = run.Things.Max(wild => HomeFrom(run, wild)), each = run.Things.Average(Takes);
        List<int> order = ForageRound.Stops(run.FromHere, (a, b) => run.Between[a, b], run.ToEnd, TimeLeft - home, each);
        foreach (int index in order)
            run.Queue.Add(run.Things[index]);
        Log?.Invoke($"{place.NameOrUniqueName}: {run.Things.Count} measured, {order.Count} to gather, {ForageRound.Length(order, run.FromHere, (a, b) => run.Between[a, b]) / tile:0} tiles, then {run.After ?? "nowhere"}");
        if (order.Count == 0)
        {
            // (There's not the time for even one of them, now that the way is known.)
            run.Closed[place.NameOrUniqueName] = NoTime;
            run.Phase = Phase.Look;
            return;
        }
        if (run.Tally.Places.Count == 0 || run.Tally.Places[^1] != place.NameOrUniqueName)
            run.Tally.Places.Add(place.NameOrUniqueName);
        run.Phase = Phase.Next;
    }

    /// <summary>What there is in this place that can be walked up to from here, the nearest of it if that's more than can be measured.</summary>
    private void Gather(Run run, Farmer player, GameLocation place, float tile)
    {
        ForagingSettings settings = getConfig().Foraging;
        var near = new List<(Wild Wild, float Walk)>();
        var far = new List<Wild>();
        run.Apart.Clear();
        foreach (Wild wild in Wilds.In(place, player))
        {
            if (!Wanted(wild, settings) || WhyNot(run, wild, player) is not null)
                continue;
            if (Beside(run.Route, wild, out float walk, out _))
                near.Add((wild, walk));
            else
                far.Add(wild);
        }
        if (far.Count > 0)
        {
            // Not from here. By going out and in again somewhere else?
            run.Finder ??= new Finder(player, look: false, run.Grounds);
            List<Wild> left = Unreached(run, place, far, round: true);
            foreach (Wild wild in far)
            {
                int times = run.ApartTimes[wild.Key] = run.ApartTimes.GetValueOrDefault(wild.Key) + 1;
                if (run.Only is not null || times > Tries || left.Contains(wild))
                    run.Failed[wild.Key] = OutOfReach;
                else
                    run.Apart.Add(wild.Key);
            }
            Log?.Invoke($"{place.NameOrUniqueName}: {far.Count} can't be walked up to from {player.TilePoint}, {run.Apart.Count} of them perhaps from its other side");
        }
        run.Waiting = near.Count;
        near.Sort((a, b) => a.Walk.CompareTo(b.Walk));
        if (near.Count > MostThings)
            near.RemoveRange(MostThings, near.Count - MostThings);
        run.Things.AddRange(near.Select(pair => pair.Wild));
        run.FromHere = near.Select(pair => pair.Walk * tile).ToArray();
        run.Between = new float[near.Count, near.Count];
        run.ToEnd = new float[near.Count];
        run.Measured = 0;
        run.WayOut = null;
        Point at = player.TilePoint;
        if (run.After is not null && run.Finder!.Graph.Route(place.NameOrUniqueName, at.X, at.Y, run.After, run.Shut.Contains) is { Count: > 0 } route)
            run.WayOut = new Point(route[0].X, route[0].Y);
    }

    /// <summary>The way to beside a thing, and which of its tiles that's beside.</summary>
    private static bool Beside(MineRoute route, Wild wild, out float walk, out int side)
    {
        walk = float.PositiveInfinity;
        side = 0;
        for (int i = 0; i < wild.Width; i++)
        {
            if (!route.BestSide(wild.Tile.X + i, wild.Tile.Y, straightOnly: wild.Kind == WildKind.Buried, out int x, out int y))
                continue;
            float there = route.CostTo(x, y);
            if (there < walk)
            {
                walk = there;
                side = i;
            }
        }
        return float.IsFinite(walk);
    }

    /// <summary>The next thing of the ones put in order. With none left here, the round is looked at again.</summary>
    private void Next(Run run, Farmer player, GameLocation place)
    {
        run.Now = null;
        while (run.Queue.Count > 0 && ReferenceEquals(run.MeasuredIn, place))
        {
            Wild wild = run.Queue[0];
            if (!wild.StillThere(place) || WhyNot(run, wild, player) is not null)
            {
                run.Queue.RemoveAt(0);
                continue;
            }
            // Time enough for it, and for home after?
            Point at = player.TilePoint;
            float there = FieldPlan.Steps(at.X, at.Y, wild.Tile.X, wild.Tile.Y) * TileTicks(run) + Takes(wild);
            if (there + HomeFrom(run, wild) > TimeLeft)
            {
                run.Closed[place.NameOrUniqueName] = NoTime;
                break;
            }
            run.Queue.RemoveAt(0);
            run.Waiting = run.Queue.Count + 1;
            run.Attempts = run.Unreached = run.Side = 0;
            run.BothSides = false;
            // (A bush: the end of it that's nearer.)
            if (wild.Width > 1 && Math.Abs(wild.Tile.X + wild.Width - 1 - at.X) < Math.Abs(wild.Tile.X - at.X))
                run.Side = wild.Width - 1;
            GoTo(run, wild);
            return;
        }
        run.Queue.Clear();
        run.MeasuredIn = null;
        run.Phase = Phase.Look;
    }
}

/// <summary>A kind of thing that grows wild, for the menu's list.</summary>
internal sealed record ForageKind(string Id, string Name, string Where);
