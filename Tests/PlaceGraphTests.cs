using System.Collections.Generic;
using System.Linq;
using Junimotone.Core;
using Xunit;

namespace Tests;

/// <summary>The way on foot from one place to another: which doors and map edges to take, in what order.</summary>
public class PlaceGraphTests
{
    /// <summary>A small valley: the farm, the bus stop, the town with a shop that has two doors, and the mountain.</summary>
    private static PlaceGraph Valley()
    {
        var graph = new PlaceGraph();
        // Farm <-> BusStop along the farm's east edge (two tiles of it), BusStop <-> Town.
        graph.Add(new Way("Farm", "BusStop", WayKind.Step, 80, 17, 1, 23));
        graph.Add(new Way("Farm", "BusStop", WayKind.Step, 80, 18, 1, 24));
        graph.Add(new Way("BusStop", "Farm", WayKind.Step, -1, 23, 79, 17));
        graph.Add(new Way("BusStop", "Town", WayKind.Step, 35, 23, 1, 54));
        graph.Add(new Way("Town", "BusStop", WayKind.Step, -1, 54, 34, 23));
        // The farm's north edge to the backwoods, and round by the mountain into the top of town: the long way.
        graph.Add(new Way("Farm", "Backwoods", WayKind.Step, 40, -1, 14, 39));
        graph.Add(new Way("Backwoods", "Farm", WayKind.Step, 14, 40, 40, 0));
        graph.Add(new Way("Backwoods", "Mountain", WayKind.Step, 50, 14, 1, 13));
        graph.Add(new Way("Mountain", "Backwoods", WayKind.Step, -1, 13, 49, 14));
        graph.Add(new Way("Mountain", "Town", WayKind.Step, 15, 41, 81, 1));
        graph.Add(new Way("Town", "Mountain", WayKind.Step, 81, -1, 15, 40));
        // The shop: a front door from town, and a side door.
        graph.Add(new Way("Town", "SeedShop", WayKind.Door, 43, 57, 6, 29));
        graph.Add(new Way("Town", "SeedShop", WayKind.Door, 48, 57, 20, 29));
        graph.Add(new Way("SeedShop", "Town", WayKind.Step, 6, 30, 43, 58));
        // The farmhouse.
        graph.Add(new Way("Farm", "FarmHouse", WayKind.Door, 64, 14, 3, 11));
        graph.Add(new Way("FarmHouse", "Farm", WayKind.Step, 3, 12, 64, 15));
        // The desert: no way in on foot, one way out (the bus brings you back to the stop).
        graph.Add(new Way("Desert", "BusStop", WayKind.Step, 0, 0, 22, 10));
        return graph;
    }

    private static string Places(List<Way>? route) => route is null ? "none" : string.Join(" > ", route.Select(way => way.To));

    [Fact]
    public void The_same_place_needs_no_way()
    {
        List<Way>? route = Valley().Route("Town", 10, 10, "Town");
        Assert.NotNull(route);
        Assert.Empty(route);
    }

    [Fact]
    public void A_neighbouring_place_is_one_way_off()
    {
        List<Way>? route = Valley().Route("Farm", 70, 17, "BusStop");
        Assert.Equal("BusStop", Places(route));
        Assert.Equal(WayKind.Step, route![0].Kind);
    }

    [Fact]
    public void The_route_goes_through_the_places_between()
    {
        Assert.Equal("BusStop > Town > SeedShop", Places(Valley().Route("Farm", 64, 16, "SeedShop")));
        Assert.Equal("Farm > BusStop > Town > SeedShop", Places(Valley().Route("FarmHouse", 5, 5, "SeedShop")));
    }

    [Fact]
    public void The_shorter_of_two_routes_is_taken()
    {
        // From by the farm's east edge the bus stop is the way to town, not round by the mountain.
        Assert.Equal("BusStop > Town", Places(Valley().Route("Farm", 70, 17, "Town")));
        // From the mountain, the town is straight down the path.
        Assert.Equal("Town", Places(Valley().Route("Mountain", 14, 30, "Town")));
    }

    [Fact]
    public void Of_several_tiles_of_the_same_edge_the_nearest_is_named()
    {
        List<Way> route = Valley().Route("Farm", 70, 30, "BusStop")!;
        Assert.Equal(18, route[0].Y);
        route = Valley().Route("Farm", 70, 5, "BusStop")!;
        Assert.Equal(17, route[0].Y);
    }

    [Fact]
    public void A_way_found_shut_is_gone_round()
    {
        PlaceGraph graph = Valley();
        List<Way> first = graph.Route("Town", 40, 60, "SeedShop")!;
        Assert.Equal(43, first[0].X);

        // The front door is locked: the side door is the way in.
        List<Way> second = graph.Route("Town", 40, 60, "SeedShop", way => way == first[0])!;
        Assert.Equal(48, second[0].X);

        // Both locked: there's no way in.
        Assert.Null(graph.Route("Town", 40, 60, "SeedShop", way => way.To == "SeedShop"));
    }

    [Fact]
    public void A_shut_way_in_the_middle_sends_the_route_round_the_other_side()
    {
        PlaceGraph graph = Valley();
        List<Way>? route = graph.Route("Farm", 70, 17, "Town", way => way.From == "BusStop" && way.To == "Town");
        Assert.Equal("Backwoods > Mountain > Town", Places(route));
    }

    [Fact]
    public void Ways_only_lead_the_way_they_lead()
    {
        PlaceGraph graph = Valley();
        // Out of the desert there's a way; into it there's none on foot.
        Assert.Equal("BusStop", Places(graph.Route("Desert", 5, 5, "BusStop")));
        Assert.Null(graph.Route("BusStop", 20, 20, "Desert"));
        Assert.Null(graph.Route("Farm", 20, 20, "Desert"));
    }

    [Fact]
    public void A_place_nobody_has_heard_of_has_no_route()
    {
        Assert.Null(Valley().Route("Farm", 1, 1, "Atlantis"));
        Assert.Null(Valley().Route("Atlantis", 1, 1, "Farm"));
    }

    [Fact]
    public void Where_the_person_stands_decides_between_two_doors_of_the_same_place()
    {
        PlaceGraph graph = Valley();
        // Standing between the doors: the one that lands nearer the person inside wins.
        List<Way> left = graph.Route("Town", 45, 60, "SeedShop", null, 4, 20)!;
        List<Way> right = graph.Route("Town", 46, 60, "SeedShop", null, 22, 20)!;
        Assert.Equal(43, left[0].X);
        Assert.Equal(48, right[0].X);
    }

    [Fact]
    public void The_same_way_added_twice_counts_once_and_a_way_to_its_own_place_not_at_all()
    {
        var graph = new PlaceGraph();
        var way = new Way("Town", "Beach", WayKind.Step, 54, 110, 38, 0);
        graph.Add(way);
        graph.Add(way);
        graph.Add(new Way("Town", "Town", WayKind.Step, 1, 1, 2, 2));
        graph.Add(new Way("", "Town", WayKind.Step, 1, 1, 2, 2));
        Assert.Equal(1, graph.Count);
        Assert.Single(graph.From("Town"));
        Assert.Empty(graph.From("Beach"));
    }

    [Fact]
    public void A_long_chain_of_places_is_followed_to_the_end()
    {
        var graph = new PlaceGraph();
        for (int i = 0; i < 30; i++)
        {
            graph.Add(new Way($"P{i}", $"P{i + 1}", WayKind.Step, 10, 0, 10, 20));
            graph.Add(new Way($"P{i + 1}", $"P{i}", WayKind.Step, 10, 21, 10, 1));
        }
        List<Way> route = graph.Route("P0", 5, 5, "P30")!;
        Assert.Equal(30, route.Count);
        Assert.Equal("P30", route[^1].To);
        Assert.Equal(30, graph.Route("P30", 5, 5, "P0")!.Count);
    }

    [Fact]
    public void Two_ways_that_cant_be_walked_between_arent_taken_one_after_the_other()
    {
        // Into the backwoods by the tunnel road, the mountain can't be got to: that part of the map is cut
        // off from the rest. Coming in from the farm it can.
        var graph = new PlaceGraph();
        var tunnel = new Way("BusStop", "Backwoods", WayKind.Step, 11, 9, 49, 30);
        var up = new Way("Backwoods", "Mountain", WayKind.Step, 50, 14, 1, 13);
        graph.Add(tunnel);
        graph.Add(up);
        graph.Add(new Way("BusStop", "Farm", WayKind.Step, -1, 23, 79, 17));
        graph.Add(new Way("Farm", "Backwoods", WayKind.Step, 40, -1, 14, 39));

        Assert.Equal("Backwoods > Mountain", Places(graph.Route("BusStop", 12, 12, "Mountain")));
        List<Way>? round = graph.Route("BusStop", 12, 12, "Mountain", walked: (first, second) => first == tunnel && second == up ? float.PositiveInfinity : null);
        Assert.Equal("Farm > Backwoods > Mountain", Places(round));

        // Cut off every way through, and there's none.
        Assert.Null(graph.Route("BusStop", 12, 12, "Mountain", walked: (_, second) => second == up ? float.PositiveInfinity : null));
    }

    [Fact]
    public void AWayThatLandsOnTheWrongSideIsNotTheLastOne()
    {
        // Into the farm from the north is the short way, but rubble cuts that corner off from the house.
        var graph = new PlaceGraph();
        var north = new Way("Backwoods", "Farm", WayKind.Step, 14, 40, 40, 0);
        graph.Add(north);
        graph.Add(new Way("Backwoods", "Mountain", WayKind.Step, 50, 14, 0, 13));
        graph.Add(new Way("Mountain", "Town", WayKind.Step, 15, 41, 81, 0));
        graph.Add(new Way("Town", "BusStop", WayKind.Step, -1, 54, 43, 23));
        graph.Add(new Way("BusStop", "Farm", WayKind.Step, -1, 23, 79, 17));

        Assert.Equal("Farm", Places(graph.Route("Backwoods", 40, 14, "Farm", toX: 60, toY: 17)));
        Assert.Equal("Mountain > Town > BusStop > Farm", Places(graph.Route("Backwoods", 40, 14, "Farm", toX: 60, toY: 17, walked: (last, next) => last == north && next is null ? float.PositiveInfinity : null)));
        Assert.Null(graph.Route("Backwoods", 40, 14, "Farm", walked: (_, next) => next is null ? float.PositiveInfinity : null));
    }

    [Fact]
    public void TheMinecartIsTakenWhereItIsQuicker()
    {
        PlaceGraph graph = Valley();
        var cart = new Way("BusStop", "Town", WayKind.Cart, 14, 4, 105, 81);
        graph.Add(cart);

        // To the far east of town the cart is the short way; to the near side it isn't.
        Assert.Contains(cart, graph.Route("Farm", 60, 17, "Town", toX: 100, toY: 80)!);
        Assert.DoesNotContain(cart, graph.Route("Farm", 60, 17, "Town", toX: 5, toY: 54)!);
        // Not running, it's on foot.
        Assert.Equal("BusStop > Town", Places(graph.Route("Farm", 60, 17, "Town", shut: way => way.Kind == WayKind.Cart, toX: 100, toY: 80)));
    }

    [Fact]
    public void ARideCostsMoreThanADoor()
    {
        // The same walk either way: on foot, then.
        var graph = new PlaceGraph();
        graph.Add(new Way("a", "b", WayKind.Cart, 5, 0, 5, 5));
        var step = new Way("a", "b", WayKind.Step, 5, 0, 5, 5);
        graph.Add(step);
        Assert.Equal(step, Assert.Single(graph.Route("a", 0, 0, "b")!));
        Assert.Equal(5 + PlaceGraph.CartCost, PlaceGraph.Length(new[] { new Way("a", "b", WayKind.Cart, 5, 0, 5, 5) }, 0, 0));
    }

    [Fact]
    public void AWalkThatIsLongerThanItLooksGivesWayToAnother()
    {
        // Straight through town looks shortest, but measured on the ground it's a long way round a river.
        PlaceGraph graph = Valley();
        Assert.Equal("Town > Mountain", Places(graph.Route("BusStop", 30, 23, "Mountain")));
        List<Way>? round = graph.Route("BusStop", 30, 23, "Mountain", walked: (last, next) => last?.To == "Town" && next?.To == "Mountain" ? 500f : null);
        Assert.Equal("Farm > Backwoods > Mountain", Places(round));
    }

    [Fact]
    public void AskedAgainUntilNothingIsLeftToMeasureItFindsTheShortest()
    {
        // The way the walker uses it: take a route, measure its legs, ask again. The walks are all longer than they look, each by its own amount.
        PlaceGraph graph = Valley();
        graph.Add(new Way("BusStop", "Town", WayKind.Cart, 14, 4, 105, 81));
        float Real(Way? last, Way? next)
        {
            (int x, int y) = last is Way a ? (a.ArriveX, a.ArriveY) : (60, 17);
            (int toX, int toY) = next is Way b ? (b.X, b.Y) : (43, 57);
            float straight = System.Math.Max(System.Math.Abs(x - toX), System.Math.Abs(y - toY));
            return straight * (1f + (x * 7 + toY * 13 & 15) / 8f);
        }
        float Whole(List<Way> route)
        {
            float length = 0;
            Way? last = null;
            foreach (Way way in route)
            {
                length += Real(last, way) + (way.Kind == WayKind.Cart ? PlaceGraph.CartCost : PlaceGraph.ChangeCost);
                last = way;
            }
            return length + Real(last, null);
        }

        var measured = new Dictionary<(Way?, Way?), float>();
        List<Way>? found = null;
        for (int tries = 0; tries < 100; tries++)
        {
            found = graph.Route("Farm", 60, 17, "SeedShop", toX: 43, toY: 57, walked: (last, next) => measured.TryGetValue((last, next), out float length) ? length : null);
            var legs = found!.Select((way, i) => ((Way?)(i == 0 ? null : found![i - 1]), (Way?)way)).Append((found![^1], null)).ToList();
            if (legs.All(measured.ContainsKey))
                break;
            foreach ((Way? last, Way? next) in legs)
                measured[(last, next)] = Real(last, next);
        }
        List<Way> best = graph.Route("Farm", 60, 17, "SeedShop", toX: 43, toY: 57, walked: (last, next) => Real(last, next))!;
        Assert.Equal(Whole(best), Whole(found!), 3);
        Assert.True(measured.Count < 40, $"{measured.Count} legs measured");
    }

    [Fact]
    public void LengthAddsUpTheWalksAndTheChanges()
    {
        // 3 tiles to the first way, then 5 from where it lands to the next.
        var route = new[] { new Way("a", "b", WayKind.Door, 3, 0, 10, 10), new Way("b", "c", WayKind.Step, 15, 12, 0, 0) };
        Assert.Equal(3 + 5 + 2 * PlaceGraph.ChangeCost, PlaceGraph.Length(route, 0, 0));
        Assert.Equal(0, PlaceGraph.Length(System.Array.Empty<Way>(), 4, 4));
    }

    [Fact]
    public void EveryPlaceInReachWithTheLengthOfTheShortestWay()
    {
        PlaceGraph graph = Valley();
        var reach = graph.Reach("Farm", 60, 17);
        Assert.Equal(new[] { "Backwoods", "BusStop", "FarmHouse", "Mountain", "SeedShop", "Town" }, reach.Keys.OrderBy(name => name, System.StringComparer.Ordinal));
        // (Neither where it starts nor the desert, which there's no way to on foot.)
        foreach (string place in reach.Keys)
        {
            List<Way> route = graph.Route("Farm", 60, 17, place)!;
            Assert.Equal(PlaceGraph.Length(route, 60, 17), reach[place].Length);
            Assert.Equal(route[^1], reach[place].By);
        }
    }

    [Fact]
    public void AShutDoorPutsWhatIsBehindItOutOfReach()
    {
        var reach = Valley().Reach("Farm", 60, 17, way => way.Kind == WayKind.Door);
        Assert.False(reach.ContainsKey("SeedShop"));
        Assert.False(reach.ContainsKey("FarmHouse"));
        Assert.True(reach.ContainsKey("Town"));
    }
}
