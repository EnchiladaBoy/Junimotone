using System;
using System.Collections.Generic;
using System.Linq;
using Junimotone.Core;
using Junimotone.People;
using Junimotone.Walking;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.GameData.Shops;
using StardewValley.Internal;
using StardewValley.Locations;

namespace Junimotone.Items;

/// <summary>The part of the finder that knows the shops: where their counters are, what they have today, and who has to be behind them.</summary>
internal sealed partial class Finder
{
    /// <summary>One thing on a shop's shelves, as it would be sold right now.</summary>
    internal sealed record Ware(Item Item, int Price, int Stock);

    /// <summary>What the shops have, kept while nothing about it can have changed: it takes a few milliseconds to read each.</summary>
    private static readonly Dictionary<string, List<Ware>> Shelves = new();
    private static (ulong Save, int Day, int Time, long Player) shelvesAt;

    private List<Counter>? counters;
    private readonly Dictionary<Counter, List<(Point Tile, Point Stand)>> standing = new();

    /// <summary>Forget what's on the shelves: something has been bought, or another game opened.</summary>
    public static void ForgetShelves() => Shelves.Clear();

    /*********
    ** Counters
    *********/
    /// <summary>Every shop counter there's a way to on foot, by what the maps say about their tiles.</summary>
    private List<Counter> Counters()
    {
        if (counters is not null)
            return counters;
        counters = new List<Counter>();
        foreach (string name in any.Keys.Append(startsIn).ToList())
        {
            if (Game1.getLocationFromName(name) is not { } place || OpeningHours.ClosedDown(name))
                continue;
            try
            {
                foreach (IGrouping<string, (Point At, string[] Words)> shop in PlaceMap.Pressed(place).Where(press => ShopOf(press.Words) is not null).GroupBy(press => ShopOf(press.Words)!))
                {
                    counters.Add(new Counter(name, shop.Select(press => press.At).ToList(), shop.Key, shop.Key == "IceCreamStand" ? "the ice cream stand" : NameOf(place)));
                }
                // (The cart isn't on the map: the forest knows where it stands, and on which days.)
                if (place is Forest { travelingMerchantDay: true } forest && Game1.timeOfDay < CartLeaves)
                {
                    Point cart = forest.GetTravelingMerchantCartTile();
                    counters.Add(new Counter(name, new List<Point> { new(cart.X + 4, cart.Y + 1) }, "Traveler", "the travelling cart"));
                }
            }
            catch (Exception)
            {
                // A place that can't be read has no shop, as far as this goes.
            }
        }
        return counters;
    }

    private const int CartLeaves = 2000;

    /// <summary>The shop a tile of the map opens, by its name in the game's data; null for anything else.</summary>
    private static string? ShopOf(string[] action) => action[0] switch
    {
        "Buy" => action.Length > 1 ? action[1] switch { "General" => "SeedShop", "Fish" => "FishShop", _ => null } : null,
        "Carpenter" or "Blacksmith" or "AnimalShop" or "Saloon" or "AdventureShop" or "IceCreamStand" => action[0],
        "HospitalShop" => "Hospital",
        "JojaShop" => "Joja",
        "OpenShop" => action.Length > 1 ? action[1] : null,
        _ => null,
    };

    /// <summary>
    /// Which tiles of a counter can be pressed, and from where. From below, if that can be walked to: most of
    /// them can be bought at from the front only. None if something is in the way.
    /// </summary>
    private List<(Point Tile, Point Stand)> Standing(Counter counter, GameLocation place)
    {
        // (Asked only once something wanted is on its shelves: it takes a look at the whole place.)
        if (standing.TryGetValue(counter, out List<(Point Tile, Point Stand)>? known))
            return known;
        var all = counter.Tiles.OrderBy(tile => tile.Y).ThenBy(tile => tile.X).ToList();
        GroundScanner? ground = Ground(place);
        var ways = new List<MineRoute>();
        if (ground is not null)
        {
            foreach (Point landing in Landings(place, ground).Take(LandingTries))
            {
                var route = new MineRoute();
                route.Build(ground.Grid, landing.X, landing.Y);
                ways.Add(route);
            }
        }
        foreach ((int x, int y) in new[] { (0, 1), (1, 0), (-1, 0) })
        {
            var spots = new List<(Point, Point)>();
            foreach (Point tile in all)
            {
                var stand = new Point(tile.X + x, tile.Y + y);
                if (ground is null || (ground.Grid.IsOpen(stand.X, stand.Y) && ways.Exists(way => way.CanReach(stand.X, stand.Y))))
                    spots.Add((tile, stand));
            }
            if (spots.Count > 0 && Waiting)
                return spots;   // (Not to be remembered.)
            if (spots.Count > 0)
                return standing[counter] = spots;
        }
        return standing[counter] = new List<(Point, Point)>();
    }

    /*********
    ** Shelves
    *********/
    /// <summary>(For a patient one:) whether an answer takes shelves that haven't been read since the clock last moved.</summary>
    private bool unstocked;

    /// <summary>Read what the shops have, one after another, for as long as the pause lets it: all of them together take longer than a tick has. True once that's done.</summary>
    private bool Stock(Func<bool> pause)
    {
        foreach (Counter counter in Counters())
        {
            if (Stocked(counter.Shop))
                continue;
            if (pause())
                return false;
            OnSale(counter.Shop);
        }
        return true;
    }

    private static bool Stocked(string shop)
    {
        var now = (Game1.uniqueIDForThisGame, Game1.Date.TotalDays, Game1.timeOfDay, Game1.player.UniqueMultiplayerID);
        if (now != shelvesAt)
        {
            shelvesAt = now;
            Shelves.Clear();
        }
        return Shelves.ContainsKey(shop);
    }

    /// <summary>What a shop sells for money right now, one line for each thing.</summary>
    private static List<Ware> OnSale(string shop)
    {
        Stocked(shop);
        if (Shelves.TryGetValue(shop, out List<Ware>? wares))
            return wares;
        wares = new List<Ware>();
        Shelves[shop] = wares;
        try
        {
            if (!DataLoader.Shops(Game1.content).TryGetValue(shop, out ShopData? data) || data.Currency != 0)
                return wares;
            foreach (KeyValuePair<ISalable, ItemStockInformation> entry in ShopBuilder.GetShopStock(shop, data))
            {
                if (IsPlain(entry.Key, entry.Value) && entry.Key is Item item)
                    wares.Add(new Ware(item, entry.Value.Price, entry.Value.Stock));
            }
        }
        catch (Exception)
        {
            // Not a shop this can read: nothing is bought there.
        }
        return wares;
    }

    /// <summary>Whether something in a shop is sold one at a time for money: no recipe, and nothing to be given for it.</summary>
    internal static bool IsPlain(ISalable thing, ItemStockInformation stock) =>
        thing is Item { IsRecipe: false } && thing.Stack == 1 && stock.TradeItem is null && stock.Price > 0 && stock.Stock > 0;

    /*********
    ** Who's behind the counter
    *********/
    /// <summary>Why nobody would serve the farmer at a counter at a time of day, or empty.</summary>
    /// <param name="spot">Which of the counter's tiles to press, for whoever is behind it.</param>
    /// <param name="until">When the keeper leaves again, or 0.</param>
    private static string Unattended(Counter counter, List<(Point Tile, Point Stand)> spots, int time, out (Point Tile, Point Stand) spot, out int until)
    {
        spot = spots[0];
        until = 0;
        if (counter.Shop is "Traveler" or "Joja" or "AdventureShop" || !DataLoader.Shops(Game1.content).TryGetValue(counter.Shop, out ShopData? data))
            return "";
        List<ShopOwnerData> owners = ShopBuilder.GetCurrentOwners(data).ToList();
        // (Some say in so many words that they're shut now: the ice cream in winter.)
        if (owners.Exists(owner => owner.Type == ShopOwnerType.AnyOrNone))
            return owners.TrueForAll(owner => owner.ClosedMessage is not null) || owners.Find(owner => owner.Type == ShopOwnerType.AnyOrNone)!.ClosedMessage is not null ? "shut today" : "";
        List<string> names = owners.Where(owner => owner.Type == ShopOwnerType.NamedNpc).Select(owner => owner.Name).ToList();
        // (The clinic is served by whoever is at its counter: the doctor, or his nurse.)
        if (names.Count == 0 && counter.Shop == "Hospital")
            names = new List<string> { "Harvey", "Maru" };
        foreach (string name in names)
        {
            // (With the keeper on the island there's a box for the money.)
            if (Game1.IsVisitingIslandToday(name))
                return "";
            if (Whereabouts.StayAt(name, time) is not Stay stay || stay.Place != counter.Place)
                continue;
            foreach ((Point Tile, Point Stand) at in spots)
            {
                if (stay.X < 0 || Serves(counter.Shop, at.Tile, stay.X - at.Tile.X, stay.Y - at.Tile.Y))
                {
                    spot = at;
                    until = stay.Until;
                    return "";
                }
            }
        }
        return names.Count == 0 ? "" : $"{Game1.getCharacterFromName(names[0])?.displayName ?? names[0]} isn't at the counter";
    }

    /// <summary>Whether a keeper so many tiles from the pressed one sells anything, by each shop's own rule.</summary>
    private static bool Serves(string shop, Point tile, int x, int y) => shop switch
    {
        "SeedShop" => y == -1 && Math.Abs(x) <= 1,
        "AnimalShop" => y == -1 && x is 0 or -1,
        "Hospital" => y == -1 && x is 0 or -1,
        "IceCreamStand" => x == 0 && y is < 0 and >= -3,
        "Carpenter" => x * x + y * y <= 9,
        "Saloon" => y is -1 or -2,
        "FishShop" => y < 0,
        _ => true,
    };

    /*********
    ** Sources
    *********/
    /// <summary>What's wrong with a shop whose price is more than the farmer has.</summary>
    public const string TooDear = "you don't have that much";

    /// <summary>The shops that have it today.</summary>
    private void Sold(Want want, List<Source> sources)
    {
        if (Patient && !Counters().TrueForAll(counter => Stocked(counter.Shop)))
        {
            unstocked = true;
            return;
        }
        foreach (Counter counter in Counters())
        {
            Ware? best = null;
            foreach (Ware ware in OnSale(counter.Shop))
            {
                if (want.Counts(ware.Item) && (best is null || ware.Price < best.Price))
                    best = ware;
            }
            if (best is null || Game1.getLocationFromName(counter.Place) is not { } place)
                continue;
            List<(Point Tile, Point Stand)> spots = Standing(counter, place);
            bool blocked = spots.Count == 0;
            if (blocked)
                spots = counter.Tiles.Select(tile => (tile, new Point(tile.X, tile.Y + 1))).ToList();
            float distance = Distance(place, spots[0].Stand);
            int arrival = OpeningHours.After(Game1.timeOfDay, distance);
            string problem = WhyShut(place, out _, out int closes);
            string nobody = Unattended(counter, spots, arrival, out (Point Tile, Point Stand) spot, out int until);
            if (counter.Shop == "Traveler")
            {
                closes = CartLeaves;
                nobody = arrival >= CartLeaves ? $"gone at {OpeningHours.Clock(CartLeaves)}" : "";
            }
            if (problem.Length == 0)
                problem = blocked ? "something is in the way there" : nobody;
            if (until > 0 && (closes == 0 || until < closes))
                closes = until;
            if (problem.Length == 0 && best.Price > player.Money)
                problem = TooDear;
            string stock = best.Stock < 100 ? $", {best.Stock} left" : "";
            sources.Add(new Source
            {
                Kind = SourceKind.Shop, Place = place, Tile = spot.Tile, Stand = spot.Stand, Distance = distance, Price = best.Price,
                Count = best.Stock == int.MaxValue ? SourcePlan.NoEnd : best.Stock,
                Counter = counter, Ware = best.Item.QualifiedItemId, Problem = problem,
                Label = $"{Capital(counter.Name)}, {ErrandPilot.Money(best.Price)}{stock}{(problem.Length == 0 && closes > 0 ? $", open until {OpeningHours.Clock(closes)}" : "")}",
            });
        }
    }

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpper(text[0]) + text.Substring(1);
}
