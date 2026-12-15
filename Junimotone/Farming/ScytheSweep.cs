using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Junimotone.Combat;
using StardewValley;
using StardewValley.GameData.Crops;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;
using StardewValley.Tools;

namespace Junimotone.Farming;

/// <summary>
/// A scythe isn't aimed at one tile the way an axe or a hoe is: its swing sweeps an arc over the tiles round
/// the farmer and cuts, reaps or breaks what it can on every one of them. This works out which tiles a
/// swing reaches, from the game's own <see cref="MeleeWeapon.getAreaOfEffect"/> frame by frame, and what on
/// a tile a swing would change, so a swing at the edge of a field can be turned (or not made) to stay inside.
/// </summary>
internal static class ScytheSweep
{
    /// <summary>The frames of a swing that check for hits (the game calls the check on each of them).</summary>
    private const int Frames = 6;

    /// <summary>Each direction's hit areas, frame by frame, relative to the farmer's hitbox (per scythe and hitbox size).</summary>
    private static readonly Dictionary<(string Id, int Width, int Height), Rectangle[][]> Cache = new();

    /// <summary>The farmer's hitbox standing in the middle of a tile (<c>Farmer.GetBoundingBox</c>: 48 by 32, centred).</summary>
    public static Rectangle BoxOn(Point tile) => new(tile.X * 64 + 8, tile.Y * 64 + 16, 48, 32);

    /// <summary>The tiles a swing facing one way (0 up, 1 right, 2 down, 3 left) reaches from a hitbox.</summary>
    public static void Tiles(MeleeWeapon scythe, Rectangle box, int facing, HashSet<Point> into)
    {
        into.Clear();
        Rectangle[] frames = Relative(scythe, box)[facing];
        for (int frame = 0; frame < frames.Length; frame++)
        {
            Rectangle area = frames[frame];
            // The swing carries the farmer forward a few pixels as it goes, and its areas with them.
            int carried = CombatAssist.SwingCarry[frame];
            area.Offset(box.X + (facing == 1 ? carried : facing == 3 ? -carried : 0), box.Y + (facing == 2 ? carried : facing == 0 ? -carried : 0));
            // (The game checks these nine points of each area, not every tile under it.)
            foreach (Vector2 tile in Utility.getListOfTileLocationsForBordersOfNonTileRectangle(area))
                into.Add(new Point((int)tile.X, (int)tile.Y));
        }
    }

    /// <summary>
    /// Whether a swing of this scythe would change what's on a tile, by the game's own rules for it: weeds
    /// and grass are cut; a sprouting tree is broken; a dead crop is cleared; a ripe crop that's cut is reaped
    /// (any ripe crop, with the iridium scythe); moss comes off a tree.
    /// </summary>
    public static bool Changes(GameLocation place, Point tile, MeleeWeapon scythe)
    {
        bool iridium = scythe.ItemId == "66";
        var at = new Vector2(tile.X, tile.Y);
        if (place.objects.TryGetValue(at, out StardewValley.Object? thing))
        {
            if (thing.IsWeeds() || thing.Name.Contains("SupplyCrate"))
                return true;
            if (thing is IndoorPot { hoeDirt.Value: { } potted } && Reaps(potted, iridium))
                return true;
            if (iridium && thing.isForage())
                return true;
        }
        if (place.terrainFeatures.TryGetValue(at, out TerrainFeature? feature))
        {
            return feature switch
            {
                Grass => true,
                Tree tree => tree.growthStage.Value is 1 or 2 || (tree.growthStage.Value >= 5 && tree.hasMoss.Value),
                HoeDirt dirt => Reaps(dirt, iridium),
                Bush bush => iridium && bush.size.Value == Bush.greenTeaBush,
                _ => false,
            };
        }
        return false;
    }

    private static bool Reaps(HoeDirt dirt, bool iridium) =>
        dirt.crop is { } crop && (crop.dead.Value || (dirt.readyForHarvest() && (iridium || crop.GetHarvestMethod() == HarvestMethod.Scythe)));

    private static Rectangle[][] Relative(MeleeWeapon scythe, Rectangle box)
    {
        var key = (scythe.QualifiedItemId, box.Width, box.Height);
        if (Cache.TryGetValue(key, out Rectangle[][]? relative))
            return relative;
        relative = new Rectangle[4][];
        for (int facing = 0; facing < 4; facing++)
        {
            Vector2 tool = CombatAssist.ToolLocation(box, facing);
            relative[facing] = new Rectangle[Frames];
            for (int frame = 0; frame < Frames; frame++)
            {
                Vector2 tile1 = Vector2.Zero, tile2 = Vector2.Zero;
                Rectangle area = scythe.getAreaOfEffect((int)tool.X, (int)tool.Y, facing, ref tile1, ref tile2, box, frame);
                area.Offset(-box.X, -box.Y);
                relative[facing][frame] = area;
            }
        }
        Cache[key] = relative;
        return relative;
    }
}
