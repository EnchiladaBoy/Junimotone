using System;
using Junimotone.Combat;
using Junimotone.Core;
using Junimotone.Mining;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Characters;
using StardewValley.Locations;
using StardewValley.TerrainFeatures;
using StardewValley.Tools;
using SObject = StardewValley.Object;

namespace Junimotone.Farming;

/// <summary>
/// The part of the farm chores that collects what the farm has made: finished machines, fruit, forage,
/// truffles and eggs, and what's buried; and that looks after the animals of the place it's in. Only on
/// the player's own ground. Everything is the action button on the thing, or the hoe, milk pail or shears
/// swung at it.
/// </summary>
internal sealed partial class FarmPilot
{
    /// <summary>From this time animals want to sleep, and one that's touched only says so.</summary>
    private const int BedTime = 1900;

    /// <summary>How long it goes after one animal before leaving it (ticks).</summary>
    private const int ChaseTicks = 1200;

    /// <summary>Whether a place is the player's own: the farm, what's built on it, the greenhouse, the farm's cave, the island farm.</summary>
    private static bool IsOwnGround(GameLocation place) =>
        place.IsFarm || place.IsGreenhouse || place is FarmHouse or FarmCave or Cellar or IslandWest or IslandFarmHouse || place.ParentBuilding is not null;

    /// <summary>What to look for here.</summary>
    private static FindKind Wanted(Run run, FarmingSettings settings, GameLocation place)
    {
        if (run.ClearOnly is not null || !IsOwnGround(place))
            return FindKind.None;
        FindKind wanted = FindKind.None;
        if (settings.Gather)
            wanted |= FindKind.Lying | FindKind.Buried;
        if (settings.Machines)
            wanted |= FindKind.Machine;
        if (settings.FruitTrees)
            wanted |= FindKind.Fruit | FindKind.Tea;
        if (settings.Animals && place is AnimalHouse { animalsThatLiveHere.Count: > 0 })
            wanted |= FindKind.Trough | FindKind.Hopper;
        return wanted;
    }

    /// <summary>What to do about something to collect right now, and with what in hand.</summary>
    private Job PendingFind(Run run, Find find, Point from, Farmer player, out Item? with)
    {
        with = null;
        if (find.Tile == from)
            return Job.None;   // (The action button on the farmer's own tile does something else.)
        bool Open(Job job) => !run.Failed.Contains((find.Tile, job));
        switch (find.Kind)
        {
            case FindKind.Buried:
                with = ToolOf(player, FarmTool.Hoe);
                return with is not null && Open(Job.Dig) ? Job.Dig : Job.None;

            case FindKind.Trough:
                with = FindThing(player, "(O)178");
                return with is not null && Open(Job.Feed) ? Job.Feed : Job.None;

            case FindKind.Hopper:
                return HayShort(run, player) > 0 && HayInSilo(run.Place!) > 0 && player.freeSpotsInInventory() > 0 && Open(Job.Hay) ? Job.Hay : Job.None;

            default:
                if (!Open(Job.Collect))
                    return Job.None;
                if (find.Yields is not null && !player.HasRoomFor(find.Yields))
                {
                    Note(run, "the backpack is full: some things weren't collected");
                    return Job.None;
                }
                return Job.Collect;
        }
    }

    /// <summary>How much more hay the empty places in the trough take than the backpack has.</summary>
    private static int HayShort(Run run, Farmer player)
    {
        int empty = 0;
        foreach (Find find in run.Scanner.Finds.Values)
        {
            if (find.Kind == FindKind.Trough)
                empty++;
        }
        return empty - CountHeld(player, "(O)178");
    }

    private static int HayInSilo(GameLocation place) => place.GetRootLocation()?.piecesOfHay.Value ?? 0;

    /// <summary>
    /// Have nothing in hand that the action button would use up or put down: a tool, or an empty slot.
    /// False while the toolbar is still being turned, or if there's no such slot.
    /// </summary>
    private bool FreeHand(Run run, Farmer player)
    {
        if (player.CurrentItem is null or Tool)
            return true;
        for (int i = 0; i < Math.Min(12, player.Items.Count); i++)
        {
            if (player.Items[i] is Tool)
            {
                player.CurrentToolIndex = i;
                return true;
            }
        }
        for (int i = 0; i < Math.Min(12, player.Items.Count); i++)
        {
            if (player.Items[i] is null)
            {
                player.CurrentToolIndex = i;
                return true;
            }
        }
        foreach (Item? item in player.Items)
        {
            if (item is Tool tool)
                return TakeInHand(run, player, tool, HandUse.Work);
        }
        // (A backpack with nothing but things to carry: holding food or a stone does no harm to what's pressed here.)
        return true;
    }

    /*********
    ** Animals
    *********/
    private enum Care { None, Pet, Milk }

    /// <summary>The tool that gets an animal's produce, if it has some, it's ready, and the backpack has the tool and the room.</summary>
    private static Tool? ToolForProduce(FarmAnimal animal, Farmer player)
    {
        if (animal.currentProduce.Value is not { Length: > 0 } produce || !animal.isAdult())
            return null;
        foreach (Item? item in player.Items)
        {
            if (item is MilkPail or Shears && item is Tool tool && animal.CanGetProduceWithTool(tool))
                return player.HasRoomFor("(O)" + produce, animal.hasEatenAnimalCracker.Value ? 2 : 1) ? tool : null;
        }
        return null;
    }

    private static Care CareFor(Run run, Character animal, Farmer player, out Tool? with)
    {
        with = null;
        if (run.AnimalsLeft.Contains(animal))
            return Care.None;
        switch (animal)
        {
            case FarmAnimal farmAnimal:
                if (!farmAnimal.wasPet.Value && Game1.timeOfDay < BedTime)
                    return Care.Pet;
                with = ToolForProduce(farmAnimal, player);
                return with is not null ? Care.Milk : Care.None;
            case Pet pet:
                return !pet.lastPetDay.TryGetValue(player.UniqueMultiplayerID, out int day) || day != Game1.Date.TotalDays ? Care.Pet : Care.None;
            default:
                return Care.None;
        }
    }

    /// <summary>The nearest animal here that wants something, and the tile beside it to go to. Null if there's none that can be got to.</summary>
    private static Character? NearestAnimal(Run run, GameLocation place, Farmer player, out Point stand)
    {
        Character? nearest = null;
        Point at = default;
        float best = float.PositiveInfinity;
        void Consider(Character animal)
        {
            if (CareFor(run, animal, player, out _) == Care.None)
                return;
            Rectangle box = animal.GetBoundingBox();
            int left = box.Left / 64, right = (box.Right - 1) / 64, top = box.Top / 64, bottom = (box.Bottom - 1) / 64;
            for (int y = top - 1; y <= bottom + 1; y++)
            {
                for (int x = left - 1; x <= right + 1; x++)
                {
                    if ((x >= left && x <= right && y >= top && y <= bottom) || !run.Scanner.Grid.IsOpen(x, y) || !run.Route.CanReach(x, y))
                        continue;
                    // (Straight beside it rather than off a corner: it may take a step.)
                    float cost = run.Route.CostTo(x, y) + (x >= left && x <= right || y >= top && y <= bottom ? 0f : 0.6f);
                    if (cost >= best)
                        continue;
                    best = cost;
                    nearest = animal;
                    at = new Point(x, y);
                }
            }
        }
        foreach (FarmAnimal animal in place.animals.Values)
            Consider(animal);
        foreach (NPC character in place.characters)
        {
            if (character is Pet)
                Consider(character);
        }
        stand = at;
        return nearest;
    }

    /// <summary>One tick of looking after the animals here. False once there's nothing more to do for them.</summary>
    private bool TendAnimals(Run run, GameLocation place, Farmer player, FarmingSettings settings, int tick)
    {
        if (!settings.Animals || run.ClearOnly is not null || !IsOwnGround(place))
            return false;

        // Did the last thing done come to anything?
        if (run.Tending is { } tended)
        {
            if (tick - run.TendedAt < 10)
            {
                Idle(run);
                return true;
            }
            if (CareFor(run, tended, player, out _) != run.TendedFor)
            {
                if (run.TendedFor == Care.Pet)
                    run.Tally.Petted++;
                else
                    run.Tally.Milked++;
                run.TendTries = 0;
            }
            else if (++run.TendTries >= Tries)
                LeaveAnimal(run, tended, "nothing comes of it");
            run.Tending = null;
        }

        if (NearestAnimal(run, place, player, out Point stand) is not { } nearest)
            return false;

        if (!ReferenceEquals(run.Chasing, nearest))
        {
            run.Chasing = nearest;
            run.ChaseSince = tick;
            run.StuckAtStation = 0;
            Log?.Invoke($"to {nearest.Name} at {nearest.TilePoint}");
        }
        else if (tick - run.ChaseSince > ChaseTicks)
        {
            LeaveAnimal(run, nearest, "it can't be caught up with");
            return true;
        }
        run.Dirty = true;

        Point at = player.TilePoint;
        Rectangle near = nearest.GetBoundingBox();
        bool beside = at.X >= near.Left / 64 - 1 && at.X <= (near.Right - 1) / 64 + 1 && at.Y >= near.Top / 64 - 1 && at.Y <= (near.Bottom - 1) / 64 + 1;
        if (!beside)
        {
            Character goal = nearest;
            WalkTo(run, player, stand.X, stand.Y, tick, () => LeaveAnimal(run, goal, "there's no way to it"));
            return true;
        }
        Idle(run);
        run.Path.Clear();
        if (!MineActions.CanAct(player))
            return true;
        var touch = new Point(Math.Clamp(at.X, near.Left / 64, (near.Right - 1) / 64), Math.Clamp(at.Y, near.Top / 64, (near.Bottom - 1) / 64));
        Care care = CareFor(run, nearest, player, out Tool? tool);
        if (care == Care.Milk ? !TakeInHand(run, player, tool!, HandUse.Work) : !FreeHand(run, player))
            return true;
        run.Tending = nearest;
        run.TendedFor = care;
        run.TendedAt = tick;
        Log?.Invoke($"{care} {nearest.Name} at {touch} from {at}");
        if (care == Care.Milk)
        {
            run.Hands.Used(tool!);
            Rectangle udder = ((FarmAnimal)nearest).GetHarvestBoundingBox();
            // (As near the animal's middle as a click from here reaches. It may be standing right where the farmer is.)
            Vec aim = ToolAim.At(MonsterTracker.ToBox(udder), at.X, at.Y, new Vec(player.StandingPixel.X, player.StandingPixel.Y));
            MineActions.Swing(player, touch, new Vector2(aim.X, aim.Y));
        }
        else
            MineActions.Check(player, touch);
        return true;
    }

    private static void LeaveAnimal(Run run, Character animal, string why)
    {
        Log?.Invoke($"left {animal.Name} alone: {why}");
        run.AnimalsLeft.Add(animal);
        run.Chasing = null;
        run.TendTries = 0;
        run.Path.Clear();
        run.Dirty = true;
    }
}
