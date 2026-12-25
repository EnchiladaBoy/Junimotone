using System.Collections.Generic;
using Junimotone.Core;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Objects;

namespace Junimotone.Items;

/// <summary>One thing to pick up, press or cut: a mushroom, a ripe crop, a tree with fruit on it, a finished machine.</summary>
internal sealed class Pickup
{
    /// <summary>The tile to act on. Something wider than a tile has others that will do as well.</summary>
    public Point Tile;
    public int Width = 1;

    /// <summary>The thing itself, to tell whether the same one is still there.</summary>
    public object Thing = null!;

    /// <summary>What it gives, as far as can be told, and how many.</summary>
    public Item Gives = null!;
    public int Count = 1;

    /// <summary>It has to be cut with a scythe.</summary>
    public bool ByScythe;

    /// <summary>What it gives lands on the ground.</summary>
    public bool Falls;
}

/// <summary>Somewhere a wanted thing can be got from.</summary>
internal sealed class Source
{
    public SourceKind Kind;
    public GameLocation Place = null!;

    /// <summary>The tile it's about: the chest, the first thing to pick up, the shop's counter.</summary>
    public Point Tile;
    public int Count;
    public float Distance;
    public int Price;

    /// <summary>What to tell the player: "8 in a chest, the farmhouse".</summary>
    public string Label = "";

    /// <summary>Why it's no use right now, or empty.</summary>
    public string Problem = "";

    /// <summary>For a chest or a fridge: what it keeps things in, and the machine it's in if it isn't a chest by itself.</summary>
    public Chest? Chest;
    public Object? Grabber;

    /// <summary>For things to pick up: each of them.</summary>
    public readonly List<Pickup> Pickups = new();

    /// <summary>For a shop: which counter, and the thing on sale there.</summary>
    public Counter? Counter;
    public Point Stand;
    public string Ware = "";

    /// <summary>For fishing: what's wanted that bites there. (<see cref="Stand"/> is where to cast from, and <see cref="Tile"/> where to.)</summary>
    public readonly List<Biter> Biters = new();

    /// <summary>For the mines: which floors, and what of.</summary>
    public MineGood? Good;
    public string Mined = "";

    /// <summary>Walk down from wherever the elevator goes to, however far that is.</summary>
    public bool OnFoot;

    /// <summary>The same for the same source, from one look to the next.</summary>
    public string Key => Kind switch
    {
        SourceKind.Shop => $"{Kind} {Counter!.Place} {Counter.Shop} {Ware}",
        SourceKind.Fish => $"{Kind} {Place.NameOrUniqueName}",
        SourceKind.Mine => $"{Kind} {Mined}",
        _ => $"{Kind} {Place.NameOrUniqueName} {Tile.X},{Tile.Y}",
    };

    public Offer Offer => new(Kind, Count, Distance, Price, Problem.Length == 0);
}

/// <summary>Where a shop is bought from.</summary>
/// <param name="Place">The place the counter is in, by the game's name for it.</param>
/// <param name="Tiles">The tiles that can be pressed.</param>
/// <param name="Shop">The shop's name in the game's data.</param>
/// <param name="Name">What the player calls it.</param>
internal sealed record Counter(string Place, IReadOnlyList<Point> Tiles, string Shop, string Name);
