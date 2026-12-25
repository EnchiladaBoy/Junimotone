using System;
using System.Collections.Generic;
using Junimotone.Core;
using Microsoft.Xna.Framework;
using StardewValley;

namespace Junimotone.Items;

/// <summary>Where a wanted thing goes once the farmer has it.</summary>
internal enum HandOver
{
    /// <summary>Nowhere: it was only looked for.</summary>
    Nobody,

    /// <summary>To somebody, who's given it by talking to them.</summary>
    Person,

    /// <summary>Into a box: an order's drop box, the shipping bin.</summary>
    Box,

    /// <summary>Onto a note in the Community Center.</summary>
    Bundle,
}

/// <summary>What asks for a thing.</summary>
internal enum AskedBy { Quest, Order, Bundle, Player }

/// <summary>One thing that's wanted: what counts as it, how many, and who it's for.</summary>
internal sealed class Want
{
    /// <summary>The same from one look to the next.</summary>
    public string Key = "";
    public AskedBy By;

    /// <summary>The item's name, or the kind of item ("Any egg").</summary>
    public string Title = "";

    /// <summary>What it's for: "Jodi's Request", "Spring Crops Bundle". Empty for a thing the player searched for.</summary>
    public string For = "";

    /// <summary>One of it, to draw.</summary>
    public Item? Icon;

    /// <summary>Every item that counts, by qualified ID.</summary>
    public HashSet<string> Ids = new();

    /// <summary>Whether one particular item counts (its quality too, and what it's made of).</summary>
    public Func<Item, bool> Fits = _ => false;

    /// <summary>The least quality that counts, or 0. (Shown, and what isn't known to have it isn't sent for.)</summary>
    public int Quality;

    /// <summary>How many have to be in the backpack.</summary>
    public int Need = 1;

    /// <summary>They have to be handed over in one go, from one stack.</summary>
    public bool OneStack;

    /// <summary>
    /// Only newly found ones count, by the game's own count for the quest: what's already the player's,
    /// in the backpack or a chest, doesn't. This is how many are still to come.
    /// </summary>
    public Func<int>? StillToCome;

    /// <summary>Only ones caught on the farmer's own rod count.</summary>
    public bool CaughtOnly;

    /// <summary>Whether the game still wants it (a quest can be finished or given up on the way).</summary>
    public Func<bool> Stands = () => true;

    public HandOver To;

    /// <summary>Who gets it, by the game's name for them.</summary>
    public string? Person;

    /// <summary>The box's or the note's place and tile, and what to call it.</summary>
    public string Place = "";
    public Point Tile;
    public string Box = "";

    /// <summary>For a quest's lost item: the place and the tile it's on.</summary>
    public (string Place, Point Tile)? Lost;

    /// <summary>Not a thing but a monster: whether one of this name counts. <see cref="StillToCome"/> is how many are left to kill.</summary>
    public Func<string, bool>? Prey;

    /// <summary>For monsters, or a floor of the mines to get down to: where that is. Null for one that's nowhere it can go.</summary>
    public MineGood? Hunting;
    public bool JustDown;

    /// <summary>It isn't an item that's wanted.</summary>
    public bool NoItem => Prey is not null || JustDown;

    /// <summary>
    /// For a quest: with everything there, handing it over (or saying so) to who it's for finishes this. For an order that
    /// wants things found first and handed in after, the first half isn't finished that way.
    /// </summary>
    public bool HandsIn;

    /// <summary>Whether the game would take this item from the player for it, if they held it out to this person now.</summary>
    public Func<NPC, Item, bool>? Takes;

    /// <summary>How it's to be had when it can't be fetched (it has to be made).</summary>
    public string Hint = "";

    /// <summary>What's in a list of items that counts, in all or in the one biggest stack.</summary>
    /// <param name="left">How many of a stack are still to be had, when some of it is meant for something else.</param>
    public int CountIn(IEnumerable<Item?> items, Func<Item, int>? left = null)
    {
        left ??= item => item.Stack;
        if (!OneStack)
        {
            int all = 0;
            foreach (Item? item in items)
                all += item is not null && Counts(item) ? left(item) : 0;
            return all;
        }
        var kinds = new Dictionary<(string, int), int>();
        int most = 0;
        foreach (Item? item in items)
        {
            if (item is null || !Counts(item))
                continue;
            (string, int) kind = (item.QualifiedItemId, item.Quality);
            kinds[kind] = kinds.GetValueOrDefault(kind) + left(item);
            most = Math.Max(most, kinds[kind]);
        }
        return most;
    }

    public bool Counts(Item item) => Ids.Contains(item.QualifiedItemId) && Fits(item);

    public int Held(Farmer player) => CountIn(player.Items);

    public int Missing(Farmer player) => Math.Max(0, StillToCome?.Invoke() ?? Need - Held(player));
}
