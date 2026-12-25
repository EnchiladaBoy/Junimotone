using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Junimotone.Core;
using Junimotone.Mining;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Enchantments;
using StardewValley.Menus;
using StardewValley.Tools;

namespace Junimotone.Fishing;

/// <summary>
/// Keeps you fishing after your own first cast, so a spot can be fished unattended: each catch is put away,
/// the treasure is taken, and the next cast is started. <see cref="CastLoop"/> decides what to do each tick;
/// this reads the game for it and carries the steps out, each one with the call the game makes for a click:
/// <list type="bullet">
/// <item>putting the catch away is <c>FishingRod.doneHoldingFish</c>, which the game calls when you click;</item>
/// <item>taking treasure is a left click on each item in the game's own menu, then on its OK button;</item>
/// <item>the next cast is <c>Farmer.BeginUsingTool</c>, which the game's own hold-to-recast calls;</item>
/// <item>when energy runs low, food from the backpack is taken in hand and eaten, and then the rod again.</item>
/// </list>
/// The loop ends when you take over (walk off, reel in an empty line, open a menu, put the rod away) or it
/// can't go on (no energy, no room), and only your next cast starts it again.
/// </summary>
internal static class FishingLoop
{
    private static Func<ModConfig> getConfig = null!;
    private static IMonitor monitor = null!;
    private static bool loggedError;

    /// <summary>The fishing in progress on each screen.</summary>
    private static readonly PerScreen<Session> Sessions = new(() => new Session());

    private sealed class Session
    {
        public readonly CastLoop Loop = new();

        /// <summary>The rod, place and spot the player cast from.</summary>
        public FishingRod? Rod;
        public GameLocation? Location;
        public Vector2 Position;

        /// <summary>No more casts: this catch is the last (see <see cref="WindUp"/>).</summary>
        public int NoCastsUntil;

        /// <summary>Why it ended the last time.</summary>
        public LoopEnd End;

        /// <summary>The loop is starting a cast right now (so <see cref="CastStarted"/> knows it isn't the player's).</summary>
        public bool Starting;

        /// <summary>The meal between two casts, if there's one.</summary>
        public Meal? Meal;

        /// <summary>What the game wouldn't have eaten: not tried again until the next cast of the player's own.</summary>
        public Item? Refused;
    }

    /// <summary>A meal: the rod goes out of the hand, the food in, and afterwards the rod again.</summary>
    private sealed class Meal
    {
        public FishingRod Rod = null!;
        public Item Food = null!;
        public GameLocation Location = null!;
        public Vector2 Position;
        public int Facing;

        /// <summary>Asked for by an errand, before its first cast: so not over because nothing's being fished.</summary>
        public bool BeforeTheFirstCast;

        /// <summary>How far the toolbar has been turned to get at the food.</summary>
        public int RowsTurned;

        /// <summary>When it began, or was over.</summary>
        public int Since;

        /// <summary>The farmer has eaten, or it came to nothing: only the rod is left to take back.</summary>
        public bool Over;
    }

    /// <summary>How long getting at the food may take, and getting back to the rod (ticks).</summary>
    private const int MealTicks = 180;

    public static void Init(Func<ModConfig> getConfig, IMonitor monitor)
    {
        FishingLoop.getConfig = getConfig;
        FishingLoop.monitor = monitor;
    }

    /// <summary>Whether the cast being started right now is the loop's own, not the player's.</summary>
    public static bool IsStartingCast => Sessions.Value.Starting;

    /// <summary>Whether the fishing is going on by itself on this screen.</summary>
    public static bool Active => Sessions.Value.Loop.Active;

    /// <summary>Whether the farmer is having something to eat between casts (from putting the rod away to having it in hand again).</summary>
    public static bool Eating => Sessions.Value.Meal is not null;

    /// <summary>Why it ended the last time it did.</summary>
    public static LoopEnd LastEnd
    {
        get => Sessions.Value.End;
        set => Sessions.Value.End = value;
    }

    /// <summary>A cast started charging for this screen's player.</summary>
    public static void CastStarted(FishingRod rod, Farmer who)
    {
        Session session = Sessions.Value;
        if (!session.Starting)
        {
            if (!getConfig().KeepsFishing)
            {
                Forget(session);
                return;
            }
            // The player's own cast: this is the rod and the spot they're fishing from.
            session.Rod = rod;
            session.Location = who.currentLocation;
            session.Position = who.Position;
            session.Refused = null;
        }
        session.Loop.CastStarted(byLoop: session.Starting);
    }

    /// <summary>Don't cast again after the catch that's on: called every tick for as long as that holds.</summary>
    public static void NoNewCast() => Sessions.Value.NoCastsUntil = Game1.ticks + 2;

    /// <summary>
    /// Bring the fishing on this screen to an end, for the way-home safeguard: an empty line is reeled in, a
    /// fish that's on the hook is landed and put away first, and nothing is cast again. Called every tick
    /// until the rod is free. Returns whether it still isn't.
    /// </summary>
    public static bool WindUp()
    {
        Session session = Sessions.Value;
        NoNewCast();
        // (What's in the mouth is eaten, and the rod taken in hand again: Update sees to it.)
        if (session.Meal is not null)
            return true;
        Farmer who = Game1.player;
        if (who.CurrentTool is not FishingRod rod || !who.UsingTool)
            return false;
        bool biting = rod.isNibbling || rod.hit || rod.isReeling || rod.pullingOutOfWater || rod.fishCaught || rod.showingTreasure || rod.treasureCaught;
        if (Game1.activeClickableMenu is null && who.IsLocalPlayer)
        {
            if (rod.isFishing && !biting)
            {
                // What a click does with the line out and nothing on it.
                Vector2 bobber = rod.bobber.Value;
                rod.DoFunction(who.currentLocation, (int)bobber.X, (int)bobber.Y, 1, who);
            }
            else if (rod.fishCaught && !session.Loop.Active)
                rod.doneHoldingFish(who);
        }
        return true;
    }

    /// <summary>No more casts by itself on this screen. (What's on the hook can still be landed.)</summary>
    public static void Stop() => Forget(Sessions.Value);

    /// <summary>Forget everything (back at the title screen).</summary>
    public static void Reset()
    {
        foreach (var pair in Sessions.GetActiveValues())
        {
            Forget(pair.Value);
            pair.Value.Meal = null;
        }
    }

    /// <summary>Once a tick, in a loaded save: do the loop's next step, if it has one.</summary>
    public static void Update()
    {
        Session session = Sessions.Value;
        if (!session.Loop.Active && session.Meal is null)
            return;
        try
        {
            Farmer who = Game1.player;
            if (session.Meal is { } meal)
            {
                StepMeal(session, meal, who);
                return;
            }
            FishingRod? rod = session.Rod;
            if (who is null || rod is null)
            {
                Forget(session);
                return;
            }

            IClickableMenu? menu = Game1.activeClickableMenu;
            bool minigame = menu is BobberBar;
            ItemGrabMenu? catchMenu = menu is ItemGrabMenu grab && ReferenceEquals(grab.context, rod) ? grab : null;
            Item? next = catchMenu is null ? null : NextItem(catchMenu, out _);

            var game = new LoopInput
            {
                Enabled = getConfig().KeepsFishing && ReferenceEquals(who.CurrentTool, rod) && ReferenceEquals(who.currentLocation, session.Location),
                HoldingCatch = rod.fishCaught,
                Minigame = minigame,
                Hooked = rod.hit || rod.isReeling || rod.fishCaught || rod.whichFish is not null || minigame,
                CatchMenu = catchMenu is not null,
                MenuHasItems = next is not null,
                NextItemFits = next is not null && who.HasRoomFor(next),
                CursorHoldsItem = catchMenu?.heldItem is not null,
                OtherMenu = (menu is not null && !minigame && catchMenu is null) || Game1.dialogueUp,
                RodBusy = who.UsingTool || rod.isTimingCast || rod.isCasting || rod.castedButBobberStillInAir
                    || rod.isFishing || rod.isNibbling || rod.hit || rod.isReeling || rod.pullingOutOfWater || rod.showingTreasure,
                Moved = who.Position != session.Position,
                Free = Context.CanPlayerMove && who.freezePause <= 0 && !who.isEating && !Game1.fadeToBlack,
                EnoughEnergy = who.Stamina - CastCost(rod, who) > 1f,
                Hungry = !who.UsingTool && menu is null && LowEnergy(who, rod) && PickFood(session, who, rod) is not null,
            };

            LoopStep step = session.Loop.Tick(game, out LoopEnd end);
            switch (step)
            {
                case LoopStep.PutCatchAway:
                    rod.doneHoldingFish(who);
                    break;

                case LoopStep.TakeItem:
                    end = TakeItem(catchMenu!);
                    break;

                case LoopStep.CloseMenu:
                    end = Close(catchMenu!);
                    break;

                case LoopStep.Cast when Game1.ticks <= session.NoCastsUntil:
                    Forget(session);
                    return;

                case LoopStep.Cast:
                    end = Cast(session, who, rod);
                    break;

                case LoopStep.Eat when Game1.ticks <= session.NoCastsUntil:
                    Forget(session);
                    return;

                case LoopStep.Eat:
                    BeginMeal(session, who, rod, beforeTheFirstCast: false);
                    break;
            }
            if (end != LoopEnd.None)
                Ended(session, end, game);
        }
        catch (Exception ex)
        {
            Forget(session);
            session.Meal = null;
            if (!loggedError)
            {
                loggedError = true;
                monitor.Log($"Keeping the fishing going failed, so each cast is yours to start for now.\n{ex}", LogLevel.Error);
            }
        }
    }

    /*********
    ** Steps
    *********/
    /// <summary>Click the next item in the catch's menu, the way the player takes treasure.</summary>
    private static LoopEnd TakeItem(ItemGrabMenu menu)
    {
        Item? item = NextItem(menu, out ClickableComponent? slot);
        if (item is null || slot is null)
            return LoopEnd.Stuck;
        Point at = slot.bounds.Center;
        menu.receiveLeftClick(at.X, at.Y);

        // Still in the menu, or stuck to the cursor: it didn't go into the pack.
        if (ReferenceEquals(Game1.activeClickableMenu, menu) && (menu.heldItem is not null || ReferenceEquals(NextItem(menu, out _), item)))
            return LoopEnd.PackFull;
        return LoopEnd.None;
    }

    /// <summary>Close the emptied menu with its OK button.</summary>
    private static LoopEnd Close(ItemGrabMenu menu)
    {
        if (!menu.readyToClose())
            return LoopEnd.Stuck;
        if (menu.okButton is not null)
        {
            Point at = menu.okButton.bounds.Center;
            menu.receiveLeftClick(at.X, at.Y);
        }
        if (ReferenceEquals(Game1.activeClickableMenu, menu))
            menu.exitThisMenu();
        return LoopEnd.None;
    }

    /// <summary>Start the next cast, the way the game's hold-to-recast does.</summary>
    private static LoopEnd Cast(Session session, Farmer who, FishingRod rod)
    {
        session.Starting = true;
        try
        {
            who.BeginUsingTool();
        }
        finally
        {
            session.Starting = false;
        }
        return rod.isTimingCast ? LoopEnd.None : LoopEnd.Stuck; // the game didn't start one
    }

    /// <summary>The first item left in the catch's menu, and the slot to click for it.</summary>
    private static Item? NextItem(ItemGrabMenu menu, out ClickableComponent? slot)
    {
        slot = null;
        InventoryMenu? items = menu.ItemsToGrabMenu;
        if (items?.actualInventory is null)
            return null;
        for (int i = 0; i < items.actualInventory.Count; i++)
        {
            Item item = items.actualInventory[i];
            if (item is null)
                continue;
            string name = i.ToString(); // the menu names each slot after its place in the list
            slot = items.inventory?.Find(c => c.name == name);
            return item;
        }
        return null;
    }

    /// <summary>The energy a cast takes (the game's formula in <c>FishingRod.DoFunction</c>).</summary>
    public static float CastCost(FishingRod rod, Farmer who)
    {
        if (Game1.eventUp || rod.hasEnchantmentOfType<EfficientToolEnchantment>())
            return 0f;
        return 8f - who.FishingLevel * 0.1f;
    }

    /*********
    ** Eating
    *********/
    /// <summary>What's in the backpack to eat, listed anew each time it's looked at.</summary>
    private static readonly PerScreen<List<Food>> Foods = new(() => new List<Food>());

    /// <summary>Whether it's time to eat, by the player's settings. (A contest costs no energy.)</summary>
    private static bool LowEnergy(Farmer who, FishingRod rod)
    {
        ModConfig config = getConfig();
        return config.FishingEatFood && !Game1.eventUp && !ModConfig.ContestFishing
            && (who.Stamina < config.FishingEatEnergy || who.Stamina - CastCost(rod, who) <= 1f) && who.Stamina < who.MaxStamina;
    }

    /// <summary>
    /// The food for it: the cheapest that's worth a cast, by the same rules as in the mines, but nothing that comes
    /// out of the water (that's what the player is here for), and nothing that would end the good a meal or a drink
    /// is still doing.
    /// </summary>
    private static Item? PickFood(Session session, Farmer who, FishingRod rod)
    {
        if (!MineActions.MayEat(who, who.currentLocation))
            return null;
        List<Food> foods = Foods.Value;
        MineActions.ListFood(who, foods);
        float cast = CastCost(rod, who);
        foods.RemoveAll(food => who.Items[food.Slot] is not Item item || food.Energy < cast || ReferenceEquals(item, session.Refused) || IsCatch(item) || EndsABuff(item, who));
        int pick = DescentRules.PickFood(foods, forHealth: false, forEnergy: true, getConfig().FishingFoodPriceCap);
        return pick < 0 ? null : who.Items[foods[pick].Slot];
    }

    /// <summary>Whether something is what a rod brings in: a fish, seaweed or algae.</summary>
    private static bool IsCatch(Item item) => item.Category == StardewValley.Object.FishCategory || item.QualifiedItemId is "(O)152" or "(O)153" or "(O)157";

    /// <summary>Whether eating something would put its own effect in the place of one that's still on (a meal's for fishing better, say).</summary>
    private static bool EndsABuff(Item item, Farmer who)
    {
        foreach (Buff buff in item.GetFoodOrDrinkBuffs())
        {
            if (who.hasBuff(buff.id))
                return true;
        }
        return false;
    }

    /// <summary>For an errand about to make its first cast: have something to eat first, if energy is low and there is anything. Returns whether there's a meal on.</summary>
    public static bool EatFirst(Farmer who, FishingRod rod)
    {
        Session session = Sessions.Value;
        return session.Meal is not null || (LowEnergy(who, rod) && BeginMeal(session, who, rod, beforeTheFirstCast: true));
    }

    /// <summary>Begin a meal, if there's anything to eat.</summary>
    private static bool BeginMeal(Session session, Farmer who, FishingRod rod, bool beforeTheFirstCast)
    {
        if (PickFood(session, who, rod) is not Item food)
            return false;
        session.Meal = new Meal
        {
            Rod = rod,
            Food = food,
            Location = who.currentLocation,
            Position = who.Position,
            Facing = who.FacingDirection,
            BeforeTheFirstCast = beforeTheFirstCast,
            Since = Game1.ticks,
        };
        return true;
    }

    /// <summary>One tick of a meal.</summary>
    private static void StepMeal(Session session, Meal meal, Farmer who)
    {
        if (who.isEating)
        {
            meal.Over = true;
            meal.Since = Game1.ticks;
            return;
        }
        if (!meal.Over)
        {
            // Called off: the player has other plans, or it's time to go home.
            bool off = (!meal.BeforeTheFirstCast && !session.Loop.Active) || Game1.ticks <= session.NoCastsUntil || Game1.activeClickableMenu is not null || Game1.dialogueUp
                || !ReferenceEquals(who.currentLocation, meal.Location) || who.Position != meal.Position || !who.Items.Contains(meal.Food);
            if (!off && Game1.ticks - meal.Since < MealTicks)
            {
                if (!MineActions.CanAct(who) || !MineActions.Hold(who, meal.Food, ref meal.RowsTurned))
                    return;
                float before = who.Stamina;
                if (MineActions.EatHeld(who))
                {
                    monitor.Log($"Ate {meal.Food.DisplayName} at {before:0} energy, to go on fishing.", LogLevel.Trace);
                    meal.Over = true;
                    meal.Since = Game1.ticks;
                    return;
                }
            }
            if (!off)
                session.Refused = meal.Food;
            meal.Over = true;
            meal.Since = Game1.ticks;
        }

        // The toolbar back to its row, and the rod in hand again. (The game may not have it for a moment.)
        bool back = !who.UsingTool && MineActions.RestoreRows(who, ref meal.RowsTurned);
        if (!back && Game1.ticks - meal.Since < MealTicks)
            return;
        int slot = who.Items.IndexOf(meal.Rod);
        if (slot is >= 0 and < 12 && !who.UsingTool)
        {
            who.CurrentToolIndex = slot;
            if (who.Position == meal.Position)
                who.faceDirection(meal.Facing);
        }
        session.Meal = null;
    }

    /*********
    ** Ending
    *********/
    private static void Ended(Session session, LoopEnd why, in LoopInput game)
    {
        Forget(session);
        session.End = why;
        // (An errand has its own words for it.)
        if (ModConfig.ErrandFishing)
            return;
        string? message = why switch
        {
            LoopEnd.Tired when getConfig().FishingEatFood => "Stopped fishing: not enough energy for another cast, and nothing to eat",
            LoopEnd.Tired => "Stopped fishing: not enough energy for another cast",
            LoopEnd.PackFull => "Stopped fishing: your pack is full",
            LoopEnd.Stuck => "Stopped fishing: something needs you",
            _ => null, // you took over: nothing to tell you
        };
        if (message is not null)
        {
            Game1.addHUDMessage(new HUDMessage(message) { noIcon = true });
            monitor.Log(message, LogLevel.Info);
            return;
        }

        // For the log only: what counted as taking over.
        string how = !game.Enabled ? "it was switched off, the rod was put away, or you left the area"
            : game.Moved ? "you moved"
            : game.OtherMenu ? "a menu or message opened"
            : "the line came in without a fish";
        monitor.Log($"Stopped fishing by itself: {how}.", LogLevel.Trace);
    }

    private static void Forget(Session session)
    {
        session.Loop.Stop();
        session.Rod = null;
        session.Location = null;
        session.Starting = false;
    }
}
