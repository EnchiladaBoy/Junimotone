using System;
using System.Globalization;
using Junimotone.Core;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Locations;

namespace Junimotone.Items;

/// <summary>When a locked door between two places opens, by the rule the game itself goes by when it's tried.</summary>
internal static class OpeningHours
{
    /// <summary>Why a way is shut at a time of day, or null if it's open then.</summary>
    /// <param name="opens">When it opens later today, or 0 if it doesn't.</param>
    /// <param name="closes">When it closes again, or 0 if it doesn't.</param>
    public static string? Shut(Way way, Farmer player, int time, out int opens, out int closes)
    {
        opens = closes = 0;
        if (way.Kind != WayKind.Door || Game1.getLocationFromName(way.From) is not { map: not null } from)
            return null;
        string[] words = from.GetTilePropertySplitBySpaces("Action", "Buildings", way.X, way.Y);
        if (words.Length < 6 || words[0] != "LockedDoorWarp" || !Number(words[4], out int open) || !Number(words[5], out int close))
            return null;
        string to = words[3];
        string? friend = words.Length > 7 ? words[6] : null;
        int hearts = words.Length > 7 && Number(words[7], out int points) ? points : 0;

        bool key = player.HasTownKey, valley = from.InValleyContext();
        if (GameLocation.AreStoresClosedForFestival() && valley)
            return "shut for the festival";
        if (to == "SeedShop" && Game1.shortDayNameFromDayOfSeason(Game1.dayOfMonth) == "Wed" && !Utility.HasAnyPlayerSeenEvent("191393") && !key)
            return "shut on Wednesdays";
        if (to == "JojaMart" && ClosedDown(to))
            return "closed down";
        if (to == "FishShop" && player.mailReceived.Contains("willyHours"))
            open = 800;
        key &= valley && (from is not BeachNightMarket || to == "FishShop");
        if (from.IsGreenRainingHere() && Game1.year == 1 && from is not Beach && from is not Forest && to != "AdventureGuild")
            return null;
        if (hearts > 0 && !from.IsWinterHere() && !(player.friendshipData.TryGetValue(friend, out Friendship known) && known.Points >= hearts))
            return "only open to friends";
        if (!key)
        {
            closes = close;
            if (time < open)
            {
                opens = open;
                return $"shut until {Clock(open)}";
            }
            if (time >= close)
                return $"shut since {Clock(close)}";
        }
        return null;
    }

    /// <summary>Whether a shop is gone for good: JojaMart is, once the Community Center is what it was.</summary>
    public static bool ClosedDown(string place) => place == "JojaMart" && Utility.HasAnyPlayerSeenEvent("191393");

    private static bool Number(string text, out int number) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out number);

    /// <summary>A time of day as the player reads it: "9am", "5:30pm".</summary>
    public static string Clock(int time)
    {
        int hour = time / 100 % 24, minute = time % 100;
        return $"{(hour % 12 == 0 ? 12 : hour % 12)}{(minute > 0 ? $":{minute:00}" : "")}{(hour < 12 ? "am" : "pm")}";
    }

    /// <summary>What the clock says after so many tiles have been walked. (A running farmer covers about three tiles in a minute of the game's time.)</summary>
    public static int After(int time, float tiles)
    {
        int minutes = time / 100 * 60 + time % 100 + (int)MathF.Ceiling(Math.Max(0f, tiles) / 3f);
        return minutes / 60 * 100 + minutes % 60;
    }
}
