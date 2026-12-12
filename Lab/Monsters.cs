using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Monsters;

namespace StardewAssistLab;

/// <summary>Every kind of monster the lab can spawn, made with the game's own constructors.</summary>
internal static class Monsters
{
    public static readonly Dictionary<string, Func<Vector2, Monster>> Kinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Green Slime"] = p => new GreenSlime(p, 0),
        ["Frost Jelly"] = p => new GreenSlime(p, 40),
        ["Red Sludge"] = p => new GreenSlime(p, 80),
        ["Purple Sludge"] = p => new GreenSlime(p, 121),
        ["Tiger Slime"] = p => { var s = new GreenSlime(p, 0); s.makeTigerSlime(); return s; },
        ["Big Slime"] = p => new BigSlime(p, 0),
        ["Big Frost Slime"] = p => new BigSlime(p, 40),
        ["Big Red Slime"] = p => new BigSlime(p, 80),
        ["Big Purple Slime"] = p => new BigSlime(p, 121),
        ["Bat"] = p => new Bat(p, 0),
        ["Frost Bat"] = p => new Bat(p, 40),
        ["Lava Bat"] = p => new Bat(p, 80),
        ["Iridium Bat"] = p => new Bat(p, 171),
        ["Haunted Skull"] = p => new Bat(p, 77377),
        ["Magma Sprite"] = p => new Bat(p, -555),
        ["Magma Sparker"] = p => new Bat(p, -556),
        ["Cave Fly"] = p => new Fly(p, false),
        ["Mutant Fly"] = p => new Fly(p, true),
        ["Grub"] = p => new Grub(p, false),
        ["Mutant Grub"] = p => new Grub(p, true),
        ["Bug"] = p => new Bug(p, 0),
        ["Armored Bug"] = p => new Bug(p, 121),
        ["Assassin Bug"] = p => new Bug(p, 0, "Assassin Bug"),
        ["Rock Crab"] = p => new RockCrab(p),
        ["Lava Crab"] = p => new RockCrab(p, "Lava Crab"),
        ["Iridium Crab"] = p => new RockCrab(p, "Iridium Crab"),
        ["Truffle Crab"] = p => new RockCrab(p, "Truffle Crab"),
        ["False Magma Cap"] = p => new RockCrab(p, "False Magma Cap"),
        ["Stone Golem"] = p => new RockGolem(p, alreadySpawned: true),
        ["Wilderness Golem"] = p => new RockGolem(p, 10),
        ["Dust Sprite"] = p => new DustSpirit(p),
        ["Skeleton"] = p => new Skeleton(p, false),
        ["Skeleton Mage"] = p => new Skeleton(p, true),
        ["Ghost"] = p => new Ghost(p),
        ["Carbon Ghost"] = p => new Ghost(p, "Carbon Ghost"),
        ["Putrid Ghost"] = p => new Ghost(p, "Putrid Ghost"),
        ["Mummy"] = p => new Mummy(p),
        ["Shadow Brute"] = p => new ShadowBrute(p),
        ["Shadow Shaman"] = p => new ShadowShaman(p),
        ["Shadow Sniper"] = p => new Shooter(p),
        ["Serpent"] = p => new Serpent(p),
        ["Royal Serpent"] = p => new Serpent(p, "Royal Serpent"),
        ["Squid Kid"] = p => new SquidKid(p),
        ["Blue Squid"] = p => new BlueSquid(p),
        ["Metal Head"] = p => new MetalHead(p, 80),
        ["Hot Head"] = p => new HotHead(p),
        ["Dwarvish Sentry"] = p => new DwarvishSentry(p),
        ["Spider"] = p => new Leaper(p),
        ["Pepper Rex"] = p => new DinoMonster(p),
        ["Spiker"] = p => new Spiker(p, 0),
        ["Duggy"] = p => new Duggy(p),
        ["Magma Duggy"] = p => new Duggy(p, true),
        ["Lava Lurk"] = p => new LavaLurk(p),
        ["Angry Roger"] = p => new AngryRoger(p),
    };
}
