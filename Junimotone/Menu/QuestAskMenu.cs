using System.Collections.Generic;
using System.Linq;
using Junimotone.Items;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace Junimotone.Menu;

/// <summary>One thing a round of quests would take out of a chest, or buy.</summary>
internal sealed class AskLine
{
    /// <summary>The job it's for, by its key; and what the journal calls that quest.</summary>
    public string Job = "", For = "";

    /// <summary>"5 Copper Ore", and where from: "from a chest, the farm", "bought at Pierre's".</summary>
    public string Name = "", Where = "";
    public Item? Icon;
    public int Count;

    /// <summary>What one costs, or 0 for something of the player's own.</summary>
    public int Price;

    /// <summary>Which item, for a chest; which shop's shelf, for a shop.</summary>
    public string Item = "", Source = "";
    public bool Ticked = true;

    public long Total => (long)Count * Price;
}

/// <summary>The question before a round of quests sets off: everything it would take out of chests or buy, for which quest, and what that costs in all.</summary>
internal sealed class QuestAskMenu : TickMenu
{
    private readonly List<AskLine> lines;
    private readonly int money;

    /// <param name="money">What the player has.</param>
    /// <param name="first">It hasn't set off yet. Otherwise it's in the middle of it, about something that wasn't on the first list.</param>
    public QuestAskMenu(List<AskLine> lines, int money, bool first)
        : base(first ? "Use these for your quests?" : "Use this as well?", first ? "Use and start" : "Use and go on", first ? "Start without" : "Go on without")
    {
        this.lines = lines;
        this.money = money;
        Open();
    }

    public IReadOnlyList<AskLine> Lines => lines;

    /// <summary>What the ticked lines cost in all.</summary>
    public long ToPay => lines.Where(line => line.Ticked).Sum(line => line.Total);

    protected override int Count => lines.Count;

    protected override string Hint => ToPay > 0 ? $"Only what's ticked. To pay: {ErrandPilot.Money(ToPay)} of your {ErrandPilot.Money(money)}." : "Only what's ticked is used.";

    protected override bool TakesAnything => lines.Exists(line => line.Ticked);

    protected override void Flip(int index) => lines[index].Ticked = !lines[index].Ticked;

    protected override void DrawRow(SpriteBatch b, int index, Rectangle at)
    {
        AskLine line = lines[index];
        DrawLine(b, at, line.Ticked, line.Icon, $"{line.Name}, {line.Where}", line.Price > 0 ? ErrandPilot.Money(line.Total) : "", $"for {line.For}", Game1.textColor * (line.Ticked ? 0.6f : 0.4f));
    }
}
