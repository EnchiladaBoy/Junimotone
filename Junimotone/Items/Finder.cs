using System;
using System.Collections.Generic;
using System.Linq;
using Junimotone.Core;
using Junimotone.Farming;
using Junimotone.People;
using Junimotone.Walking;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Locations;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;

namespace Junimotone.Items;

/// <summary>
/// Knows where things are: one look at every place there's a way to on foot, for what's in the player's own
/// chests, what lies about, what's ripe and what's finished, and from there the sources of any one thing.
/// It's read once and asked many times; a new one is made when things may have changed.
/// </summary>
internal sealed partial class Finder
{
    /// <summary>How many of the ways into a place are tried before a thing in it counts as out of reach.</summary>
    private const int LandingTries = 4;

    private sealed class Store
    {
        public GameLocation Place = null!;
        public Point Tile;
        public Chest Chest = null!;
        public StardewValley.Object? Grabber;
        public string Name = "chest";
    }

    private sealed class Thing
    {
        public SourceKind Kind;
        public GameLocation Place = null!;
        public Pickup Pickup = null!;
        public string Of = "";
    }

    private readonly Farmer player;
    private readonly GameLocation here;
    private readonly Point at;
    private readonly List<Store> stores = new();
    private readonly List<Thing> things = new();

    /// <summary>How far every place is, taking only doors that are open now, and taking any.</summary>
    private readonly Dictionary<string, (int Length, Way By)> open, any;
    private readonly HashSet<string> settled = new();
    private readonly HashSet<(string Place, Point Tile)> outOfReach = new();

    public PlaceGraph Graph { get; }

    /// <param name="look">Whether to look at what's in every place. Without it, it only knows the places and the ways to them.</param>
    /// <param name="pool">What places look like, read beforehand by whoever asks: they're read again, but in no time.</param>
    public Finder(Farmer player, bool look = true, Dictionary<string, GroundScanner>? pool = null)
    {
        this.pool = pool;
        this.player = player;
        here = Game1.currentLocation;
        at = player.TilePoint;
        Graph = PlaceMap.Build(player);
        string from = here.NameOrUniqueName;
        // (From a floor of the mines the way is up the ladder, to the top.)
        if (here is MineShaft mine)
        {
            (from, at) = mine.getMineArea() == MineShaft.desertArea ? ("SkullCave", new Point(3, 5))
                : mine.getMineArea() == MineShaft.quarryMineShaft ? ("Mine", new Point(67, 10)) : ("Mine", new Point(18, 5));
        }
        open = Graph.Reach(from, at.X, at.Y, way => OpeningHours.Shut(way, player, Game1.timeOfDay, out _, out _) is not null);
        any = Graph.Reach(from, at.X, at.Y);
        startsIn = from;
        if (look)
            Look();
    }

    /// <summary>Every place there's a way to on foot, the one the farmer is in first.</summary>
    public IEnumerable<GameLocation> Places()
    {
        foreach (string name in any.Keys.Where(name => name != startsIn).Prepend(startsIn))
        {
            if ((name == here.NameOrUniqueName ? here : Game1.getLocationFromName(name)) is { } place)
                yield return place;
        }
    }

    /// <summary>The place the distances are measured from: where the farmer is, or the top of the mines if they're down there.</summary>
    private readonly string startsIn;

    /*********
    ** Looking round
    *********/
    private void Look()
    {
        foreach (string name in any.Keys.Append(startsIn).ToList())
        {
            try
            {
                if (Game1.getLocationFromName(name) is { } place && FarmPilot.Known(place) && !OfAnother(place, player))
                    LookIn(place);
            }
            catch (Exception)
            {
                // A place that can't be read has nothing in it, as far as this goes.
            }
        }
    }

    /// <summary>Another player's home, or the cellar under it: what's in there is theirs.</summary>
    public static bool OfAnother(GameLocation place, Farmer player) => place switch
    {
        FarmHouse house => Game1.IsMultiplayer && house.owner?.UniqueMultiplayerID != player.UniqueMultiplayerID,
        Cellar => Game1.IsMultiplayer && Utility.getHomeOfFarmer(player)?.GetCellarName() != place.NameOrUniqueName,
        _ => false,
    };

    private void LookIn(GameLocation place)
    {
        if (place.GetFridge() is Chest fridge && place.GetFridgePosition() is Point door)
            stores.Add(new Store { Place = place, Tile = door, Chest = fridge, Name = "fridge" });

        foreach (KeyValuePair<Vector2, StardewValley.Object> pair in place.objects.Pairs)
        {
            var tile = new Point((int)pair.Key.X, (int)pair.Key.Y);
            StardewValley.Object obj = pair.Value;
            switch (obj)
            {
                case Chest { playerChest.Value: true } chest:
                    if (chest.giftbox.Value || chest.SpecialChestType is not (Chest.SpecialChestTypes.None or Chest.SpecialChestTypes.BigChest or Chest.SpecialChestTypes.JunimoChest))
                        break;
                    // (Junimo chests all open onto the same things: the nearest one will do.)
                    var store = new Store { Place = place, Tile = tile, Chest = chest, Name = chest.fridge.Value ? "mini-fridge" : chest.SpecialChestType == Chest.SpecialChestTypes.JunimoChest ? "Junimo chest" : "chest" };
                    int twin = chest.SpecialChestType == Chest.SpecialChestTypes.JunimoChest ? stores.FindIndex(other => ReferenceEquals(other.Chest.GetItemsForPlayer(), chest.GetItemsForPlayer())) : -1;
                    if (twin < 0)
                        stores.Add(store);
                    else if (Distance(place, tile) < Distance(stores[twin].Place, stores[twin].Tile))
                        stores[twin] = store;
                    break;

                case IndoorPot pot:
                    if (pot.hoeDirt.Value is { } soil)
                        LookAt(soil, place, tile);
                    if (pot.bush.Value is { } potBush)
                        LookAt(potBush, place, tile);
                    break;

                default:
                    if (obj.QualifiedItemId == "(BC)165" && obj.heldObject.Value is Chest grabbed)
                        stores.Add(new Store { Place = place, Tile = tile, Chest = grabbed, Grabber = obj, Name = "auto-grabber" });
                    else if (obj.isSpawnedObject.Value && !obj.bigCraftable.Value && !obj.questItem.Value)
                        Note(SourceKind.Lying, place, new Pickup { Tile = tile, Thing = obj, Gives = obj, Count = Math.Max(1, obj.Stack) });
                    else if (obj.readyForHarvest.Value && obj.heldObject.Value is { } made && obj is not Chest && made is not Chest && obj.GetMachineData() is not { IsIncubator: true })
                        Note(SourceKind.Machine, place, new Pickup { Tile = tile, Thing = obj, Gives = made, Count = Math.Max(1, made.Stack) }, obj.DisplayName);
                    break;
            }
        }

        foreach (KeyValuePair<Vector2, TerrainFeature> pair in place.terrainFeatures.Pairs)
        {
            var tile = new Point((int)pair.Key.X, (int)pair.Key.Y);
            switch (pair.Value)
            {
                case HoeDirt dirt:
                    LookAt(dirt, place, tile);
                    break;

                case FruitTree tree when !tree.stump.Value && tree.fruit.Count > 0 && tree.struckByLightningCountdown.Value <= 0:
                    foreach (IGrouping<string, Item> kind in tree.fruit.Where(fruit => fruit is not null).GroupBy(fruit => fruit.QualifiedItemId))
                    {
                        Item fruit = kind.First().getOne();
                        fruit.Quality = tree.GetQuality();
                        Note(SourceKind.Tree, place, new Pickup { Tile = tile, Thing = tree, Gives = fruit, Count = kind.Count(), Falls = true }, "tree");
                    }
                    break;

                case Bush bush:
                    LookAt(bush, place, tile);
                    break;
            }
        }
        foreach (LargeTerrainFeature large in place.largeTerrainFeatures)
        {
            if (large is Bush bush)
                LookAt(bush, place, new Point((int)bush.Tile.X, (int)bush.Tile.Y));
        }
    }

    private void LookAt(HoeDirt dirt, GameLocation place, Point tile)
    {
        if (dirt.crop is not Crop crop || crop.dead.Value)
            return;
        // (Spring onions and ginger grow wild; the ginger has to be dug.)
        if (crop.forageCrop.Value)
        {
            if (crop.whichForageCrop.Value == "1" && WantList.Sample("(O)399") is Item onion)
                Note(SourceKind.Lying, place, new Pickup { Tile = tile, Thing = dirt, Gives = onion });
            return;
        }
        if (!dirt.readyForHarvest() || WantList.Sample(ItemRegistry.QualifyItemId(crop.indexOfHarvest.Value) ?? "") is not Item gives)
            return;
        bool byScythe = crop.GetHarvestMethod() == StardewValley.GameData.Crops.HarvestMethod.Scythe;
        Note(SourceKind.Crop, place, new Pickup { Tile = tile, Thing = dirt, Gives = gives, Count = Math.Max(1, crop.GetData()?.HarvestMinStack ?? 1), ByScythe = byScythe, Falls = byScythe });
    }

    private void LookAt(Bush bush, GameLocation place, Point tile)
    {
        // (The game's own test before one gives anything; the walnut bushes are on the island.)
        if (bush.townBush.Value || !bush.readyForHarvest() || !bush.inBloom() || bush.size.Value == Bush.walnutBush || bush.GetShakeOffItem() is not string id || WantList.Sample(id) is not Item gives)
            return;
        Rectangle box = bush.getBoundingBox();
        Note(SourceKind.Tree, place, new Pickup
        {
            Tile = tile,
            Width = Math.Max(1, box.Width / 64),
            Thing = bush,
            Gives = gives,
            Count = bush.size.Value == Bush.greenTeaBush ? 1 : 1 + player.ForagingLevel / 4,
            Falls = true,
        }, "bush");
    }

    private void Note(SourceKind kind, GameLocation place, Pickup pickup, string of = "") => things.Add(new Thing { Kind = kind, Place = place, Pickup = pickup, Of = of });

    /*********
    ** How far, and whether it can be got to
    *********/
    /// <summary>How far a tile is on foot, in tiles; infinite if there's no way there.</summary>
    public float Distance(GameLocation place, Point tile)
    {
        string name = place.NameOrUniqueName;
        if (name == startsIn)
            return FieldPlan.Steps(at.X, at.Y, tile.X, tile.Y);
        if (!open.TryGetValue(name, out (int Length, Way By) way) && !any.TryGetValue(name, out way))
            return float.PositiveInfinity;
        return way.Length + FieldPlan.Steps(way.By.ArriveX, way.By.ArriveY, tile.X, tile.Y);
    }

    /// <summary>Why a place can't be gone into by the time the farmer gets there ("shut until 9am"), or empty.</summary>
    /// <param name="opens">When that changes today, or 0.</param>
    /// <param name="closes">When it shuts again today, or 0.</param>
    public string WhyShut(GameLocation place, out int opens, out int closes)
    {
        opens = closes = 0;
        string name = place.NameOrUniqueName;
        if (name == startsIn)
            return "";
        Dictionary<string, (int Length, Way By)> ways = open.ContainsKey(name) ? open : any;
        if (!ways.TryGetValue(name, out (int Length, Way By) way))
            return "there's no way there on foot";
        // The door that's shut may be further back than the last one (a room behind a shop).
        for (int i = 0; i < 12; i++)
        {
            int then = OpeningHours.After(Game1.timeOfDay, way.Length);
            if (OpeningHours.Shut(way.By, player, then, out opens, out int until) is string why)
                return OpeningHours.Shut(way.By, player, Game1.timeOfDay, out _, out _) is null && until > 0 ? $"shuts at {OpeningHours.Clock(until)}, before you'd get there" : why;
            if (until > 0 && (closes == 0 || until < closes))
                closes = until;
            if (way.By.From == startsIn || !ways.TryGetValue(way.By.From, out way))
                break;
        }
        return "";
    }

    /// <summary>
    /// Whether a tile in a place can really be walked up to, from where the farmer would come in: across no
    /// river, behind no fence. A place is read once for this, which takes a few milliseconds.
    /// </summary>
    public bool InReach(GameLocation place, Point tile)
    {
        Settle(place);
        return !outOfReach.Contains((place.NameOrUniqueName, tile));
    }

    /// <summary>Places with something in them that haven't been looked at for what's in reach.</summary>
    public bool SettleNext()
    {
        foreach (GameLocation place in stores.Select(store => store.Place).Concat(things.Select(thing => thing.Place)))
        {
            if (settled.Contains(place.NameOrUniqueName))
                continue;
            Settle(place);
            return true;
        }
        return false;
    }

    private void Settle(GameLocation place)
    {
        string name = place.NameOrUniqueName;
        if (settled.Contains(name) || (Patient && Ground(place) is null && Waiting))
            return;
        settled.Add(name);
        var left = new List<(Point Tile, int Width)>();
        left.AddRange(stores.Where(store => ReferenceEquals(store.Place, place)).Select(store => (store.Tile, 1)));
        left.AddRange(things.Where(thing => ReferenceEquals(thing.Place, place)).Select(thing => (thing.Pickup.Tile, thing.Pickup.Width)));
        if (left.Count == 0)
            return;
        KeepUnreached(place, left);
        foreach ((Point tile, _) in left)
        {
            outOfReach.Add((name, tile));
            ErrandPilot.Log?.Invoke($"out of reach: {name} {tile}");
        }
    }

    /// <summary>Whether there's somewhere to stand right by a tile that can be walked to: not so for whoever is behind a counter.</summary>
    public bool CanStandBy(GameLocation place, Point tile)
    {
        var left = new List<(Point Tile, int Width)> { (tile, 1) };
        KeepUnreached(place, left);
        return left.Count == 0;
    }

    /// <summary>Take out of a list of things in a place every one that can be walked up to from where the farmer comes in.</summary>
    /// <param name="round">For the place the farmer is in: by going out of it and in again elsewhere.</param>
    /// <param name="straight">Whether they have to be stood right in front of, not at a corner.</param>
    public void KeepUnreached(GameLocation place, List<(Point Tile, int Width)> left, bool round = false, bool straight = false)
    {
        try
        {
            if (Ground(place) is not GroundScanner ground)
            {
                left.Clear();
                return;
            }
            List<Point> landings = Landings(place, ground, round);
            var route = new MineRoute();
            for (int i = 0; i < landings.Count && i < LandingTries && left.Count > 0; i++)
            {
                route.Build(ground.Grid, landings[i].X, landings[i].Y);
                left.RemoveAll(thing =>
                {
                    for (int x = 0; x < thing.Width; x++)
                    {
                        if (route.BestSide(thing.Tile.X + x, thing.Tile.Y, straightOnly: straight, out _, out _))
                            return true;
                    }
                    return false;
                });
            }
        }
        catch (Exception)
        {
            // It can't be read from afar: taken to be in reach, and the walk finds out.
            left.Clear();
        }
    }

    /// <summary>Where the farmer would come into a place, the nearest way in first; or where they are, if it's this one.</summary>
    private List<Point> Landings(GameLocation place, GroundScanner ground, bool round = false)
    {
        string name = place.NameOrUniqueName;
        var landings = new List<Point>();
        if (name == startsIn && !round)
            landings.Add(at);
        else
        {
            if (open.TryGetValue(name, out (int Length, Way By) best) || any.TryGetValue(name, out best))
                landings.Add(new Point(best.By.ArriveX, best.By.ArriveY));
            foreach (Way way in Graph.All)
            {
                var landing = new Point(way.ArriveX, way.ArriveY);
                // (A row of ways side by side lands side by side: one of them is enough.)
                if (way.To == name && (way.From == startsIn || any.ContainsKey(way.From)) && !landings.Exists(other => FieldPlan.Steps(other.X, other.Y, landing.X, landing.Y) <= 6))
                    landings.Add(landing);
            }
        }
        return landings.ConvertAll(landing => new Point(Math.Clamp(landing.X, 0, ground.Grid.Width - 1), Math.Clamp(landing.Y, 0, ground.Grid.Height - 1)));
    }

    private readonly Dictionary<string, GroundScanner> grounds = new();
    private readonly Dictionary<string, GroundScanner>? pool;

    /// <summary>
    /// Asking the game about every tile of a town takes longer than a tick has. With this set (it takes a pool), that
    /// isn't done there and then: an answer that takes a place not read yet is given as if everything in it were in
    /// reach, and <see cref="Waiting"/> says that it isn't to be relied on. <see cref="ReadOn"/> until it's true, and ask again.
    /// </summary>
    public bool Patient { get; init; }
    private readonly HashSet<string> read = new();
    private GameLocation? unread;

    /// <summary>Whether the last answer was given without having read a place it depends on, or without what the shops have.</summary>
    public bool Waiting => unread is not null || unstocked;

    /// <summary>Read on in the place that's waited for, or on the shelves, for as long as the pause lets it. True once there's nothing to wait for.</summary>
    public bool ReadOn(Func<bool> pause)
    {
        if (unstocked)
        {
            unstocked = !Stock(pause);
            return false;
        }
        if (unread is null)
            return true;
        try
        {
            if (!Shared(unread.NameOrUniqueName).Prepare(unread, player, pause))
                return false;
        }
        catch (Exception)
        {
            // (Whoever needs it reads it in one go, and gets the same.)
        }
        read.Add(unread.NameOrUniqueName);
        unread = null;
        return false;   // (That was enough for one tick.)
    }

    private GroundScanner Shared(string name)
    {
        if (!pool!.TryGetValue(name, out GroundScanner? ground))
            pool[name] = ground = new GroundScanner();
        return ground;
    }

    /// <summary>What a place looks like to someone walking, with the doors inside it taken to open. Null for one that this game doesn't know from afar.</summary>
    private GroundScanner? Ground(GameLocation place)
    {
        string name = place.NameOrUniqueName;
        if (grounds.TryGetValue(name, out GroundScanner? ground))
            return ground;
        if (!FarmPilot.Known(place))
            return null;
        if (Patient && pool is not null && !read.Contains(name))
        {
            unread ??= place;
            return null;
        }
        ground = Patient && pool is not null ? Shared(name) : pool?.GetValueOrDefault(name) ?? new GroundScanner();
        ground.Read(place, player);
        if (!ReferenceEquals(place, Game1.currentLocation))
        {
            foreach (Point open in PlaceMap.Cleared(place))
                ground.Grid[open.X, open.Y] = 0f;
        }
        foreach (Point door in PlaceMap.DoorsInside(place))
        {
            if (ground.Grid.Inside(door.X, door.Y))
                ground.Grid[door.X, door.Y] = PlaceMap.Opens(place, door, player) ? 0f : MineGrid.Closed;
        }
        return grounds[name] = ground;
    }

    /*********
    ** Where one thing is
    *********/
    /// <summary>Everywhere a wanted thing can be got from, best first; the ones that are no use right now last, with why.</summary>
    /// <param name="settle">Look now at what's in reach in every place that has some, however many there are.</param>
    public List<Source> For(Want want, bool settle = false)
    {
        var sources = new List<Source>();
        if (want.NoItem)
        {
            if (want.Hunting is MineGood where && Down(where, "", want.JustDown) is Source below)
                sources.Add(below);
            return sources;
        }
        if (want.Ids.Count == 0)
            return sources;
        if (!want.CaughtOnly)
        {
            Kept(want, sources);
            Lost(want, sources);
            About(want, sources, settle);
            Sold(want, sources);
        }
        Caught(want, sources, settle);
        if (!want.CaughtOnly)
            Dug(want, sources);

        sources.RemoveAll(source => settle && source.Kind is SourceKind.Chest && !InReach(source.Place, source.Tile));
        sources.RemoveAll(source => source.Kind is SourceKind.Chest && outOfReach.Contains((source.Place.NameOrUniqueName, source.Tile)));
        foreach (Source source in sources)
        {
            if (source.Problem.Length == 0 && source.Kind is not (SourceKind.Mine or SourceKind.Shop))
                source.Problem = WhyShut(source.Place, out _, out _);
        }
        List<int> order = SourcePlan.Order(sources.Select(source => source.Offer).ToList(), Math.Max(1, want.Missing(player)));
        return order.Select(index => sources[index]).ToList();
    }

    private void Kept(Want want, List<Source> sources)
    {
        foreach (Store store in stores)
        {
            // What has been the player's before doesn't count for a quest that wants it found; what an auto-grabber took from the animals hasn't been.
            if (want.StillToCome is not null && store.Grabber is null)
                continue;
            int count = want.CountIn(store.Chest.GetItemsForPlayer());
            if (count > 0)
            {
                sources.Add(new Source
                {
                    Kind = SourceKind.Chest, Place = store.Place, Tile = store.Tile, Count = count, Distance = Distance(store.Place, store.Tile),
                    Chest = store.Chest, Grabber = store.Grabber,
                    Label = $"{count} in {(store.Name == "fridge" ? "the fridge" : store.Name == "auto-grabber" ? "an auto-grabber" : $"a {store.Name}")}, {NameOf(store.Place)}",
                });
            }
        }
    }

    private void Lost(Want want, List<Source> sources)
    {
        if (want.Lost is not (string name, Point tile) || Game1.getLocationFromName(name) is not { } place)
            return;
        sources.Add(new Source
        {
            Kind = SourceKind.Lost, Place = place, Tile = tile, Count = 1, Distance = Distance(place, tile), Label = $"On the ground, {NameOf(place)}",
            Pickups = { new Pickup { Tile = tile, Gives = want.Icon!, Thing = tile } },
        });
    }

    /// <summary>What's lying about, ripe or finished, by the place it's in.</summary>
    private void About(Want want, List<Source> sources, bool settle)
    {
        bool scythe = FarmScanner.FindTool(player, FarmTool.Scythe) >= 0;
        foreach (var group in things.Where(thing => want.Counts(thing.Pickup.Gives)).GroupBy(thing => (thing.Kind, thing.Place, thing.Pickup.ByScythe, thing.Kind is SourceKind.Machine or SourceKind.Tree ? thing.Of : "")))
        {
            if (settle)
                Settle(group.Key.Place);
            var source = new Source { Kind = group.Key.Kind, Place = group.Key.Place, Distance = float.PositiveInfinity };
            foreach (Thing thing in group)
            {
                if (outOfReach.Contains((group.Key.Place.NameOrUniqueName, thing.Pickup.Tile)))
                    continue;
                source.Pickups.Add(thing.Pickup);
                source.Count += thing.Pickup.Count;
                float distance = Distance(thing.Place, thing.Pickup.Tile);
                if (distance < source.Distance)
                {
                    source.Distance = distance;
                    source.Tile = thing.Pickup.Tile;
                }
            }
            if (source.Pickups.Count == 0)
                continue;
            string of = group.Key.Item4;
            source.Label = $"{source.Count} " + group.Key.Kind switch
            {
                SourceKind.Crop => "ripe",
                SourceKind.Tree => source.Pickups.Count > 1 ? of == "bush" ? "on bushes" : "on trees" : $"on a {of}",
                SourceKind.Machine => source.Pickups.Count > 1 ? "ready in machines" : $"ready in {(of.Length > 0 && "AEIOU".Contains(of[0]) ? "an" : "a")} {of}",
                _ => "lying about",
            } + $", {NameOf(group.Key.Place)}";
            if (group.Key.ByScythe && !scythe)
                source.Problem = "needs a scythe";
            sources.Add(source);
        }
    }

    /// <summary>A place's name for the middle of a line.</summary>
    public static string NameOf(GameLocation place) => WalkPilot.InASentence(Whereabouts.PlaceName(place));
}
