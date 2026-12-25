using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Junimotone.Core;
using StardewValley;
using StardewValley.GameData.Characters;
using StardewValley.Pathfinding;

namespace Junimotone.People;

/// <summary>One line of the list of where everyone is.</summary>
internal sealed class Person
{
    /// <summary>The name to show ("???" for a villager the Social tab doesn't name yet).</summary>
    public string Name = "";

    /// <summary>The place they're in.</summary>
    public string Place = "";

    /// <summary>A second line: where they're walking to, or that the place is worked out from their schedule.</summary>
    public string Detail = "";

    /// <summary>The place comes from their schedule, not from the game.</summary>
    public bool Estimated;

    /// <summary>The villager, or null for another player.</summary>
    public NPC? Npc;

    /// <summary>The other player, or null for a villager.</summary>
    public Farmer? Player;
}

/// <summary>Where one person is right now, for walking to them.</summary>
/// <param name="Place">The place they're in, or null if it can't be told.</param>
/// <param name="Tile">The tile they're on, when this game is being told (they're in a place it's running).</param>
/// <param name="Guess">The place comes from their schedule, not from the game.</param>
/// <param name="Problem">Why they can't be walked to ("they're away"), or empty.</param>
/// <param name="Who">The villager or player, as this game has them now.</param>
internal readonly record struct Spot(GameLocation? Place, Point? Tile, bool Guess, string Problem, Character? Who);

/// <summary>
/// Finds where every villager and every other player is right now.
/// <para>
/// In single-player, and for whoever hosts a co-op farm, the game knows where everyone is and this just
/// reads it. A farmhand's game is only told about the area it's in (and the farm), so for villagers
/// anywhere else this works their place out from today's schedule, using the game's own schedule reader,
/// and marks it as such. That's a good guess on an ordinary day and wrong whenever the day isn't ordinary:
/// festivals, a rainy day where the host's game picked the other rain schedule, visits to the island, and
/// anyone who has been talked to or blocked on their way.
/// </para>
/// </summary>
internal static class Whereabouts
{
    /// <summary>Today's schedules by villager, as the game's reader gives them. Kept for the day.</summary>
    private static readonly Dictionary<string, List<Leg>> Schedules = new();
    private static int schedulesDay = -1;
    private static ulong schedulesSave;

    /// <summary>For testing: treat this game as a farmhand's, so every place is worked out from the schedule.</summary>
    internal static bool EstimateEverything { get; set; }

    /// <summary>List everyone, other players first, then villagers in the order asked for.</summary>
    public static List<Person> Find(PeopleOrder order)
    {
        var people = new List<Person>();
        if (!Context())
            return people;

        foreach (Farmer farmer in Game1.getOnlineFarmers())
        {
            if (farmer.IsLocalPlayer)
                continue;
            people.Add(new Person
            {
                Name = farmer.Name,
                Place = PlaceName(farmer.currentLocation),
                Player = farmer,
            });
        }
        int players = people.Count;

        // The same villagers the Social tab lists, named the way it names them.
        Dictionary<string, Sighting> found = Villagers();
        bool festival = Utility.isFestivalDay();
        foreach (Sighting sighting in found.Values)
        {
            NPC npc = sighting.Npc;
            if (!npc.CanSocialize)
                continue;
            bool live = sighting.Live && !EstimateEverything;
            bool met = Game1.player.friendshipData.ContainsKey(npc.Name);
            string name = npc.displayName;
            switch (npc.GetData()?.SocialTab)
            {
                case SocialTabBehavior.HiddenAlways:
                    continue;
                case SocialTabBehavior.HiddenUntilMet when !met:
                    continue;
                case SocialTabBehavior.UnknownUntilMet when !met:
                    name = "???";
                    break;
            }

            var person = new Person { Name = name, Npc = npc };
            if (npc.IsInvisible)
            {
                // Out of the valley for now (Willy on the first day, for one).
                person.Place = "Away";
                person.Estimated = !live;
                if (person.Estimated)
                    person.Detail = "As far as your game knows";
            }
            else if (live)
            {
                person.Place = PlaceName(sighting.Place);
                string? heading = HeadingOf(npc, sighting.Place);
                if (heading is not null)
                    person.Detail = $"Walking to {heading}";
            }
            else if (festival)
            {
                person.Estimated = true;
                person.Place = "Can't tell";
                person.Detail = "Festival day: schedules don't apply";
            }
            else
            {
                person.Estimated = true;
                Whereabout guess = DayPlan.At(ScheduleOf(npc), npc.DefaultMap ?? "", Game1.timeOfDay);
                if (guess.Heading is null)
                {
                    person.Place = PlaceName(guess.Place);
                    person.Detail = "By schedule";
                }
                else
                {
                    // Somewhere between the two: which map they're crossing right now can't be told.
                    person.Place = $"On the way to {PlaceName(guess.Heading)}";
                    person.Detail = $"By schedule, from {PlaceName(guess.Place)}";
                }
            }
            people.Add(person);
        }

        people.Sort(players, people.Count - players, Comparer<Person>.Create((a, b) =>
        {
            int byPlace = order == PeopleOrder.Place ? string.Compare(a.Place, b.Place, StringComparison.CurrentCultureIgnoreCase) : 0;
            if (byPlace != 0)
                return byPlace;
            // Unnamed villagers go last.
            int unknown = (a.Name == "???").CompareTo(b.Name == "???");
            return unknown != 0 ? unknown : string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
        }));
        return people;
    }

    /// <summary>
    /// Where one person is right now: a villager by the game's name for them, or another player by their
    /// number. The same sources as the list: the game where it knows, today's schedule where it doesn't.
    /// </summary>
    public static Spot Locate(string? villager, long player)
    {
        if (!Context())
            return new Spot(null, null, false, "the game isn't ready", null);
        if (villager is null)
        {
            foreach (Farmer farmer in Game1.getOnlineFarmers())
            {
                if (farmer.UniqueMultiplayerID != player)
                    continue;
                GameLocation? where = farmer.currentLocation;
                if (where is null)
                    return new Spot(null, null, false, "nobody knows where they are", farmer);
                // (Another player's exact tile is only sent to players in the same place.)
                return new Spot(where, ReferenceEquals(where, Game1.currentLocation) ? farmer.TilePoint : null, false, "", farmer);
            }
            return new Spot(null, null, false, "they've left the game", null);
        }

        if (!Villagers().TryGetValue(villager, out Sighting sighting))
            return new Spot(null, null, false, "nobody knows where they are", null);
        NPC npc = sighting.Npc;
        if (npc.IsInvisible)
            return new Spot(null, null, false, "they're away", npc);
        // Seen for real: by a game that's told everything, or standing in the place this one is running.
        bool here = ReferenceEquals(sighting.Place, Game1.currentLocation) && sighting.Place.characters.Contains(npc);
        if ((sighting.Live && !EstimateEverything) || (sighting.Live && here))
            return new Spot(sighting.Place, npc.TilePoint, false, "", npc);
        if (Utility.isFestivalDay())
            return new Spot(null, null, true, "it's a festival day, and schedules don't apply", npc);

        Whereabout guess = DayPlan.At(ScheduleOf(npc), npc.DefaultMap ?? "", Game1.timeOfDay);
        string name = guess.Heading ?? guess.Place;
        GameLocation? place = null;
        try
        {
            place = string.IsNullOrEmpty(name) ? null : Game1.getLocationFromName(name);
        }
        catch (Exception)
        {
            // A place the game can't find by that name.
        }
        return place is null
            ? new Spot(null, null, true, "their schedule doesn't say where they are", npc)
            : new Spot(place, null, true, "", npc);
    }

    /// <summary>
    /// Where a villager will be at a time later today, and until when, or null if that can't be told: where
    /// they're standing now, if they don't set off for anywhere before that, and otherwise what their schedule says.
    /// </summary>
    public static Stay? StayAt(string villager, int time)
    {
        if (!Context() || !Villagers().TryGetValue(villager, out Sighting sighting) || sighting.Npc.IsInvisible)
            return null;
        NPC npc = sighting.Npc;
        List<Leg> legs = Utility.isFestivalDay() ? new List<Leg>() : ScheduleOf(npc);
        // Seen for real, standing still, and staying there.
        if (sighting.Live && !EstimateEverything && npc.controller is null && !legs.Exists(leg => leg.Time > Game1.timeOfDay && leg.Time <= time))
        {
            string place = sighting.Place.NameOrUniqueName;
            return new Stay(place, npc.TilePoint.X, npc.TilePoint.Y, DayPlan.LeavesAt(legs, place, npc.TilePoint.X, npc.TilePoint.Y, time));
        }
        return DayPlan.StayAt(legs, time) ?? (npc.DefaultMap is { Length: > 0 } home ? new Stay(home, -1, -1, DayPlan.LeavesAt(legs, home, -1, -1, time)) : null);
    }

    /// <summary>Whether any place in the list is a guess on this game (it's a co-op farmhand's).</summary>
    public static bool Guesses => !Game1.IsMasterGame || EstimateEverything;

    /// <summary>Whether <see cref="Locate"/> can tell where someone is without working out their day first.</summary>
    public static bool Placed(string villager) =>
        !Guesses || !Context() || (schedulesDay == Game1.Date.TotalDays && schedulesSave == Game1.uniqueIDForThisGame && Schedules.ContainsKey(villager)) || !Villagers().ContainsKey(villager);

    /// <summary>
    /// The same, and if it can't, it's worked out now and the answer is still no: a day takes long enough that one is
    /// enough for a tick. (The host's game has them all ready.)
    /// </summary>
    public static bool Ready(string villager)
    {
        if (Placed(villager))
            return true;
        ScheduleOf(Villagers()[villager].Npc);
        return false;
    }

    private static bool Context() => StardewModdingAPI.Context.IsWorldReady && Game1.player is not null;

    /// <summary>A villager, the place their copy is in, and whether the game is being told what happens there.</summary>
    private readonly record struct Sighting(NPC Npc, GameLocation Place, bool Live);

    /// <summary>
    /// Every villager seen on this game since it was loaded. A farmhand's game holds a copy of each villager
    /// at home, and swaps the area the farmhand stands in for the host's live one. A villager who lives in
    /// that area and has walked out of it is then in neither, so the last copy seen stands in for them.
    /// </summary>
    private static readonly Dictionary<string, NPC> Roster = new();
    private static ulong rosterSave;

    /// <summary>Note who exists. Called when a save is loaded or joined, and each morning.</summary>
    public static void Remember()
    {
        if (Context())
            Villagers();
    }

    /// <summary>Forget everything about the save that was open.</summary>
    public static void Reset()
    {
        Roster.Clear();
        Schedules.Clear();
        schedulesDay = -1;
    }

    /// <summary>Every villager by name, the copy the game is running where there is one.</summary>
    private static Dictionary<string, Sighting> Villagers()
    {
        var found = new Dictionary<string, Sighting>();
        Utility.ForEachLocation(location =>
        {
            bool live = Game1.IsMasterGame || location.IsActiveLocation();
            foreach (NPC npc in location.characters)
            {
                if (npc.EventActor || !npc.IsVillager || npc.Name is null)
                    continue;
                if (!found.TryGetValue(npc.Name, out Sighting other) || (!other.Live && live))
                    found[npc.Name] = new Sighting(npc, location, live);
            }
            return true;
        });

        if (Game1.uniqueIDForThisGame != rosterSave)
        {
            Roster.Clear();
            rosterSave = Game1.uniqueIDForThisGame;
        }
        foreach (Sighting sighting in found.Values)
            Roster[sighting.Npc.Name] = sighting.Npc;
        if (Game1.IsMasterGame)
            return found;

        // A farmhand's game: add back whoever has walked out of the area it's in.
        GameLocation nowhere = Game1.currentLocation;
        foreach (KeyValuePair<string, NPC> known in Roster)
        {
            if (!found.ContainsKey(known.Key))
                found[known.Key] = new Sighting(known.Value, nowhere, Live: false);
        }
        foreach (KeyValuePair<string, CharacterData> entry in Game1.characterData)
        {
            if (found.ContainsKey(entry.Key) || !entry.Value.SpawnIfMissing)
                continue;
            NPC? made = Make(entry.Key, entry.Value);
            if (made is null)
                continue;
            Roster[entry.Key] = made;
            found[entry.Key] = new Sighting(made, nowhere, Live: false);
        }
        return found;
    }

    /// <summary>A copy of a villager this game has never seen, made the way the game makes one. It's put nowhere.</summary>
    private static NPC? Make(string name, CharacterData data)
    {
        try
        {
            if (!GameStateQuery.CheckConditions(data.UnlockConditions))
                return null;
            NPC.ReadNpcHomeData(data, null, out string home, out Point tile, out int direction);
            string texture = NPC.getTextureNameForCharacter(name);
            return new NPC(new AnimatedSprite("Characters\\" + texture, 0, data.Size.X, data.Size.Y), new Vector2(tile.X * 64, tile.Y * 64), home, direction, name, data.CanBeRomanced, Game1.content.Load<Texture2D>("Portraits\\" + texture));
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Where a villager the game is running is walking to.</summary>
    private static string? HeadingOf(NPC npc, GameLocation place)
    {
        if (!Game1.IsMasterGame)
        {
            // A farmhand's game isn't told the route, only the position: go by the schedule while they're moving.
            if (!npc.isMoving() || Utility.isFestivalDay())
                return null;
            Whereabout guess = DayPlan.At(ScheduleOf(npc), npc.DefaultMap ?? "", Game1.timeOfDay);
            return guess.Heading is null || guess.Heading == place.Name ? null : PlaceName(guess.Heading);
        }
        if (npc.controller is null || npc.Schedule is null || npc.currentLocation is null)
            return null;
        SchedulePathDescription? latest = null;
        int latestTime = -1;
        foreach (KeyValuePair<int, SchedulePathDescription> entry in npc.Schedule)
        {
            if (entry.Key <= Game1.timeOfDay && entry.Key > latestTime)
            {
                latestTime = entry.Key;
                latest = entry.Value;
            }
        }
        if (latest?.targetLocationName is null || latest.targetLocationName == npc.currentLocation.Name)
            return null;
        return PlaceName(latest.targetLocationName);
    }

    /// <summary>A villager's schedule for today, read with the game's own reader. Empty if they have none.</summary>
    private static List<Leg> ScheduleOf(NPC npc)
    {
        int day = Game1.Date.TotalDays;
        if (day != schedulesDay || Game1.uniqueIDForThisGame != schedulesSave)
        {
            Schedules.Clear();
            schedulesDay = day;
            schedulesSave = Game1.uniqueIDForThisGame;
        }
        if (Schedules.TryGetValue(npc.Name, out List<Leg>? legs))
            return legs;

        legs = new List<Leg>();
        Schedules[npc.Name] = legs;
        try
        {
            // A stand-in reads the schedule, so nothing about the real villager changes.
            var reader = new NPC
            {
                Name = npc.Name,
                DefaultMap = npc.DefaultMap,
                DefaultPosition = npc.DefaultPosition,
                Gender = npc.Gender,
            };
            reader.currentLocation = Game1.getLocationFromName(npc.DefaultMap);
            if (reader.TryLoadSchedule() && reader.Schedule is not null)
            {
                foreach (KeyValuePair<int, SchedulePathDescription> entry in reader.Schedule)
                {
                    if (entry.Value?.targetLocationName is { Length: > 0 } target)
                        legs.Add(new Leg(entry.Key, target, entry.Value.route?.Count ?? 0, entry.Value.targetTile.X, entry.Value.targetTile.Y));
                }
            }
        }
        catch (Exception)
        {
            // No schedule that can be read: they're taken to be at home.
        }
        return legs;
    }

    /*********
    ** Place names
    *********/
    /// <summary>The name to show for a place.</summary>
    public static string PlaceName(GameLocation? location) => location is null ? "Nowhere to be seen" : PlaceName(location.NameOrUniqueName, location);

    /// <summary>The name to show for a place, from the game's own name for it.</summary>
    public static string PlaceName(string? name) => PlaceName(name, null);

    private static string PlaceName(string? name, GameLocation? location)
    {
        if (string.IsNullOrEmpty(name))
            return "Nowhere to be seen";

        // Mine and volcano floors are made as they're entered: name them without asking the game for them.
        if (TryFloor(name, "UndergroundMine", out int floor))
            return floor == 77377 ? "Quarry Mine" : floor > 120 ? $"Skull Cavern, floor {floor - 120}" : $"The Mines, floor {floor}";
        if (TryFloor(name, "VolcanoDungeon", out floor))
            return floor == 0 ? "Volcano entrance" : $"Volcano, floor {floor}";

        if (Names.TryGetValue(name, out string? cached))
            return cached;
        try
        {
            location ??= Game1.getLocationFromName(name);
        }
        catch (Exception)
        {
            location = null;
        }
        string key = location?.Name ?? name;
        // Farm buildings: the game only has the farm's name for these.
        string? building = location switch
        {
            StardewValley.Locations.Cabin cabin => cabin.owner is { isCustomized.Value: true } owner ? $"{owner.Name}'s cabin" : "A cabin",
            StardewValley.Locations.FarmHouse => "The farmhouse",
            StardewValley.Locations.Cellar => "A cellar",
            _ => key switch
            {
                "Greenhouse" => "The greenhouse",
                "FarmCave" => "The farm cave",
                _ => location?.ParentBuilding is { } around ? NameOfBuilding(around) : null,
            },
        };
        if (building is not null)
        {
            // (Not kept: a cabin's owner can change.)
            return building;
        }
        string? shown = location?.DisplayName;
        // The game's own name for the place where it has one (in the player's language), then ours.
        string result =
            !string.IsNullOrWhiteSpace(shown) && shown != location!.Name && shown != location.NameOrUniqueName ? shown
            : Known.TryGetValue(key, out string? known) ? known
            : Spaced(key);
        Names[name] = result;
        return result;
    }

    /// <summary>"The Big Barn": what the carpenter calls a building.</summary>
    private static string NameOfBuilding(StardewValley.Buildings.Building building)
    {
        string? name = building.GetData()?.Name is string token ? StardewValley.TokenizableStrings.TokenParser.ParseText(token) : null;
        return "The " + (string.IsNullOrWhiteSpace(name) ? Spaced(building.buildingType.Value) : name);
    }

    private static bool TryFloor(string name, string prefix, out int floor)
    {
        floor = 0;
        return name.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(name.AsSpan(prefix.Length), out floor);
    }

    /// <summary>"ScienceHouse" to "Science House".</summary>
    private static string Spaced(string name)
    {
        var text = new StringBuilder(name.Length + 4);
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (c == '_')
            {
                text.Append(' ');
                continue;
            }
            if (i > 0 && char.IsUpper(c) && (char.IsLower(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1]) && char.IsLetter(name[i - 1]))) && name[i - 1] != '_')
                text.Append(' ');
            text.Append(c);
        }
        return text.ToString();
    }

    /// <summary>Names already worked out.</summary>
    private static readonly Dictionary<string, string> Names = new();

    /// <summary>Places the game has no name of its own for, and whose name in its files isn't what players call them.</summary>
    private static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SeedShop"] = "Pierre's General Store",
        ["ScienceHouse"] = "Carpenter's Shop",
        ["SebastianRoom"] = "Carpenter's Shop (Sebastian's room)",
        ["AnimalShop"] = "Marnie's Ranch",
        ["ArchaeologyHouse"] = "Museum and Library",
        ["ManorHouse"] = "Mayor's Manor",
        ["JoshHouse"] = "1 River Road (George, Evelyn, Alex)",
        ["HaleyHouse"] = "2 Willow Lane (Emily, Haley)",
        ["SamHouse"] = "1 Willow Lane (Jodi, Kent, Sam, Vincent)",
        ["Trailer"] = "Pam's Trailer",
        ["Trailer_Big"] = "Pam's House",
        ["Hospital"] = "Harvey's Clinic",
        ["HarveyRoom"] = "Harvey's Clinic (upstairs)",
        ["Saloon"] = "The Stardrop Saloon",
        ["FishShop"] = "Willy's Fish Shop",
        ["ElliottHouse"] = "Elliott's Cabin",
        ["LeahHouse"] = "Leah's Cottage",
        ["WizardHouse"] = "Wizard's Tower",
        ["WizardHouseBasement"] = "Wizard's Tower (basement)",
        ["Tent"] = "Linus's Tent",
        ["Sunroom"] = "Pierre's General Store (sunroom)",
        ["SandyHouse"] = "The Oasis",
        ["Club"] = "The Casino",
        ["BathHouse_Entry"] = "The Spa",
        ["BathHouse_MensLocker"] = "The Spa (locker room)",
        ["BathHouse_WomensLocker"] = "The Spa (locker room)",
        ["BathHouse_Pool"] = "The Spa (pool)",
        ["Mine"] = "The Mines (entrance)",
        ["SkullCave"] = "Skull Cavern (entrance)",
        ["Backwoods"] = "Backwoods",
        ["BusStop"] = "Bus Stop",
        ["Woods"] = "Secret Woods",
        ["Forest"] = "Cindersap Forest",
        ["Railroad"] = "Railroad",
        ["AdventureGuild"] = "Adventurer's Guild",
        ["CommunityCenter"] = "Community Center",
        ["JojaMart"] = "JojaMart",
        ["Blacksmith"] = "Blacksmith",
        ["IslandSouth"] = "Ginger Island (south)",
        ["IslandWest"] = "Ginger Island (west)",
        ["IslandNorth"] = "Ginger Island (north)",
        ["IslandEast"] = "Ginger Island (east)",
        ["IslandSouthEast"] = "Ginger Island (south-east)",
        ["IslandFarmHouse"] = "Ginger Island (farmhouse)",
        ["IslandHut"] = "Leo's Hut",
        ["LeoTreeHouse"] = "Leo's Treehouse",
        ["QiNutRoom"] = "Qi's Walnut Room",
        ["Sewer"] = "The Sewers",
        ["BugLand"] = "Mutant Bug Lair",
        ["WitchSwamp"] = "Witch's Swamp",
        ["WitchHut"] = "Witch's Hut",
    };
}
