using System;
using System.Collections.Generic;
using System.Linq;
using Junimotone.Core;
using Junimotone.Items;
using Junimotone.Menu;
using Junimotone.People;
using Junimotone.Walking;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Menus;

namespace Junimotone.Quests;

/// <summary>The part of a round that decides: what it would take of the player's, what's next, and what came of the last thing.</summary>
internal sealed partial class QuestPilot
{
    /// <summary>How many cutscenes and questions a round waits out before it stops.</summary>
    private const int MostInterruptions = 12;

    private const string NoLeave = "you said no to taking it from a chest or buying it";

    /*********
    ** Reading
    *********/
    private static void ReadAll(Run run)
    {
        Reweigh(run);
        run.Phase = Phase.Read;
    }

    /// <summary>Decide what's next, from how everything stands now.</summary>
    private static void Reweigh(Run run)
    {
        run.Phase = Phase.Weigh;
        run.Finder = null;
        run.Looked = 0;
        run.Views.Clear();
        run.Now = null;
        run.View = null;
        run.Opened = false;
        run.Attempts = 0;
    }

    /// <summary>Read the journal and the valley, and after that look at one job a tick. Returns true once all of them have been looked at.</summary>
    private bool LookedAtAll(Run run, Farmer player, bool permits)
    {
        if (run.Finder is null)
        {
            NoteDone(run);
            run.Jobs = QuestBook.Read(player).Where(job => run.Only is null || job.Quest == run.Only).ToList();
            foreach ((string quest, int count) in Counted(run.Jobs))
            {
                if (count > (run.Open.TryGetValue(quest, out var before) ? before.Count : 0))
                    run.Open[quest] = (run.Jobs.First(job => job.Quest == quest).Title, count);
            }
            run.Finder = new Finder(player, pool: run.Grounds) { Patient = true };
            return false;
        }
        if (!run.Finder.ReadOn(GroundScanner.After(ReadingBudget)))
            return false;
        if (run.Looked < run.Jobs.Count)
        {
            QuestJob job = run.Jobs[run.Looked];
            if (run.Left.TryGetValue(job.Key, out string? why))
                run.Views.Add(new Prospect { Job = job, Problem = why, Next = why });
            else
            {
                if (!job.People.All(Whereabouts.Ready))
                    return false;
                Prospect view = QuestBook.Look(job, run.Finder, player, settle: true, permits ? source => MayUse(run, source, job) : null, person => StillUnreached(run, person));
                if (run.Finder.Waiting)
                    return false;   // (Again, once the place it's about has been read.)
                if (view.Ask && run.SaidNo.Contains(job.Key))
                    view.Problem = NoLeave;
                run.Views.Add(view);
            }
            run.Looked++;
            return false;
        }
        return true;
    }

    /// <summary>Note which of the quests that were open aren't any more.</summary>
    private static void NoteDone(Run run)
    {
        if (run.Open.Count == 0)
            return;
        Dictionary<string, int> open = Counted(QuestBook.Read(Game1.player));
        foreach (string quest in run.Open.Keys.ToList())
        {
            (string title, int count) = run.Open[quest];
            int now = open.GetValueOrDefault(quest);
            for (; count > now; count--)
            {
                run.Tally.Done.Add(title);
                Log?.Invoke($"done: {title}");
            }
            if (now == 0)
                run.Open.Remove(quest);
            else
                run.Open[quest] = (title, count);
        }
    }

    /// <summary>How many quests there are of each: the board can ask for the very same thing twice. (A special order is one, however much there is to it.)</summary>
    private static Dictionary<string, int> Counted(IEnumerable<QuestJob> jobs) =>
        jobs.GroupBy(job => job.Quest).ToDictionary(same => same.Key, same => same.Key.StartsWith("quest ", StringComparison.Ordinal) ? same.Count() : 1);

    private static bool MayUse(Run run, Source source, QuestJob job) => source.Kind switch
    {
        SourceKind.Shop => run.Permit.Shops.TryGetValue(source.Key, out var leave) && leave.Count > 0 && leave.Price == source.Price,
        SourceKind.Chest => source.Chest!.GetItemsForPlayer().Any(item => item is not null && job.Want!.Counts(item) && run.Permit.Of(item) > 0),
        _ => true,
    };

    /// <summary>Whether someone who couldn't be got next to is still where they were then.</summary>
    private static bool StillUnreached(Run run, string person)
    {
        if (!run.Unreached.TryGetValue(person, out (string Place, Point At) then))
            return false;
        Spot now = Whereabouts.Locate(person, 0);
        if (now.Place is not null && now.Place.NameOrUniqueName == then.Place && (now.Tile is not Point at || FieldPlan.Steps(at.X, at.Y, then.At.X, then.At.Y) <= 1))
            return true;
        run.Unreached.Remove(person);
        return false;
    }

    /*********
    ** The question
    *********/
    /// <summary>At the start: what all of it would take of the player's, and a question about that if it's anything.</summary>
    private void PlanAll(Run run, Farmer player)
    {
        if (!LookedAtAll(run, player, permits: false))
            return;
        if (!AskFor(run, player, null))
            Reweigh(run);
    }

    /// <summary>
    /// Work out what would come out of chests and what would be bought, and put up the question about it.
    /// What's in the backpack, and what's in a chest, is only counted for one quest each.
    /// </summary>
    /// <param name="about">The one job it's about, or null for all.</param>
    /// <returns>False if there's nothing to ask.</returns>
    private bool AskFor(Run run, Farmer player, string? about)
    {
        var lines = new List<AskLine>();
        var aside = new SetAside();
        foreach (Prospect view in run.Views.OrderBy(view => view.Kind).ThenBy(view => view.Distance))
        {
            if (view.Job.Want is not Want want || want.NoItem || want.CaughtOnly || (about is not null && view.Job.Key != about))
                continue;
            int missing = want.StillToCome is not null ? want.Missing(player) : FromPack(want, player, aside);
            if (missing > 0 && view.Usable && Plan(view, want, missing, player, aside, lines) is { } shortOf)
                run.Short[view.Job.Key] = shortOf;
        }
        if (lines.Count == 0)
            return false;
        run.Question = new QuestAskMenu(lines, player.Money, first: !run.Asked);
        run.AskAbout = about;
        run.Asked = true;
        run.Phase = Phase.Ask;
        run.Tally.Questions++;
        run.Tally.Asked.AddRange(lines.Select(line => $"{line.Name}, {line.Where} ({line.For})"));
        Log?.Invoke($"asks: {string.Join("; ", lines.Select(line => $"{line.Name}, {line.Where} ({line.For})"))}");
        Game1.activeClickableMenu = run.Question;
        Game1.playSound("bigSelect");
        return true;
    }

    /// <summary>Set aside what the backpack has of it. Returns how many are still missing.</summary>
    private static int FromPack(Want want, Farmer player, SetAside aside)
    {
        int left = want.Need;
        IEnumerable<Item> counted = player.Items.Where(item => item is not null && want.Counts(item));
        if (want.OneStack)
        {
            // (It has to be one kind: the one there's enough of, or else the most of.)
            counted = counted.GroupBy(item => (item.QualifiedItemId, item.Quality)).Select(kind => kind.ToList())
                .OrderByDescending(kind => Math.Min(want.Need, kind.Sum(item => aside.Left(item, item.Stack)))).ThenBy(kind => kind[0].sellToStorePrice()).FirstOrDefault() ?? new List<Item>();
        }
        foreach (Item item in counted.ToList())
            left -= aside.Take(item, item.Stack, left);
        return left;
    }

    /// <summary>
    /// The lines of the question for one job. All of it or nothing, where only all of it is any use: three of the
    /// five someone asked for would sit in the backpack, and nothing at all is bought that doesn't finish something.
    /// </summary>
    /// <returns>Why it can't be brought together, or null if it can.</returns>
    private static string? Plan(Prospect view, Want want, int missing, Farmer player, SetAside aside, List<AskLine> lines)
    {
        List<Source> sources = view.Sources;
        var offers = sources.Select(source => source.Offer with
        {
            Count = source.Chest is not null ? want.CountIn(source.Chest.GetItemsForPlayer(), item => aside.Left(item, item.Stack))
                : source.Pickups.Count > 0 ? source.Pickups.Sum(pickup => aside.Left(pickup.Thing, pickup.Count)) : source.Count,
        }).ToList();
        int money = aside.MoneyLeft(player.Money);
        List<SourceStop> stops = SourcePlan.Plan(missing, offers, money).ToList();
        int together = stops.Sum(stop => stop.Count);
        string? problem = null;
        if (together < missing)
        {
            Source? shop = sources.Find(source => source.Kind == SourceKind.Shop);
            problem = shop is not null && (long)shop.Price * missing > money ? $"{missing} at {shop.Price}g each is more than the {money}g there is for it" : $"only {together} of {missing} can be had right now";
            stops.RemoveAll(stop => want.To == HandOver.Person || sources[stop.Index].Kind == SourceKind.Shop);
        }
        foreach (SourceStop stop in stops)
        {
            Source source = sources[stop.Index];
            int left = stop.Count;
            if (source.Chest is not null)
            {
                IList<Item> inside = source.Chest.GetItemsForPlayer();
                while (left > 0 && ErrandPilot.WhichToTake(want, inside, player, left, item => aside.Left(item, item.Stack)) is (string id, int quality, _))
                {
                    int got = 0;
                    Item? one = null;
                    foreach (Item? item in inside)
                    {
                        if (item is null || item.QualifiedItemId != id || item.Quality != quality || !want.Counts(item))
                            continue;
                        one ??= item;
                        got += aside.Take(item, item.Stack, left - got);
                    }
                    if (got == 0)
                        break;
                    left -= got;
                    lines.Add(new AskLine
                    {
                        Job = view.Job.Key, For = view.Job.Title, Icon = one!.getOne(), Count = got, Item = id,
                        Name = got > 1 ? $"{got} {one.DisplayName}" : one.DisplayName,
                        Where = $"from {ChestName(source)}, {Finder.NameOf(source.Place)}",
                    });
                }
            }
            else if (source.Kind == SourceKind.Shop)
            {
                aside.Pay((long)stop.Count * source.Price);
                Item? ware = WantList.Sample(source.Ware);
                string name = ware?.DisplayName ?? want.Title;
                lines.Add(new AskLine
                {
                    Job = view.Job.Key, For = view.Job.Title, Icon = ware ?? want.Icon, Count = stop.Count, Price = source.Price, Source = source.Key,
                    Name = stop.Count > 1 ? $"{stop.Count} {name}" : name,
                    Where = $"bought at {source.Counter!.Name}",
                });
            }
            else
            {
                foreach (Pickup pickup in source.Pickups)
                    left -= aside.Take(pickup.Thing, pickup.Count, left);
            }
        }
        return problem;
    }

    private static string ChestName(Source source) => source.Grabber is not null ? "an auto-grabber" : source.Chest!.fridge.Value ? "the fridge" : "a chest";

    private void HearAnswer(Run run, Farmer player, IClickableMenu? menu)
    {
        QuestAskMenu ask = run.Question!;
        run.HeldAt = Game1.ticks;
        if (ReferenceEquals(menu, ask) && ask.Answer == FetchAnswer.None)
            return;
        // (It closes a moment after it's answered. Something else in its place: that's the player's doing.)
        if (menu is not null)
        {
            if (!ReferenceEquals(menu, ask))
                Finish(run, "Quests stopped", QuestEnd.ByPlayer);
            return;
        }
        Log?.Invoke($"answer: {ask.Answer}");
        run.Question = null;
        run.Tally.Asked.Add($"-> {ask.Answer}");
        if (ask.Answer is FetchAnswer.Cancel or FetchAnswer.None)
        {
            Finish(run, "Quests stopped", QuestEnd.ByPlayer);
            return;
        }
        foreach (AskLine line in ask.Lines)
        {
            if (ask.Answer != FetchAnswer.Take || !line.Ticked)
                run.SaidNo.Add(line.Job);
            else if (line.Price > 0)
                run.Permit.AllowBuying(line.Source, line.Count, line.Price);
            else
                run.Permit.Allow(line.Item, line.Count);
        }
        run.Input.PlayerSteering = false;
        Reweigh(run);
    }

    /*********
    ** What's next
    *********/
    private void Weigh(Run run, Farmer player)
    {
        if (!LookedAtAll(run, player, permits: true))
            return;
        int next = QuestRound.Next(run.Views.ConvertAll(view => view.Choice));
        if (next < 0)
        {
            AllDone(run, player);
            return;
        }
        Prospect view = run.Views[next];
        if (view.Ask)
        {
            // (Not on the list that was asked about: a chest or a shop that has turned out to be needed after all.)
            if (!AskFor(run, player, view.Job.Key))
                Leave(run, view.Job, run.Short.GetValueOrDefault(view.Job.Key) ?? view.Next);
            return;
        }
        if (run.Unsaid)
        {
            run.Unsaid = false;
            Say($"Doing your quests. Esc{(Key() is { Length: > 0 } key ? $" or {key}" : "")} stops it");
        }
        Begin(run, view, player);
    }

    /// <summary>Nothing more can be done now: collect what there is to collect, and stop.</summary>
    private void AllDone(Run run, Farmer player)
    {
        run.Tally.Left.Clear();
        foreach (Prospect view in run.Views)
        {
            if (!view.Waits && !run.Tally.Left.Contains((view.Job.Title, view.Problem)))
                run.Tally.Left.Add((view.Job.Title, view.Problem));
            if (!view.Waits)
                run.Left[view.Job.Key] = view.Problem;
        }
        if (QuestBook.Finished(player).Count > 0 && !run.Collecting)
        {
            run.Collecting = true;
            OpenJournal(run);
        }
        else
            Finish(run, "", QuestEnd.Done);
    }

    /// <summary>Nothing more is to be tried about a job on this round.</summary>
    private static void Leave(Run run, QuestJob job, string why)
    {
        run.Left[job.Key] = why;
        Log?.Invoke($"leaving {job.Title}: {why}");
        Reweigh(run);
    }

    /// <summary>It came to nothing this time. After a few times it's left.</summary>
    private static void InVain(Run run, QuestJob job, string why)
    {
        int times = run.Vain[job.Key] = run.Vain.GetValueOrDefault(job.Key) + 1;
        Log?.Invoke($"in vain ({times}) {job.Title}: {why}");
        if (times >= Tries)
            Leave(run, job, why);
        else
            Reweigh(run);
    }

    private void Begin(Run run, Prospect view, Farmer player)
    {
        QuestJob job = view.Job;
        run.Now = job;
        run.View = view;
        run.Attempts = 0;
        run.Opened = false;
        run.TogoBefore = job.Togo(player);
        run.Tally.Steps.Add($"{job.Title}: {view.Next}");
        Log?.Invoke($"next: {job.Title}: {view.Kind}, {view.Next} ({view.Distance:0} tiles)");
        LetGoOfKeys(run);
        PlaceGraph ways = run.Finder!.Graph;
        run.Finder = null;
        switch (view.Kind)
        {
            case JobKind.Greet:
                Approach(run, view.Person!, ways);
                return;

            case JobKind.Visit:
                Visit visit = job.Visit!;
                GameLocation place = Game1.getLocationFromName(visit.Place);
                if (visit.Press is null && Game1.currentLocation.NameOrUniqueName == place.NameOrUniqueName)
                    Leave(run, job, $"go out of {Finder.NameOf(place)} and in again for it");
                else if (visit.Press is Point press ? WalkPilot.Instance!.StartTo(place, press, onTile: false, straight: true, ways, pool: run.Grounds) : WalkPilot.Instance!.StartFor(place, ways, run.Grounds))
                    run.Phase = Phase.Walk;
                else
                    InVain(run, job, "couldn't set off");
                return;

            default:
                if (ErrandPilot.Instance!.StartFor(job.Want!, run.Permit, grounds: run.Grounds))
                    run.Phase = Phase.Errand;
                else
                    InVain(run, job, "couldn't set off");
                return;
        }
    }

    /// <summary>Walk up to someone.</summary>
    private void Approach(Run run, string person, PlaceGraph ways)
    {
        LetGoOfKeys(run);
        if (WalkPilot.Instance!.StartToVillager(person, QuestBook.NameOf(person), ways, out string problem))
            run.Phase = Phase.Walk;
        else
            InVain(run, run.Now!, $"{QuestBook.NameOf(person)}: {(problem.Length > 0 ? problem : "couldn't set off")}");
    }

    /*********
    ** What came of it
    *********/
    private void ErrandOver(Run run, Farmer player)
    {
        ErrandPilot.Tally errand = ErrandPilot.Instance!.Report;
        QuestJob job = run.Now!;
        Want want = job.Want!;
        TakeBack(run, player);
        run.RowsTurned += ErrandPilot.Instance.LeaveRows();
        if (errand.SlowestMs > run.Tally.SlowestMs)
            (run.Tally.SlowestMs, run.Tally.SlowestAt) = (errand.SlowestMs, $"an errand for {job.Title}");
        Log?.Invoke($"errand over: {errand.How}, {errand.Ended}");
        switch (errand.How)
        {
            case ErrandPilot.ErrandEnd.ByPlayer:
                Finish(run, "Quests stopped", QuestEnd.ByPlayer);
                break;

            case ErrandPilot.ErrandEnd.Interrupted:
                Interrupted(run, errand.Ended.Replace("Errand stopped", "Quests stopped"));
                break;

            case ErrandPilot.ErrandEnd.NeedsLeave:
                if (run.SaidNo.Contains(job.Key))
                    Leave(run, job, NoLeave);
                else
                    Reweigh(run);   // (That finds the same, and asks.)
                break;

            case ErrandPilot.ErrandEnd.Short:
                Leave(run, job, errand.Ended);
                break;

            case ErrandPilot.ErrandEnd.NotDelivered:
                if (want.Person is string person && want.To == HandOver.Person)
                    CouldntReach(run, person);
                else
                    Leave(run, job, errand.Ended);
                break;

            default:
                run.Attempts = 0;
                run.NextClick = 0;
                run.Since = Game1.ticks;
                if (!want.HandsIn || !job.Stands() || want.Missing(player) > 0)
                    Advance(run, player);
                else
                    run.Phase = want.To == HandOver.Person ? Phase.Give : Phase.Box;
                break;
        }
    }

    private void WalkOver(Run run, Farmer player)
    {
        WalkPilot.Tally walk = WalkPilot.Instance!.Report;
        QuestJob job = run.Now!;
        TakeBack(run, player);
        Log?.Invoke($"walk over: {walk.How}, {walk.Ended}");
        run.Since = Game1.ticks;
        switch (walk.How)
        {
            case WalkPilot.WalkEnd.ByPlayer:
                Finish(run, "Quests stopped", QuestEnd.ByPlayer);
                break;

            case WalkPilot.WalkEnd.Interrupted:
                Interrupted(run, walk.Ended.Replace("Walking stopped", "Quests stopped"));
                break;

            case WalkPilot.WalkEnd.NoWay:
                string why = walk.Why.Length > 0 ? walk.Why : walk.Shut;
                if (run.View?.Person is string person)
                    CouldntReach(run, person);
                else
                    Leave(run, job, why.Length > 0 ? why : "there's no way there");
                break;

            default:
                run.NextClick = 0;
                run.Phase = run.View?.Person is not null ? Phase.Give : job.Visit?.Press is not null ? Phase.Press : Phase.Notice;
                break;
        }
    }

    /// <summary>
    /// Something else came up on the way. A cutscene is waited out, and a question left to the player, and then it
    /// goes on; anything else (a wound, a menu) ends the round.
    /// </summary>
    private void Interrupted(Run run, string message)
    {
        if ((Game1.eventUp || Game1.activeClickableMenu is DialogueBox) && ++run.Interruptions <= MostInterruptions)
            Reweigh(run);
        else
            Finish(run, message.Length > 0 ? message : "Quests stopped", QuestEnd.Interrupted);
    }

    /// <summary>Someone who can't be got next to where they are: something else first, and they get another try once they've moved.</summary>
    private static void CouldntReach(Run run, string person)
    {
        People.Spot spot = People.Whereabouts.Locate(person, 0);
        if (spot.Place is { } place)
            run.Unreached[person] = (place.NameOrUniqueName, spot.Tile ?? Point.Zero);
        // (What the game said about a door on the way, if one stayed shut.)
        string name = QuestBook.NameOf(person), shut = WalkPilot.Instance!.Report is { Reached: false, Shut: { Length: > 0 } said } ? said : "";
        InVain(run, run.Now!, shut.Length > 0 ? $"{name}: {shut}" : QuestBook.OutOfReach(person, name));
    }

    /// <summary>A step is over: whether it got anywhere, and on to the next.</summary>
    private static void Advance(Run run, Farmer player)
    {
        QuestJob job = run.Now!;
        if (!job.Stands() || job.Togo(player) < run.TogoBefore || (job.Want is Want want && want.Missing(player) == 0 && !want.HandsIn))
        {
            run.Vain.Remove(job.Key);
            Reweigh(run);
        }
        else
            InVain(run, job, "it came to nothing");
    }
}
