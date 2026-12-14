using System;
using System.Collections.Generic;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;

namespace JunimotoneTestSave;

/// <summary>
/// The test save: a throwaway farm made from the mod's menu on the title screen. It's marked with a flag
/// on the player, and every test tool checks that flag, so nothing here ever touches a real farm.
/// </summary>
internal static class TestSave
{
    /// <summary>Set on the player in a test save.</summary>
    public const string FlagKey = "EnchiladaBoy.Junimotone/TestSave";

    /// <summary>Set once the test gear has been handed out.</summary>
    private const string GearKey = "EnchiladaBoy.Junimotone/TestGear";

    /// <summary>The same two flags as written before 1.7.0, when the mod was called Stardew Assist. Still honoured.</summary>
    private const string OldFlagKey = "local.StardewAssist/TestSave";
    private const string OldGearKey = "local.StardewAssist/TestGear";

    /// <summary>Whether the loaded save is a test save (and this player owns it).</summary>
    public static bool IsActive => Context.IsWorldReady && Context.IsMainPlayer
        && (Game1.player.modData.ContainsKey(FlagKey) || Game1.player.modData.ContainsKey(OldFlagKey));

    /// <summary>
    /// Start a new test save from the title screen. This is the game's own new-game path with "skip intro"
    /// (<see cref="TitleMenu.createdNewCharacter"/>), with the character screen filled in for you.
    /// </summary>
    public static void Create(TitleMenu title)
    {
        TitleMenu.subMenu = null;

        Game1.resetPlayer();
        Farmer player = Game1.player;
        player.Name = "Tester";
        player.displayName = player.Name;
        player.farmName.Value = "Assist Test";
        player.favoriteThing.Value = "Testing";
        player.isCustomized.Value = true;
        player.ConvertClothingOverrideToClothesItems();
        player.difficultyModifier = 1f;
        player.team.useSeparateWallets.Value = false;
        Game1.startingCabins = 0;
        Game1.whichFarm = 0;
        Game1.whichModFarm = null;
        Game1.spawnMonstersAtNight = false;
        Game1.multiplayerMode = 0;

        // No tutorial pop-ups, and the flag that makes this a test save.
        player.mailReceived.Add("button_tut_1");
        player.mailReceived.Add("button_tut_2");
        player.modData[FlagKey] = "1";

        title.createdNewCharacter(skipIntro: true);
    }

    /// <summary>On the first morning of a test save, hand out the test gear. Returns true if it did.</summary>
    public static bool SetUpIfNew()
    {
        if (!IsActive || Game1.player.modData.ContainsKey(GearKey) || Game1.player.modData.ContainsKey(OldGearKey))
            return false;

        Farmer player = Game1.player;
        if (player.MaxItems < 36)
            player.increaseBackpackSize(36 - player.MaxItems);
        TestTools.SetSkill(Farmer.fishingSkill, 10);
        TestTools.SetSkill(Farmer.combatSkill, 10);

        // Treasure chests only show up once you've caught more than one kind of fish.
        player.caughtFish("(O)145", 10);
        player.caughtFish("(O)142", 20);

        Fill(TestGear(), keepOld: true);
        player.modData[GearKey] = "1";
        return true;
    }

    /// <summary>Empty the backpack and hand out the gear a test save starts with.</summary>
    public static void GiveTestGear()
    {
        if (IsActive)
            Fill(TestGear(), keepOld: false);
    }

    /// <summary>Empty the backpack and hand out what a mine descent uses, with room left for what it collects.</summary>
    public static void GiveMiningKit()
    {
        if (!IsActive)
            return;
        Fill(new List<Item>
        {
            Create("(W)4"),             // Galaxy Sword
            Create("(T)IridiumPickaxe"),
            Create("(O)403", 20),       // Field Snack (cheap)
            Create("(O)196", 10),       // Salad (dearer: eaten after the snacks)
            Create("(W)0"),             // Rusty Sword, to try a weak fighter
            Create("(T)Pickaxe"),       // plain pickaxe, to try a slow miner
        }, keepOld: false);
    }

    /// <summary>Empty the backpack and hand out what the farm chores use.</summary>
    public static void GiveFarmKit()
    {
        if (!IsActive)
            return;
        Fill(new List<Item>
        {
            Create("(T)WateringCan"),
            Create("(T)Hoe"),
            Create("(W)47"),            // Scythe
            Create("(T)SteelPickaxe"),  // breaks boulders
            Create("(T)SteelAxe"),      // breaks large stumps and logs
            Create("(O)472", 40),       // Parsnip Seeds
            Create("(O)473", 10),       // Bean Starter (a trellis crop)
            Create("(O)368", 20),       // Basic Fertilizer
            Create("(O)403", 20),       // Field Snack
            Create("(T)Pickaxe"),       // plain tools, to see a field turned down
            Create("(T)Axe"),
        }, keepOld: false);
    }

    /// <summary>Toolbar: what you test with. Then tackle and bait.</summary>
    private static List<Item> TestGear()
    {
        return new List<Item>
        {
            Create("(T)IridiumRod"),
            Create("(W)4"),             // Galaxy Sword (can block)
            Create("(W)0"),             // Rusty Sword (weak, so you can watch blocks happen)
            Create("(W)23"),            // Galaxy Dagger
            Create("(W)29"),            // Galaxy Hammer
            Create("(W)33"),            // Master Slingshot
            Create("(O)390", 999),      // Stone (slingshot ammo)
            Create("(T)AdvancedIridiumRod"),
            Create("(T)FiberglassRod"),
            Create("(T)BambooPole"),
            Create("(T)TrainingRod"),
            Create("(O)685", 999),      // Bait
            Create("(O)686"),           // Spinner
            Create("(O)687"),           // Dressed Spinner
            Create("(O)691", 2),        // Barbed Hook
            Create("(O)692", 2),        // Lead Bobber
            Create("(O)693", 2),        // Treasure Hunter
            Create("(O)694", 2),        // Trap Bobber
            Create("(O)695", 2),        // Cork Bobber
            Create("(O)856"),           // Curiosity Lure
            Create("(O)877"),           // Quality Bobber
            Create("(O)SonarBobber"),
            Create("(O)703", 99),       // Magnet
            Create("(O)774", 99),       // Wild Bait
            Create("(O)908", 99),       // Magic Bait
            Create("(O)DeluxeBait", 99),
            Create("(O)ChallengeBait", 99),
        };
    }

    /// <summary>Put a set of items at the front of the backpack.</summary>
    /// <param name="keepOld">Keep what was in the backpack after them (the farm tools a new save starts with); otherwise it's thrown away.</param>
    private static void Fill(List<Item> gear, bool keepOld)
    {
        Farmer player = Game1.player;
        var old = new List<Item>();
        for (int i = 0; i < player.Items.Count; i++)
        {
            if (player.Items[i] is Item item)
                old.Add(item);
            player.Items[i] = null;
        }
        int slot = 0;
        foreach (Item item in gear)
            player.Items[slot++] = item;
        if (keepOld)
        {
            foreach (Item item in old)
            {
                if (slot < player.Items.Count)
                    player.Items[slot++] = item;
                else
                    Game1.createItemDebris(item, player.getStandingPosition(), player.FacingDirection);
            }
        }
        player.CurrentToolIndex = 0;
    }

    private static Item Create(string id, int stack = 1) => ItemRegistry.Create(id, Math.Max(1, stack));
}
