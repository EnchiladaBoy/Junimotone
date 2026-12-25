using System;
using System.Collections.Generic;
using System.Linq;
using Junimotone.Core;
using Junimotone.Items;
using Junimotone.People;
using Junimotone.Walking;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Quests;
using StardewValley.SpecialOrders;
using StardewValley.SpecialOrders.Objectives;

namespace Junimotone.Quests;

/// <summary>Somewhere to be for a quest: a place to walk into, or something in it to press.</summary>
/// <param name="Place">The place, by the game's name for it.</param>
/// <param name="Press">What to press there, or null if being there is all.</param>
/// <param name="From">When it counts, on the game's clock, or 0.</param>
/// <param name="Until">Until when, or 0.</param>
internal sealed record Visit(string Place, Point? Press = null, int From = 0, int Until = 0);

/// <summary>One thing a quest or an order still asks for. (An order can ask for several.)</summary>
internal sealed class QuestJob
{
    /// <summary>The same from one look to the next: this thing, and the quest it's for.</summary>
    public string Key = "", Quest = "";

    /// <summary>What the journal calls it, and what the journal says is to be done.</summary>
    public string Title = "", Goal = "";

    /// <summary>How many days it has left, or -1 if it can wait.</summary>
    public int DaysLeft = -1;
    public bool Order;

    /// <summary>Something to get or to kill, and whoever it's for.</summary>
    public Want? Want;

    /// <summary>Somewhere to go, once there's nothing (more) to get.</summary>
    public Visit? Visit;

    /// <summary>People who are still to be said hello to, by the game's names for them.</summary>
    public Func<IReadOnlyList<string>>? Greet;

    /// <summary>Whether the game still has it open.</summary>
    public Func<bool> Stands = () => true;

    /// <summary>Nothing here knows how to do it: it's the player's.</summary>
    public bool Yours => Want is null && Visit is null && Greet is null;

    /// <summary>Everyone it has to do with.</summary>
    public IReadOnlyList<string> People => Greet?.Invoke() ?? (Want?.Person is string person ? new[] { person } : Array.Empty<string>());

    /// <summary>How far along it is, to tell whether doing something about it has got anywhere.</summary>
    public int Togo(Farmer player) => (Want?.Missing(player) ?? 0) + (Greet?.Invoke().Count ?? 0);
}

/// <summary>How things stand with a job right now: what's next for it, how far off that is, and what's in the way.</summary>
internal sealed class Prospect
{
    public QuestJob Job = null!;
    public JobKind Kind;
    public float Distance = float.PositiveInfinity;

    /// <summary>Why nothing can be done about it now, or empty.</summary>
    public string Problem = "";

    /// <summary>What's next, for the list.</summary>
    public string Next = "";

    /// <summary>For something to get: where from, best first.</summary>
    public List<Source> Sources = new();

    /// <summary>For someone to be given it, or to say hello to: who.</summary>
    public string? Person;

    /// <summary>It's all done but for the game to count it (tonight, when the bin is emptied).</summary>
    public bool Waits;

    /// <summary>It can only be had from a chest or a shop there's no leave to use yet.</summary>
    public bool Ask;

    public bool Usable => Problem.Length == 0 && !Waits && float.IsFinite(Distance);

    public Core.Job Choice => new(Kind, Distance, Job.DaysLeft, Usable);
}

/// <summary>Reads the journal: every quest and special order the player has open, as things to do.</summary>
internal static class QuestBook
{
    /// <summary>The Crafts Room's note in the Community Center: the one that's there from the start.</summary>
    private static readonly Point FirstNote = new(14, 23);

    /// <summary>Everything that's still to be done, in the journal's order.</summary>
    public static List<QuestJob> Read(Farmer player)
    {
        var jobs = new List<QuestJob>();
        for (int i = player.team.specialOrders.Count - 1; i >= 0; i--)
        {
            SpecialOrder order = player.team.specialOrders[i];
            if (order is null || order.IsHidden() || order.questState.Value != SpecialOrderStatus.InProgress)
                continue;
            Try(() => AddOrder(jobs, order));
        }
        for (int i = player.questLog.Count - 1; i >= 0; i--)
        {
            Quest quest = player.questLog[i];
            if (quest is null || quest.completed.Value || quest.destroy.Value || quest.IsHidden())
                continue;
            Try(() => jobs.Add(OfQuest(quest, player)));
        }
        // (Two of the same: the board can ask for the same thing twice.)
        for (int i = 1; i < jobs.Count; i++)
        {
            for (int same = 2; jobs.FindIndex(job => job.Key == jobs[i].Key) < i; same++)
                jobs[i].Key = $"{jobs[i].Quest} #{same}";
        }
        return jobs;

        // One quest that can't be read isn't a reason to show none.
        static void Try(Action read)
        {
            try
            {
                read();
            }
            catch (Exception)
            {
                // (Another mod's, most likely.)
            }
        }
    }

    /// <summary>The quests and orders that are finished and still have something to collect in the journal.</summary>
    public static List<IQuest> Finished(Farmer player) => Listed(player).Where(Waiting).ToList();

    /// <summary>Whether something is to be collected for it: money, or the page only has to be looked at for it to go.</summary>
    public static bool Waiting(IQuest quest) => quest.HasMoneyReward() || (quest is Quest { completed.Value: true, destroy.Value: false } done && done.HasReward());

    /// <summary>What the journal lists, in its own order: orders first, and the newest of each at the top.</summary>
    public static List<IQuest> Listed(Farmer player)
    {
        var all = new List<IQuest>();
        for (int i = player.team.specialOrders.Count - 1; i >= 0; i--)
        {
            if (player.team.specialOrders[i] is { } order && !order.IsHidden())
                all.Add(order);
        }
        for (int i = player.questLog.Count - 1; i >= 0; i--)
        {
            if (player.questLog[i] is { destroy.Value: false } quest && !quest.IsHidden())
                all.Add(quest);
        }
        return all;
    }

    /*********
    ** Quests
    *********/
    private static QuestJob OfQuest(Quest quest, Farmer player)
    {
        string id = quest.id.Value ?? "";
        var job = new QuestJob
        {
            Quest = $"quest {id} {quest.GetType().Name} {quest.questTitle}",
            Title = WantList.Line(quest.questTitle),
            DaysLeft = quest.IsTimedQuest() ? Math.Max(0, quest.GetDaysLeft()) : -1,
            Stands = () => !quest.completed.Value && !quest.destroy.Value && player.questLog.Contains(quest),
        };
        job.Goal = Goal(quest);
        job.Key = job.Quest;
        switch (quest)
        {
            case SocializeQuest greet:
                job.Greet = () => greet.whoToGreet.ToList();
                return job;

            case GoSomewhereQuest go when Game1.getLocationFromName(go.whereToGo.Value) is not null:
                job.Visit = new Visit(go.whereToGo.Value);
                return job;

            case CraftingQuest:
                return job;
        }
        job.Want = WantList.OfQuest(quest, player);
        if (job.Want is null)
            Story(job, id);
        else
            job.Key = job.Quest = $"{job.Quest} {job.Want.Ids.FirstOrDefault()} {job.Want.Title} {job.Want.Person}";
        return job;
    }

    /// <summary>The quests of the story that are only a sentence in the journal: what they come down to.</summary>
    private static void Story(QuestJob job, string id)
    {
        switch (id)
        {
            // To The Beach: Willy's there until five. (The scene there is what ends it.)
            case "13":
                job.Visit = new Visit("Beach", Until: 1700);
                break;

            // Explore The Mine, Deeper In The Mine, To The Bottom?
            case "14":
            case "17":
            case "18":
                int floor = id == "14" ? 5 : id == "17" ? 40 : 120;
                job.Want = new Want
                {
                    Title = $"Floor {floor} of the mines",
                    By = AskedBy.Quest,
                    For = job.Title,
                    Key = job.Quest,
                    JustDown = true,
                    Hunting = new MineGood(floor, floor, Array.Empty<string>(), AnyRock: false, Hunt: false, ""),
                    StillToCome = () => job.Stands() ? 1 : 0,
                    Stands = job.Stands,
                };
                break;

            // Marnie's Request: into her shop with a cave carrot, while she's there.
            case "21":
                Bring("(O)78", new Visit("AnimalShop", From: 900, Until: 1700));
                break;

            // Fish Casserole: into Jodi's house with a largemouth bass, in the evening.
            case "22":
                Bring("(O)136", new Visit("SamHouse", From: 1800, Until: 1950));
                break;

            // "Rat Problem": the note on the Crafts Room's floor.
            case "26":
                if (Game1.getLocationFromName("CommunityCenter") is CommunityCenter center && center.shouldNoteAppearInArea(CommunityCenter.AREA_CraftsRoom))
                    job.Visit = new Visit("CommunityCenter", FirstNote);
                break;
        }

        void Bring(string item, Visit visit)
        {
            if (WantList.OfItem(item, 1) is not Want want)
                return;
            want.By = AskedBy.Quest;
            want.For = job.Title;
            want.Key = job.Quest;
            want.Stands = job.Stands;
            job.Want = want;
            job.Visit = visit;
        }
    }

    private static string Goal(Quest quest)
    {
        try
        {
            return WantList.Line(quest.currentObjective);
        }
        catch (Exception)
        {
            return "";
        }
    }

    /*********
    ** Special orders
    *********/
    private static void AddOrder(List<QuestJob> jobs, SpecialOrder order)
    {
        string quest = $"order {order.questKey.Value}", title = WantList.Line(order.GetName());
        List<string> goals = order.GetObjectiveDescriptions();
        int had = jobs.Count;
        for (int i = 0; i < order.objectives.Count; i++)
        {
            OrderObjective objective = order.objectives[i];
            if (objective.IsComplete())
                continue;
            Want? want = WantList.OfOrder(order, objective);
            // (Handing it in comes after finding it: until then there's nothing to say about that half.)
            if (want is null && objective is DonateObjective or ShipObjective && WantList.StillCollecting(order))
                continue;
            bool tonight = want is null && objective is ShipObjective { useShipmentValue.Value: false };
            jobs.Add(new QuestJob
            {
                Key = $"{quest} {i}",
                Quest = quest,
                Title = title,
                Goal = tonight ? "In the shipping bin: it counts tonight" : i < goals.Count ? WantList.Line(goals[i]) : "",
                DaysLeft = Math.Max(0, order.GetDaysLeft()),
                Order = true,
                Want = tonight ? new Want { StillToCome = () => 0, Stands = () => false } : want,
                Stands = () => order.questState.Value == SpecialOrderStatus.InProgress && !objective.IsComplete(),
            });
        }
        if (jobs.Count == had)
        {
            // (Every part is done, and the game hasn't closed it yet.)
            jobs.Add(new QuestJob { Key = quest, Quest = quest, Title = title, Goal = goals.Count > 0 ? WantList.Line(goals[0]) : "", Order = true, Want = new Want { StillToCome = () => 0, Stands = () => false } });
        }
    }

    /*********
    ** How things stand
    *********/
    /// <summary>What's next for a job, from where the farmer is now.</summary>
    /// <param name="settle">Look closely: whether what's wanted, and who it's for, can really be walked up to.</param>
    /// <param name="may">Whether a source may be used without asking the player first, or null if that doesn't matter.</param>
    /// <param name="skip">People who couldn't be got to a moment ago.</param>
    public static Prospect Look(QuestJob job, Finder finder, Farmer player, bool settle = false, Func<Source, bool>? may = null, Func<string, bool>? skip = null)
    {
        var view = new Prospect { Job = job };
        if (job.Yours)
        {
            view.Problem = "this one is yours to do";
            view.Next = job.Goal;
        }
        else if (job.Greet is not null)
            Greeting(view, finder, settle, skip);
        else if (job.Want is Want want && !Finished(want, player))
            Getting(view, want, finder, player, settle, may);
        else if (job.Visit is Visit visit)
            Visiting(view, visit, finder, player);
        else if (job.Want is { HandsIn: true } ready)
            Handing(view, ready, finder, settle, skip);
        else
        {
            view.Waits = true;
            view.Next = job.Goal;
        }
        return view;
    }

    /// <summary>Whether everything is there. (An order that's only waiting for the night has nothing left to get.)</summary>
    private static bool Finished(Want want, Farmer player) => want.Missing(player) == 0;

    private static void Getting(Prospect view, Want want, Finder finder, Farmer player, bool settle, Func<Source, bool>? may)
    {
        int missing = want.Missing(player);
        string count = want.JustDown ? "" : want.StillToCome is not null ? $"{missing} to go  ·  " : want.Need > 1 ? $"{Math.Min(want.Held(player), want.Need)}/{want.Need}  ·  " : "";
        // (Nobody to bring it to today: then there's no hurry to spend money on it, or a day in the mines.)
        if (want.To == HandOver.Person && Whereabouts.Locate(want.Person, 0) is { Problem.Length: > 0 } gone)
        {
            view.Problem = $"{NameOf(want.Person)}: {gone.Problem}";
            view.Next = view.Problem;
            return;
        }
        view.Sources = finder.For(want, settle);
        List<SourceStop> plan = Plan(view.Sources.Where(source => may is null || may(source)).ToList(), out List<Source> from);
        if (plan.Count == 0 && may is not null)
        {
            plan = Plan(view.Sources, out from);
            view.Ask = plan.Count > 0;
        }
        if (plan.Count > 0)
        {
            Source first = from[plan[0].Index];
            view.Kind = KindOf(first.Kind);
            view.Distance = first.Distance;
            view.Next = count + first.Label;
            return;
        }
        string hint = want.NoItem ? "" : Hints.For(want);
        view.Problem = want.Prey is not null && view.Sources.Count == 0 ? $"{want.Title}: there's no going after those"
            : view.Sources.Count > 0 && view.Sources[0].Problem.Length > 0 ? $"{view.Sources[0].Label}: {view.Sources[0].Problem}"
            : hint.Length > 0 ? hint : $"{want.Title}: none to be had right now";
        view.Next = count + view.Problem;

        List<SourceStop> Plan(List<Source> sources, out List<Source> used)
        {
            used = sources;
            return SourcePlan.Plan(missing, sources.Select(source => source.Offer).ToList(), player.Money);
        }
    }

    public static JobKind KindOf(SourceKind kind) => kind switch
    {
        SourceKind.Shop => JobKind.Shop,
        SourceKind.Fish => JobKind.Fish,
        SourceKind.Mine => JobKind.Mine,
        _ => JobKind.Fetch,
    };

    /// <summary>It's all there: whoever it's for, or the box it goes in.</summary>
    private static void Handing(Prospect view, Want want, Finder finder, bool settle, Func<string, bool>? skip)
    {
        view.Kind = JobKind.HandIn;
        if (want.To == HandOver.Person)
        {
            string name = NameOf(want.Person), place = "";
            view.Person = want.Person;
            view.Problem = skip?.Invoke(want.Person!) == true ? $"{name} couldn't be got to" : ToPerson(want.Person!, finder, settle, out view.Distance, out place);
            view.Next = view.Problem.Length > 0 ? view.Problem : $"{(want.OneStack ? $"Give it to {name}" : $"Tell {name}")}{(place.Length > 0 ? $", {place}" : "")}";
            return;
        }
        if (Game1.getLocationFromName(want.Place) is not { } where)
        {
            view.Problem = view.Next = $"there's no way to {want.Box}";
            return;
        }
        view.Distance = finder.Distance(where, want.Tile);
        view.Problem = float.IsFinite(view.Distance) ? finder.WhyShut(where, out _, out _) : "there's no way there on foot";
        view.Next = view.Problem.Length > 0 ? $"{Capital(want.Box)}, {Finder.NameOf(where)}: {view.Problem}" : $"Into {want.Box}, {Finder.NameOf(where)}";
    }

    private static void Visiting(Prospect view, Visit visit, Finder finder, Farmer player)
    {
        view.Kind = JobKind.Visit;
        if (Game1.getLocationFromName(visit.Place) is not { } place)
        {
            view.Problem = view.Next = "there's no way there";
            return;
        }
        view.Distance = visit.Press is Point press ? finder.Distance(place, press) : finder.Arrival(place);
        int then = float.IsFinite(view.Distance) ? OpeningHours.After(Game1.timeOfDay, view.Distance) : Game1.timeOfDay;
        view.Problem = !float.IsFinite(view.Distance) ? "there's no way there on foot"
            : visit.From > 0 && then < visit.From ? $"not until {OpeningHours.Clock(visit.From)}"
            : visit.Until > 0 && then >= visit.Until ? $"only until {OpeningHours.Clock(visit.Until)}"
            : finder.WhyShut(place, out _, out _);
        view.Next = view.Problem.Length > 0 ? $"{Capital(Finder.NameOf(place))}: {view.Problem}" : $"Go to {Finder.NameOf(place)}";
    }

    private static void Greeting(Prospect view, Finder finder, bool settle, Func<string, bool>? skip)
    {
        view.Kind = JobKind.Greet;
        IReadOnlyList<string> left = view.Job.Greet!();
        // The nearest first, and of those only as many looked at closely as it takes to find one who can be got to.
        var near = new List<(string Name, float Distance)>();
        foreach (string name in left)
        {
            if (skip?.Invoke(name) != true && ToPerson(name, finder, settle: false, out float distance, out _).Length == 0)
                near.Add((name, distance));
        }
        foreach ((string name, float distance) in near.OrderBy(person => person.Distance))
        {
            if (settle && ToPerson(name, finder, settle: true, out _, out _).Length > 0)
                continue;
            view.Person = name;
            view.Distance = distance;
            break;
        }
        string togo = $"{left.Count} {(left.Count == 1 ? "person" : "people")} still to meet";
        if (view.Person is not null)
            view.Next = $"{togo}  ·  {NameOf(view.Person)} is the nearest";
        else
        {
            view.Problem = $"{togo}, and nobody who can be got to right now: {string.Join(", ", left.Take(3).Select(NameOf))}{(left.Count > 3 ? $" and {left.Count - 3} more" : "")}";
            view.Next = view.Problem;
        }
    }

    /// <summary>Why someone can't be gone up to and spoken to now, or empty.</summary>
    private static string ToPerson(string person, Finder finder, bool settle, out float distance, out string where)
    {
        distance = float.PositiveInfinity;
        where = "";
        string name = NameOf(person);
        Spot spot = Whereabouts.Locate(person, 0);
        if (spot.Problem.Length > 0 || spot.Place is not { } place)
            return $"{name}: {(spot.Problem.Length > 0 ? spot.Problem : "nobody knows where they are")}";
        where = Finder.NameOf(place);
        distance = spot.Tile is Point tile ? finder.Distance(place, tile) : finder.Arrival(place);
        if (!float.IsFinite(distance))
            return $"{name} is at {where}, and there's no way there on foot";
        if (spot.Who is NPC { isSleeping.Value: true })
            return $"{name} is asleep";
        if (finder.WhyShut(place, out _, out _) is { Length: > 0 } shut)
            return $"{name} is at {where}: {shut}";
        // (Someone on their way somewhere can be met; someone standing behind a counter can't be.)
        if (settle && spot is { Tile: Point at, Who: NPC { controller: null } } && !finder.CanStandBy(place, at))
            return OutOfReach(person, name);
        return "";
    }

    /// <summary>The game only lets things be handed over from the next tile: not across a counter.</summary>
    public static string OutOfReach(string person, string name) =>
        $"{name} can't be got next to where they are{(Whereabouts.StayAt(person, Game1.timeOfDay) is { Until: > 0 and < 2600 } stay ? $", until {OpeningHours.Clock(stay.Until)}" : " now")}";

    public static string NameOf(string? person) => person is null ? "" : Game1.getCharacterFromName(person)?.displayName ?? person;

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text.Substring(1);
}
