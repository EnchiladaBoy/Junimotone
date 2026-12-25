using System.Collections.Generic;
using Junimotone.Core;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace Junimotone.Menu;

/// <summary>The question before anything is taken out of a chest for the farm chores: what they could use, and how many of each it would take.</summary>
internal sealed class FetchMenu : TickMenu
{
    private readonly FetchList list;
    private readonly IReadOnlyDictionary<string, Item> items;

    /// <param name="list">What's on offer; the ticks are changed in it.</param>
    /// <param name="items">An item to draw for each line, by its ID.</param>
    public FetchMenu(FetchList list, IReadOnlyDictionary<string, Item> items)
        : base("Fetch these from your chests?", "Fetch and start", "Start without")
    {
        this.list = list;
        this.items = items;
        Open();
    }

    /// <summary>What's on offer.</summary>
    public FetchList List => list;

    protected override int Count => list.Rows.Count;

    protected override string Hint => "Only what's ticked is taken.";

    protected override bool TakesAnything => list.TakesAnything;

    protected override void Flip(int index)
    {
        list.Rows[index].Ticked = !list.Rows[index].Ticked;
        list.Recount();
    }

    protected override void DrawRow(SpriteBatch b, int index, Rectangle at)
    {
        FetchRow row = list.Rows[index];
        string much = row.NoSlot ? "no room in your backpack" : row.Kind == FetchKind.Tool ? (row.Take > 0 ? "1" : "") : $"{row.Take} of {row.Available}";
        DrawLine(b, at, row.Ticked, items.GetValueOrDefault(row.Id), row.Name, much, row.Late ? "may not ripen in time" : "", Color.Firebrick * 0.85f);
    }
}
