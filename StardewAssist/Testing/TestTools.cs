using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Monsters;

namespace StardewAssist.Testing;

/// <summary>Actions for the menu's Test tab. Every one checks it's in a test save first.</summary>
internal sealed class TestTools
{
    /// <summary>Monsters you can spawn, using constructors that don't need a mine floor.</summary>
    public static readonly IReadOnlyList<(string Name, Func<Vector2, Monster> Create)> MonsterKinds = new (string, Func<Vector2, Monster>)[]
    {
        ("Green Slime", p => new GreenSlime(p, 0)),
        ("Frost Jelly", p => new GreenSlime(p, 40)),
        ("Red Sludge", p => new GreenSlime(p, 80)),
        ("Big Slime", p => new BigSlime(p, 0)),
        ("Bat", p => new Bat(p, 0)),
        ("Frost Bat", p => new Bat(p, 40)),
        ("Lava Bat", p => new Bat(p, 80)),
        ("Cave Fly", p => new Fly(p, false)),
        ("Grub", p => new Grub(p, false)),
        ("Bug", p => new Bug(p, 0)),
        ("Rock Crab", p => new RockCrab(p)),
        ("Stone Golem", p => new RockGolem(p, alreadySpawned: true)),
        ("Dust Sprite", p => new DustSpirit(p)),
        ("Skeleton", p => new Skeleton(p, false)),
        ("Skeleton Mage", p => new Skeleton(p, true)),
        ("Ghost", p => new Ghost(p)),
        ("Mummy", p => new Mummy(p)),
        ("Shadow Brute", p => new ShadowBrute(p)),
        ("Shadow Shaman", p => new ShadowShaman(p)),
        ("Serpent", p => new Serpent(p)),
        ("Squid Kid", p => new SquidKid(p)),
        ("Blue Squid", p => new BlueSquid(p)),
        ("Shadow Sniper", p => new Shooter(p)),
        ("Putrid Ghost", p => new Ghost(p, "Putrid Ghost")),
    };

    /// <summary>How long after you walk into the meadow the first monsters appear (ticks; 60 a second).</summary>
    private const int FirstWaveTicks = 30;

    /// <summary>How long after the last monster falls the next ones appear.</summary>
    private const int NextWaveTicks = 120;

    private readonly TestRange range;
    private readonly PerScreen<MeadowState> meadow = new(() => new MeadowState());

    private sealed class MeadowState
    {
        public bool InRange;
        public bool InMeadow;
        public int QuietTicks;
        public int Waves;
    }

    public TestTools(TestRange range) => this.range = range;

    /// <summary>The test area (for the patches: which location gets random fish).</summary>
    public TestRange Range => range;

    public void GoToPond()
    {
        if (!TestSave.IsActive)
            return;
        range.Attach();
        Game1.warpFarmer(TestRange.LocationName, range.PondSpot.X, range.PondSpot.Y, range.PondFacing);
    }

    public void GoToArena()
    {
        if (!TestSave.IsActive)
            return;
        range.Attach();
        Game1.warpFarmer(TestRange.LocationName, range.ArenaCenter.X, range.ArenaCenter.Y, 2);
    }

    public void GoToMines(int level)
    {
        if (!TestSave.IsActive)
            return;
        Game1.enterMine(Math.Clamp(level, 1, 320));
    }

    /// <summary>
    /// Once a tick: keep the meadow stocked. The meadow is everywhere in the test area well away from the
    /// water. While you're in it there are always monsters of the chosen kind (a new wave a couple of
    /// seconds after the last one falls), and when you walk back to the pond they're gone, so nothing
    /// bothers you while you fish.
    /// </summary>
    public void UpdateMeadow(TestSettings test)
    {
        MeadowState state = meadow.Value;
        GameLocation? area = range.Location;
        if (!TestSave.IsActive || area is null || !ReferenceEquals(Game1.currentLocation, area))
        {
            // Left the test area: nothing stays behind to meet you when you come back.
            if (state.InRange && area is not null)
                area.characters.RemoveWhere(npc => npc is Monster);
            state.InRange = state.InMeadow = false;
            state.QuietTicks = state.Waves = 0;
            return;
        }
        state.InRange = true;

        float toWater = range.DistanceToWater(Game1.player.Tile);
        if (state.InMeadow && toWater < TestRange.PondEdge)
        {
            state.InMeadow = false;
            area.characters.RemoveWhere(npc => npc is Monster);
        }
        else if (!state.InMeadow && toWater > TestRange.MeadowEdge)
        {
            state.InMeadow = true;
            state.QuietTicks = state.Waves = 0;
        }

        if (!state.InMeadow || !test.StockMeadow || Game1.activeClickableMenu is not null || Game1.eventUp || Game1.fadeToBlack)
        {
            state.QuietTicks = 0;
            return;
        }
        if (area.characters.Any(npc => npc is Monster))
        {
            state.QuietTicks = 0;
            return;
        }
        if (++state.QuietTicks < (state.Waves == 0 ? FirstWaveTicks : NextWaveTicks))
            return;
        state.QuietTicks = 0;
        if (SpawnMonsters(test.Monster, test.MonsterCount) > 0)
            state.Waves++;
    }

    /// <summary>Spawn monsters in a ring around you. Returns how many were placed.</summary>
    public int SpawnMonsters(string kind, int count)
    {
        if (!TestSave.IsActive)
            return 0;
        var make = MonsterKinds.FirstOrDefault(k => k.Name == kind).Create ?? MonsterKinds[0].Create;
        GameLocation location = Game1.currentLocation;
        Vector2 center = Game1.player.Tile;
        var random = Utility.CreateRandom(Game1.ticks, count);
        int placed = 0;
        for (int attempt = 0; attempt < count * 20 && placed < count; attempt++)
        {
            double angle = (placed + attempt * 0.37) / count * Math.PI * 2;
            double radius = 4 + random.NextDouble() * 2;
            var tile = new Vector2((int)Math.Round(center.X + Math.Cos(angle) * radius), (int)Math.Round(center.Y + Math.Sin(angle) * radius));
            if (!location.isTileOnMap(tile) || location.isWaterTile((int)tile.X, (int)tile.Y) || !location.CanSpawnCharacterHere(tile))
                continue;
            Monster monster = make(tile * 64f);
            monster.currentLocation = location;
            monster.focusedOnFarmers = true;
            location.characters.Add(monster);
            placed++;
        }
        if (placed > 0)
            Game1.playSound("drumkit6");
        return placed;
    }

    /// <summary>Remove every monster where you are. Returns how many.</summary>
    public int RemoveMonsters()
    {
        if (!TestSave.IsActive)
            return 0;
        return Game1.currentLocation.characters.RemoveWhere(npc => npc is Monster);
    }

    public void Heal()
    {
        if (!TestSave.IsActive)
            return;
        Game1.player.health = Game1.player.maxHealth;
        Game1.player.Stamina = Game1.player.MaxStamina;
        Game1.playSound("healSound");
    }

    /// <summary>Set a skill level directly (no level-up screens).</summary>
    public static void SetSkill(int skill, int level)
    {
        if (!TestSave.IsActive)
            return;
        Farmer player = Game1.player;
        level = Math.Clamp(level, 0, 10);
        switch (skill)
        {
            case Farmer.fishingSkill:
                player.fishingLevel.Value = level;
                break;
            case Farmer.combatSkill:
                player.combatLevel.Value = level;
                break;
            default:
                return;
        }
        player.experiencePoints[skill] = level == 0 ? 0 : Farmer.getBaseExperienceForLevel(level);
    }

    public static int GetSkill(int skill) => skill switch
    {
        Farmer.fishingSkill => Game1.player.fishingLevel.Value,
        Farmer.combatSkill => Game1.player.combatLevel.Value,
        _ => 0,
    };

    /// <summary>
    /// Every fish you reel in with the minigame, easiest first, as (qualified ID, "Name (difficulty)"). Leaves out
    /// crab-pot catches and the algae and seaweed (the rod pulls those straight in, as junk).
    /// </summary>
    public static List<(string Id, string Label, int Difficulty)> CatchableFish()
    {
        var list = new List<(string, string, int)>();
        foreach (var (id, raw) in DataLoader.Fish(Game1.content))
        {
            string[] fields = raw.Split('/');
            if (fields.Length < 3 || fields[1] == "trap" || !int.TryParse(fields[1], out int difficulty))
                continue;
            string qualified = "(O)" + id;
            var data = ItemRegistry.GetData(qualified);
            if (data is null || data.Category != StardewValley.Object.FishCategory)
                continue;
            list.Add((qualified, $"{data.DisplayName} ({difficulty})", difficulty));
        }
        return list.OrderBy(f => f.Item3).ThenBy(f => f.Item2).ToList();
    }
}
