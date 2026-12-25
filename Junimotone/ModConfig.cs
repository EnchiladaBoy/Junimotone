using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Junimotone.Core;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;

namespace Junimotone;

/// <summary>Settings in <c>config.json</c> (created the first time the game runs with the mod). The in-game menu edits these.</summary>
internal sealed class ModConfig
{
    /*********
    ** Menu
    *********/
    /// <summary>Key that opens the settings menu (in game and on the title screen).</summary>
    public KeybindList MenuKey { get; set; } = KeybindList.ForSingle(SButton.F7);

    /// <summary>Key that opens the menu on the list of where everyone is.</summary>
    public KeybindList PeopleKey { get; set; } = KeybindList.ForSingle(SButton.F6);

    /// <summary>Key that opens the menu on the list of items to find. None to begin with.</summary>
    public KeybindList ItemsKey { get; set; } = new();

    /*********
    ** Fishing
    *********/
    /// <summary>Master switch for all fishing help. The fishing toggle key flips this and saves it.</summary>
    public bool AutoFishing { get; set; } = true;

    /// <summary>Key that turns auto-fishing on and off. SMAPI keybind syntax, e.g. "F8" or "LeftShift + F".</summary>
    public KeybindList FishingToggleKey { get; set; } = KeybindList.ForSingle(SButton.F8);

    /// <summary>
    /// Auto: after your first cast, fish by itself: aim, cast, hook, reel and cast again, with the fish
    /// first, then treasure, then a Perfect catch. Custom: use the six settings below instead.
    /// </summary>
    public FishingMode FishingMode { get; set; } = FishingMode.Auto;

    /// <summary>Custom mode: turn you to face the best water in reach as each cast starts.</summary>
    public bool AimCast { get; set; } = true;

    /// <summary>Custom mode: release each cast for you at the best power.</summary>
    public bool PerfectCast { get; set; } = true;

    /// <summary>Custom mode: hook the fish for you when it bites.</summary>
    public bool AutoHook { get; set; } = true;

    /// <summary>Custom mode: play the reeling minigame for you.</summary>
    public bool AutoReel { get; set; } = true;

    /// <summary>
    /// Custom mode: what comes after landing the fish. Always = treasure, then a Perfect catch;
    /// KeepPerfect = a Perfect catch, then treasure; Off = ignore treasure.
    /// </summary>
    public TreasureMode Treasure { get; set; } = TreasureMode.Always;

    /// <summary>
    /// Custom mode: after your own first cast, keep going by itself (put the catch away, take the treasure,
    /// cast again) until you take over or it runs out of energy or room.
    /// </summary>
    public bool KeepFishing { get; set; } = true;

    /// <summary>While it keeps fishing by itself: eat food from the backpack when energy runs low. Never what comes out of the water.</summary>
    public bool FishingEatFood { get; set; } = true;

    /// <summary>Eat when energy is under this.</summary>
    public int FishingEatEnergy { get; set; } = 30;

    /// <summary>Never eat food that sells for more than this.</summary>
    public int FishingFoodPriceCap { get; set; } = 300;

    /// <summary>
    /// Set while the festival helper is fishing a contest for you: every part of the fishing help is on then,
    /// whatever the Fishing tab says (as blocking and attacking are during a mine descent).
    /// </summary>
    [JsonIgnore]
    public static bool ContestFishing
    {
        get => contestFishing.Value;
        set => contestFishing.Value = value;
    }

    /// <summary>(Each player on a split screen plays their own contest.)</summary>
    private static readonly PerScreen<bool> contestFishing = new();

    /// <summary>
    /// Set while the festival helper fishes a contest where only the number of fish counts (the Festival of
    /// Ice's): casts are then the quickest that reach water, not the ones that reach the best water.
    /// </summary>
    [JsonIgnore]
    public static bool ContestQuickCasts
    {
        get => contestQuickCasts.Value;
        set => contestQuickCasts.Value = value;
    }

    private static readonly PerScreen<bool> contestQuickCasts = new();

    /// <summary>Set while an errand is fishing for something: every part of the fishing help is on then too, with the player's own choice about treasure.</summary>
    [JsonIgnore]
    public static bool ErrandFishing
    {
        get => errandFishing.Value;
        set => errandFishing.Value = value;
    }

    private static readonly PerScreen<bool> errandFishing = new();

    /// <summary>Whether you're turned to face the best water as a cast starts right now.</summary>
    [JsonIgnore]
    public bool AimsForYou => ContestFishing || ErrandFishing || (AutoFishing && (FishingMode == FishingMode.Auto || AimCast));

    /// <summary>Whether casts are released for you right now.</summary>
    [JsonIgnore]
    public bool CastsForYou => ContestFishing || ErrandFishing || (AutoFishing && (FishingMode == FishingMode.Auto || PerfectCast));

    /// <summary>Whether bites are hooked for you right now.</summary>
    [JsonIgnore]
    public bool HooksForYou => ContestFishing || ErrandFishing || (AutoFishing && (FishingMode == FishingMode.Auto || AutoHook));

    /// <summary>Whether the reeling minigame is played for you right now.</summary>
    [JsonIgnore]
    public bool ReelsForYou => ContestFishing || ErrandFishing || (AutoFishing && (FishingMode == FishingMode.Auto || AutoReel));

    /// <summary>Whether fishing carries on by itself after your first cast right now.</summary>
    [JsonIgnore]
    public bool KeepsFishing => ContestFishing || ErrandFishing || (AutoFishing && (FishingMode == FishingMode.Auto || KeepFishing));

    /// <summary>
    /// The treasure priority in use right now (Auto mode always puts treasure before a Perfect catch; a
    /// contest puts the Perfect catch first, which is what the fair's fishing booth scores).
    /// </summary>
    [JsonIgnore]
    public TreasureMode TreasureInUse => ContestFishing ? TreasureMode.KeepPerfect : FishingMode == FishingMode.Auto ? TreasureMode.Always : Treasure;

    /// <summary>Setting from version 1.1 and earlier, read once and replaced by <see cref="Treasure"/>.</summary>
    [Obsolete("Replaced by Treasure.")]
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public bool? CollectTreasure { get; set; }

    /*********
    ** Combat
    *********/
    /// <summary>Master switch for all combat help. The combat toggle key flips this and saves it.</summary>
    public bool CombatAssist { get; set; } = true;

    /// <summary>Key that turns combat help on and off.</summary>
    public KeybindList CombatToggleKey { get; set; } = KeybindList.ForSingle(SButton.F9);

    /// <summary>
    /// Auto: block, swing, knock shots away and aim, all for you. You do the walking. Custom: use the five
    /// settings below instead.
    /// </summary>
    public CombatMode CombatMode { get; set; } = CombatMode.Auto;

    /// <summary>Custom mode: with a sword, block the moment a monster touches you.</summary>
    public bool AutoBlock { get; set; } = true;

    /// <summary>Custom mode: with a melee weapon, swing when the swing is sure to reach a monster.</summary>
    public bool AutoAttack { get; set; } = true;

    /// <summary>Custom mode: also swing at shots that are about to hit you (a swing destroys most of them).</summary>
    public bool SwatShots { get; set; } = true;

    /// <summary>Custom mode: when you swing, turn toward the monster your swing can hit.</summary>
    public bool MeleeAimbot { get; set; } = true;

    /// <summary>Custom mode: when you draw the slingshot, aim at the monster nearest your aim, leading moving targets.</summary>
    public bool SlingshotAimbot { get; set; } = true;

    /// <summary>Whether the mod has the farmer in its hands somewhere there are monsters: it fights then, whatever these settings say.</summary>
    private static bool FightsForYou => global::Junimotone.Mining.MinePilot.ActiveHere || global::Junimotone.Homing.HomePilot.GoingHere || global::Junimotone.Foraging.ForagePilot.FightingHere;

    /// <summary>Whether any combat help is running right now (a mine descent, the way home, or foraging among monsters fights whatever these settings say).</summary>
    [JsonIgnore]
    public bool CombatRunning => CombatAssist || FightsForYou;

    /// <summary>Whether blocks are made for you right now.</summary>
    [JsonIgnore]
    public bool BlocksForYou => (CombatAssist && (CombatMode == CombatMode.Auto || AutoBlock)) || FightsForYou;

    /// <summary>Whether swings are made for you right now.</summary>
    [JsonIgnore]
    public bool AttacksForYou => ((CombatAssist && (CombatMode == CombatMode.Auto || AutoAttack)) || FightsForYou)
        && !global::Junimotone.Mining.MinePilot.HoldingFireHere;

    /// <summary>Whether shots about to hit you are swung at right now.</summary>
    [JsonIgnore]
    public bool SwatsForYou => (CombatAssist && (CombatMode == CombatMode.Auto || (AutoAttack && SwatShots))) || FightsForYou;

    /// <summary>Whether your own swings are turned toward a monster right now.</summary>
    [JsonIgnore]
    public bool AimsSwingsForYou => CombatAssist && (CombatMode == CombatMode.Auto || MeleeAimbot);

    /// <summary>Whether the slingshot is aimed for you right now.</summary>
    [JsonIgnore]
    public bool AimsSlingshotForYou => CombatAssist && (CombatMode == CombatMode.Auto || SlingshotAimbot);

    /// <summary>Slingshot lock-on range, in tiles.</summary>
    public int SlingshotRange { get; set; } = 10;

    /// <summary>How far off your aim (in degrees) a monster can be and still get locked on to.</summary>
    public int SlingshotLockAngle { get; set; } = 60;

    /*********
    ** Mine descent
    *********/
    /// <summary>Key that starts and stops a mine descent.</summary>
    public KeybindList MineKey { get; set; } = KeybindList.ForSingle(SButton.F5);

    /// <summary>What a mine descent does and when it gives up.</summary>
    public MiningSettings Mining { get; set; } = new();

    /*********
    ** Farming
    *********/
    /// <summary>Key that starts and stops farm chores.</summary>
    public KeybindList FarmKey { get; set; } = KeybindList.ForSingle(SButton.F10);

    /// <summary>What farm chores do and when they stop.</summary>
    public FarmingSettings Farming { get; set; } = new();

    /*********
    ** Foraging
    *********/
    /// <summary>Key that starts and stops foraging.</summary>
    public KeybindList ForageKey { get; set; } = KeybindList.ForSingle(SButton.F2);

    /// <summary>What foraging picks up and where.</summary>
    public ForagingSettings Foraging { get; set; } = new();

    /*********
    ** Quests
    *********/
    /// <summary>Key that starts and stops doing the quests in the journal.</summary>
    public KeybindList QuestKey { get; set; } = KeybindList.ForSingle(SButton.F1);

    /*********
    ** Festivals
    *********/
    /// <summary>Which of the festivals' contests are played for you.</summary>
    public FestivalSettings Festivals { get; set; } = new();

    /*********
    ** Home in time
    *********/
    /// <summary>Key that sends the farmer home now, or keeps them out when the safeguard is about to.</summary>
    public KeybindList HomeKey { get; set; } = KeybindList.ForSingle(SButton.F3);

    /// <summary>The safeguard that has the farmer home before 2am.</summary>
    public HomeSettings Home { get; set; } = new();

    /*********
    ** Where everyone is
    *********/
    /// <summary>The order of the list of where everyone is.</summary>
    public PeopleOrder PeopleOrder { get; set; } = PeopleOrder.Name;

    /// <summary>Bring old settings forward and keep values in range. Returns true if anything changed.</summary>
    public bool Normalize()
    {
        bool changed = false;
#pragma warning disable CS0618 // reading the old setting is the point
        if (CollectTreasure is not null)
        {
            // Someone who had turned chests off keeps that choice (Auto mode would go for them).
            if (CollectTreasure == false)
            {
                Treasure = TreasureMode.Off;
                FishingMode = FishingMode.Custom;
            }
            CollectTreasure = null;
            changed = true;
        }
#pragma warning restore CS0618
        if (!Enum.IsDefined(Treasure))
        {
            Treasure = TreasureMode.Always;
            changed = true;
        }
        if (!Enum.IsDefined(FishingMode))
        {
            FishingMode = FishingMode.Auto;
            changed = true;
        }
        if (!Enum.IsDefined(CombatMode))
        {
            CombatMode = CombatMode.Auto;
            changed = true;
        }

        changed |= Clamp(FishingEatEnergy, 5, 150, v => FishingEatEnergy = v);
        changed |= Clamp(FishingFoodPriceCap, 0, 2000, v => FishingFoodPriceCap = v);
        changed |= Clamp(SlingshotRange, 3, 20, v => SlingshotRange = v);
        changed |= Clamp(SlingshotLockAngle, 15, 180, v => SlingshotLockAngle = v);
        if (!Enum.IsDefined(PeopleOrder))
        {
            PeopleOrder = PeopleOrder.Name;
            changed = true;
        }
        Home ??= new HomeSettings();
        changed |= Clamp(Home.SpareMinutes, HomeSettings.LeastSpare, HomeSettings.MostSpare, v => Home.SpareMinutes = v);
        Mining ??= new MiningSettings();
        if (!Enum.IsDefined(Mining.EachFloor))
        {
            Mining.EachFloor = EachFloor.GoDown;
            changed = true;
        }
        changed |= Clamp(Mining.StopAtFloor, 0, 1000, v => Mining.StopAtFloor = v);
        changed |= Clamp(Mining.DetourTiles, 0, 60, v => Mining.DetourTiles = v);
        changed |= Clamp(Mining.FoodPriceCap, 0, 2000, v => Mining.FoodPriceCap = v);
        changed |= Clamp(Mining.EatHealthPercent, 10, 90, v => Mining.EatHealthPercent = v);
        changed |= Clamp(Mining.LeaveHealthPercent, 5, 80, v => Mining.LeaveHealthPercent = v);
        changed |= Clamp(Mining.EatEnergy, 5, 150, v => Mining.EatEnergy = v);
        changed |= Clamp(Mining.LeaveEnergy, 0, 100, v => Mining.LeaveEnergy = v);
        changed |= Clamp(Mining.LeaveByTime, 0, 2550, v => Mining.LeaveByTime = v);
        Festivals ??= new FestivalSettings();
        Farming ??= new FarmingSettings();
        changed |= Clamp(Farming.FoodPriceCap, 0, 2000, v => Farming.FoodPriceCap = v);
        changed |= Clamp(Farming.EatEnergy, 5, 150, v => Farming.EatEnergy = v);
        changed |= Clamp(Farming.StopEnergy, 0, 100, v => Farming.StopEnergy = v);
        changed |= Clamp(Farming.StopByTime, 0, 2550, v => Farming.StopByTime = v);
        Foraging ??= new ForagingSettings();
        Foraging.LeaveAlone ??= new();
        ForageKey ??= KeybindList.ForSingle(SButton.F2);
        QuestKey ??= KeybindList.ForSingle(SButton.F1);
        FarmKey ??= KeybindList.ForSingle(SButton.F10);
        MenuKey ??= KeybindList.ForSingle(SButton.F7);
        PeopleKey ??= KeybindList.ForSingle(SButton.F6);
        ItemsKey ??= new KeybindList();
        HomeKey ??= KeybindList.ForSingle(SButton.F3);
        MineKey ??= KeybindList.ForSingle(SButton.F5);
        FishingToggleKey ??= KeybindList.ForSingle(SButton.F8);
        CombatToggleKey ??= KeybindList.ForSingle(SButton.F9);
        return changed;
    }

    private static bool Clamp(int value, int min, int max, Action<int> set)
    {
        int clamped = Math.Clamp(value, min, max);
        if (clamped == value)
            return false;
        set(clamped);
        return true;
    }
}

/// <summary>How much of fishing the mod does.</summary>
internal enum FishingMode
{
    /// <summary>Everything, cast after cast: aimed, perfect casts, hooking, reeling; the fish first, then treasure, then a Perfect catch.</summary>
    Auto,

    /// <summary>Whatever the separate settings say.</summary>
    Custom,
}

/// <summary>How much of fighting the mod does.</summary>
internal enum CombatMode
{
    /// <summary>Everything: blocking, swinging, knocking shots away, and aim.</summary>
    Auto,

    /// <summary>Whatever the separate settings say.</summary>
    Custom,
}

/// <summary>How the list of where everyone is gets sorted.</summary>
internal enum PeopleOrder
{
    /// <summary>By name.</summary>
    Name,

    /// <summary>By the place they're in.</summary>
    Place,
}

/// <summary>What a mine descent does on each floor before it goes down.</summary>
internal enum EachFloor
{
    /// <summary>Head for the way down, collecting only what's near the route.</summary>
    GoDown,

    /// <summary>Collect everything that's wanted on the floor first, then go down.</summary>
    ClearIt,
}

/// <summary>Settings for a mine descent.</summary>
internal sealed class MiningSettings
{
    /// <summary>Go straight down, or clear each floor of what's wanted first.</summary>
    public EachFloor EachFloor { get; set; } = EachFloor.GoDown;

    /// <summary>Stop on reaching this floor (0 = keep going: to floor 120 in the Mines, without end in the Skull Cavern).</summary>
    public int StopAtFloor { get; set; }

    /// <summary>Work out which rock hides the ladder (the game fixes each rock's roll for the day) and go for it.</summary>
    public bool KnowLadderRock { get; set; } = true;

    /// <summary>Mine copper, iron, gold, iridium, radioactive and coal nodes.</summary>
    public bool MineOre { get; set; } = true;

    /// <summary>Mine gem nodes and mystic stones.</summary>
    public bool MineGems { get; set; } = true;

    /// <summary>Mine geode nodes.</summary>
    public bool MineGeodes { get; set; } = true;

    /// <summary>Break barrels and crates.</summary>
    public bool MineBarrels { get; set; } = true;

    /// <summary>Open the reward chests (floors 10, 20 and so on, and treasure rooms) and empty the coal carts, however far out of the way.</summary>
    public bool OpenChests { get; set; } = true;

    /// <summary>Walk over what monsters and rocks drop, and pick up quartz, mushrooms and the like.</summary>
    public bool PickUpItems { get; set; } = true;

    /// <summary>How far out of the way (in tiles of walking and work) it goes for something to collect.</summary>
    public int DetourTiles { get; set; } = 30;

    /// <summary>Jump down holes in the Skull Cavern (several floors at once, at the cost of some health).</summary>
    public bool JumpDownHoles { get; set; } = true;

    /// <summary>Go after every monster on the floor rather than only the ones that come at you.</summary>
    public bool HuntMonsters { get; set; }

    /// <summary>Eat food from the backpack when health or energy runs low.</summary>
    public bool EatFood { get; set; } = true;

    /// <summary>Never eat food that sells for more than this.</summary>
    public int FoodPriceCap { get; set; } = 300;

    /// <summary>Eat when health is under this share of full (percent).</summary>
    public int EatHealthPercent { get; set; } = 50;

    /// <summary>Leave when health is under this share of full and there's nothing to eat (percent).</summary>
    public int LeaveHealthPercent { get; set; } = 30;

    /// <summary>Eat when energy is under this.</summary>
    public int EatEnergy { get; set; } = 30;

    /// <summary>Leave when energy is under this and there's nothing to eat.</summary>
    public int LeaveEnergy { get; set; } = 15;

    /// <summary>Leave once the clock reaches this (2400 = midnight; 0 = never).</summary>
    public int LeaveByTime { get; set; } = 2400;

    /// <summary>Leave when the backpack has no empty slot and nothing that's mined around here stacks on what's in it (otherwise keep going down).</summary>
    public bool LeaveWhenFull { get; set; } = true;

    public MiningSettings Copy() => (MiningSettings)MemberwiseClone();
}

/// <summary>Settings for farm chores.</summary>
internal sealed class FarmingSettings
{
    /// <summary>Do the whole farm: when the place the player is in is done, go on to every other one that has something to do.</summary>
    public bool WholeFarm { get; set; } = true;

    /// <summary>Clear what stands in the way inside the fields you've marked (weeds, rocks, trees, stumps: whatever your tools can break).</summary>
    public bool Clear { get; set; } = true;

    /// <summary>Hoe new ground inside the fields you've marked, as much as the seeds left over need.</summary>
    public bool Till { get; set; } = true;

    /// <summary>Plant the seeds in the backpack in empty tilled soil.</summary>
    public bool Plant { get; set; } = true;

    /// <summary>Water crops that need it.</summary>
    public bool Water { get; set; } = true;

    /// <summary>Pick ripe crops.</summary>
    public bool Harvest { get; set; } = true;

    /// <summary>Put fertilizer from the backpack down before planting.</summary>
    public bool Fertilize { get; set; } = true;

    /// <summary>Which kind of fertilizer to use first.</summary>
    public Core.FertilizerFirst FertilizerFirst { get; set; } = Core.FertilizerFirst.Best;

    /// <summary>What fertilizer is left over goes on crops that are growing already, where it still helps them.</summary>
    public bool FertilizeGrowing { get; set; } = true;

    /// <summary>Put the sprinklers in the backpack where they water the most of the marked fields.</summary>
    public bool PlaceSprinklers { get; set; } = true;

    /// <summary>Put the scarecrows in the backpack where they guard the most of the marked fields.</summary>
    public bool PlaceScarecrows { get; set; } = true;

    /// <summary>Pick up what lies on the player's own ground (forage, truffles, eggs), and dig up the spots with something buried.</summary>
    public bool Gather { get; set; } = true;

    /// <summary>Take what's finished out of machines, tappers, bee houses and crab pots.</summary>
    public bool Machines { get; set; } = true;

    /// <summary>Shake the fruit off fruit trees, and pick tea bushes.</summary>
    public bool FruitTrees { get; set; } = true;

    /// <summary>Pet, milk and shear the animals here, and fill their trough with hay.</summary>
    public bool Animals { get; set; } = true;

    /// <summary>When the work is short of something a chest here has (a tool, seeds, fertilizer), offer to fetch it. It always asks first.</summary>
    public bool UseChests { get; set; } = true;

    /// <summary>Leave ripe flowers standing (for the bees).</summary>
    public bool LeaveFlowers { get; set; }

    /// <summary>Show the marked fields' outlines while the chores are being done.</summary>
    public bool ShowFields { get; set; } = true;

    /// <summary>Eat food from the backpack when energy runs low.</summary>
    public bool EatFood { get; set; } = true;

    /// <summary>Never eat food that sells for more than this.</summary>
    public int FoodPriceCap { get; set; } = 300;

    /// <summary>Eat when energy is under this.</summary>
    public int EatEnergy { get; set; } = 30;

    /// <summary>Stop when energy is under this and there's nothing to eat.</summary>
    public int StopEnergy { get; set; } = 15;

    /// <summary>Stop once the clock reaches this (2400 = midnight; 0 = never).</summary>
    public int StopByTime { get; set; } = 2400;
}

/// <summary>Settings for foraging.</summary>
internal sealed class ForagingSettings
{
    /// <summary>Go round every place there's a way to; otherwise only the one the player is in.</summary>
    public bool Everywhere { get; set; } = true;

    /// <summary>Shake the salmonberries and blackberries off the bushes.</summary>
    public bool Berries { get; set; } = true;

    /// <summary>With a hoe in the backpack, dig up the spots where something's buried.</summary>
    public bool Dig { get; set; } = true;

    /// <summary>What isn't picked up, by the game's ids: "(O)18" is a daffodil.</summary>
    public SortedSet<string> LeaveAlone { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>Settings for the safeguard that has the farmer home before 2am.</summary>
internal sealed class HomeSettings
{
    public const int LeastSpare = 10, MostSpare = 240;

    /// <summary>Late in the day, work out how long the way home is, and set off in time to be there before 2am.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>How many minutes on the clock to have left before 2am once home.</summary>
    public int SpareMinutes { get; set; } = 30;

    /// <summary>When walking would be too late, use up a Warp Totem: Farm if there's one in the backpack.</summary>
    public bool UseTotem { get; set; } = true;

    /// <summary>Once home, also go to bed, which ends the day.</summary>
    public bool GoToBed { get; set; }
}

/// <summary>Settings for the festival helper.</summary>
internal sealed class FestivalSettings
{
    /// <summary>Egg Festival: when the egg hunt begins, hunt the eggs for you.</summary>
    public bool EggHunt { get; set; } = true;

    /// <summary>Festival of Ice: when the fishing contest begins, walk to a hole in the ice and fish for you.</summary>
    public bool IceFishing { get; set; } = true;

    /// <summary>Stardew Valley Fair: fish the fishing booth's game for you.</summary>
    public bool FairFishing { get; set; } = true;

    /// <summary>Stardew Valley Fair: time the strength test's hammer for you.</summary>
    public bool StrengthTest { get; set; } = true;

    /// <summary>Show a bar with a button when there's a contest the helper could play and isn't (the maze at Spirit's Eve, or one you stopped).</summary>
    public bool ShowButton { get; set; } = true;
}
