using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.TerrainFeatures;

namespace Junimotone.Foraging;

/// <summary>How something that grows wild is gathered.</summary>
internal enum WildKind
{
    /// <summary>Lying about: a daffodil, a shell. The action button picks it up.</summary>
    Lying,

    /// <summary>A spring onion, which grows like a crop. The action button picks it.</summary>
    Onion,

    /// <summary>A bush with berries on it. The action button shakes them off, and they're gathered from the ground.</summary>
    Berries,

    /// <summary>A spot with something buried. It takes a hoe.</summary>
    Buried,
}

/// <summary>One wild thing there is to gather.</summary>
internal sealed class Wild
{
    public WildKind Kind;
    public GameLocation Place = null!;

    /// <summary>The tile to act on. A bush is wider than one, and the others will do as well.</summary>
    public Point Tile;
    public int Width = 1;

    /// <summary>The thing itself, to tell whether the same one is still there.</summary>
    public object Thing = null!;

    /// <summary>What it gives, as it would go into the backpack. Null for what's buried: nobody knows.</summary>
    public Item? Gives;

    public (string Place, Point Tile) Key => (Place.NameOrUniqueName, Tile);

    /// <summary>What it gives lands on the ground.</summary>
    public bool Falls => Kind is WildKind.Berries or WildKind.Buried;

    public bool StillThere(GameLocation place) => Thing switch
    {
        StardewValley.Object lying => place.objects.TryGetValue(new Vector2(Tile.X, Tile.Y), out StardewValley.Object? there) && ReferenceEquals(there, lying),
        HoeDirt dirt => dirt.crop is { forageCrop.Value: true },
        Bush bush => bush.readyForHarvest(),
        _ => false,
    };
}

/// <summary>Knows what grows wild: what lies about out of doors for anyone to pick up, and what's to be shaken off or dug up.</summary>
internal static class Wilds
{
    private const string SpringOnion = "(O)399", Truffle = "(O)430";

    /// <summary>
    /// Everything wild there is in a place now. Out of doors only. On the farm that leaves what the animals
    /// have a part in (truffles, eggs), and everywhere it leaves what a quest has put there.
    /// </summary>
    public static List<Wild> In(GameLocation place, Farmer player)
    {
        var found = new List<Wild>();
        if (!place.IsOutdoors)
            return found;
        foreach (KeyValuePair<Vector2, StardewValley.Object> pair in place.objects.Pairs)
        {
            StardewValley.Object obj = pair.Value;
            var tile = new Point((int)pair.Key.X, (int)pair.Key.Y);
            if (obj.QualifiedItemId is "(O)590" or "(O)SeedSpot")
            {
                found.Add(new Wild { Kind = WildKind.Buried, Place = place, Tile = tile, Thing = obj });
                continue;
            }
            if (!obj.isSpawnedObject.Value || obj.bigCraftable.Value || obj.questItem.Value || (place.IsFarm && (!obj.isForage() || obj.QualifiedItemId == Truffle)))
                continue;
            // (The game decides how good it is as it's picked, by the day and the tile. That has to be known
            // beforehand: a gold leek doesn't go with the plain ones when the backpack is full.)
            Item gives = obj.getOne();
            gives.Stack = obj.Stack;
            if (obj.isForage())
                gives.Quality = place.GetHarvestSpawnedObjectQuality(player, isForage: true, pair.Key);
            found.Add(new Wild { Kind = WildKind.Lying, Place = place, Tile = tile, Thing = obj, Gives = gives });
        }
        foreach (KeyValuePair<Vector2, TerrainFeature> pair in place.terrainFeatures.Pairs)
        {
            // (Ginger is the other one, on the island. It's the farm chores' to dig.)
            if (pair.Value is HoeDirt { crop: { forageCrop.Value: true, whichForageCrop.Value: "1", dead.Value: false } } dirt)
                found.Add(new Wild { Kind = WildKind.Onion, Place = place, Tile = new Point((int)pair.Key.X, (int)pair.Key.Y), Thing = dirt, Gives = ItemRegistry.Create(SpringOnion) });
        }
        foreach (LargeTerrainFeature large in place.largeTerrainFeatures)
        {
            // (Tea bushes are planted, and walnut bushes aren't berries.)
            if (large is not Bush { townBush.Value: false, size.Value: not (Bush.greenTeaBush or Bush.walnutBush) } bush || !bush.readyForHarvest() || !bush.inBloom() || bush.GetShakeOffItem() is not string id)
                continue;
            Item berry = ItemRegistry.Create(id);
            if (player.professions.Contains(Farmer.botanist))
                berry.Quality = StardewValley.Object.bestQuality;
            found.Add(new Wild
            {
                Kind = WildKind.Berries, Place = place, Tile = new Point((int)bush.Tile.X, (int)bush.Tile.Y), Width = System.Math.Max(1, bush.getBoundingBox().Width / 64),
                Thing = bush, Gives = berry,
            });
        }
        return found;
    }

    /// <summary>Whether things grow wild in a place that this copy of the game knows nothing of yet (a farmhand's, about most of the valley).</summary>
    public static bool MayGrowIn(GameLocation place) =>
        place.IsOutdoors && !place.IsFarm && place.GetData() is { } data && (data.MaxSpawnedForageAtOnce > 0 && data.MaxDailyForageSpawn > 0) && data.Forage is { Count: > 0 };
}
