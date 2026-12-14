Junimotone for Linux
====================
(called Stardew Assist up to version 1.6.1)

Install:    open a terminal in this folder and type   bash Install.sh
Uninstall:  the same with                             bash Uninstall.sh

If your file manager runs scripts (in most, right-click > Run as a Program, or Properties > Permissions),
a double-click on Install.sh works too: it opens a terminal window for itself. These are plain scripts
that you can read in any text editor.

The installer:
- finds your game (Steam, however it was installed: the usual way, as a Flatpak or as a snap; Steam
  libraries on other drives; GOG),
- installs SMAPI, the mod loader, if you don't have it (it asks first, and downloads the official
  installer from GitHub),
- copies the mod into the game's Mods folder, keeping your settings if you're updating (also from
  Stardew Assist, whose old folder it removes),
- tells you how to start the game with mods. With SMAPI in place that's just Play in Steam, as always:
  a terminal window opens next to the game, which is SMAPI. Leave it open while you play.

The uninstaller removes everything the installer added: the mod, SMAPI (with its built-in mods, logs and
data) and the Mods folder if nothing else is in it, and it puts the game's own launcher back so the game
starts without mods again. Your saves and the game itself aren't touched. If you have other mods that
need SMAPI, it asks before removing SMAPI. To remove only this mod:
    bash Uninstall.sh --keep-smapi

If the game isn't found, it asks you for the Stardew Valley folder (drag it into the terminal window, or
type where it is). To see where that is: in Steam, right-click Stardew Valley > Manage > Browse local
files. You can also give it up front:
    bash Install.sh --game-path "/mnt/games/SteamLibrary/steamapps/common/Stardew Valley"
Uninstall.sh takes --game-path too, and both take --steam-path "<Steam folder>" if Steam isn't in one of
its usual places, and --yes to skip the questions.

In the game: F7 opens the settings menu (it works on the title screen too), F8 turns auto-fishing on
and off, F9 turns combat assist on and off, F5 starts and stops a mine descent, and F6 shows where
everyone is. The Controls tab of the menu changes the keys. Settings are saved in
Mods/Junimotone/config.json.

Fishing starts in Auto mode: make one cast and it fishes by itself. It turns you to face the best
water, lets go at full power, hooks the fish when it bites, reels it in (the fish first, then the
treasure chest, then a Perfect catch), puts the catch away and casts again. To stop it, walk away just
after a catch or click to reel the line in. It stops by itself when you're out of energy or room in your
pack. The Fishing tab's Custom mode lets you turn each of those on or off.

Combat starts in Auto mode too: hold a sword, dagger or club and it blocks and attacks for you, while
you do the walking. It blocks (sword only) at the moment a monster touches you, swings when the swing is
sure to land and nothing else can reach you before it's over, and knocks shots out of the air. A Hot
Head's bomb and a Pepper Rex's fire can't be blocked: walk away from those. The Combat tab's Custom mode
lets you turn each part on or off.

Mine descent: stand in the Mines or the Skull Cavern with a pickaxe and press F5. It walks down floor
after floor by itself: it breaks the rock that hides the ladder, fights what comes at it, mines ore and
gems near its route, eats cheap food when it's hurt or tired, and climbs out when it isn't safe to go on
(low health with nothing to eat, no energy, late, a full backpack). Hold a movement key to take over; F5,
Esc or opening a menu stops it. It can still get you killed: start it on floors your gear is good for.
The Mining tab has its settings.

Where everyone is: F6 lists every villager and other player with the place they're in. If you joined
someone else's farm, your game is only told about the area you're in, so everyone else is placed by
today's schedule and marked as such. That can be wrong on festival days and the like.

To try everything out safely there is an optional add-on, Junimotone Test Save. It is a separate download
(JunimotoneTestSave <version>.zip from the same page as this installer): unzip it into the game's Mods
folder, next to Junimotone. Then on the title screen press F7, open the Test save tab (the treasure chest)
and pick "Create test save". It makes a separate farm called "Assist Test" with every rod, bobber, bait and
weapon, a test pond and a fighting meadow, and tools to pick the fish and the monsters. You start at the
pond; walk away from it and monsters turn up (they vanish again when you walk back). Your own farms are
never changed. Uninstall.sh removes the add-on too.
