using System.Collections.Generic;

namespace JunimotoneLab;

/// <summary>The list of fights to run, read from the JSON file named by ASSIST_LAB_PLAN.</summary>
internal sealed class Plan
{
    /// <summary>Where to write one JSON line per finished scenario.</summary>
    public string Out { get; set; } = "";

    /// <summary>Where to write the tick-by-tick lead-up to hits (empty for none).</summary>
    public string Trace { get; set; } = "";

    /// <summary>Game updates per frame (1 = normal speed; up to 30).</summary>
    public int Speed { get; set; } = 8;

    /// <summary>
    /// Instead of making a test save, join a co-op farm at this address as a farmhand (the lab's host copy,
    /// which has no Junimotone). Everything then runs on a farmhand's game.
    /// </summary>
    public string Join { get; set; } = "";

    /// <summary>Foraging in co-op: the file by which the host's game is asked to have things grow, and to say what's left of them.</summary>
    public string WildFile { get; set; } = "";

    /// <summary>For a farmhand's way-home scenarios: a file in which the host's lab is asked to set its clock ("2310 2400": the time, and how far into its ten minutes).</summary>
    public string ClockFile { get; set; } = "";

    /// <summary>How long after joining the first scenario starts (ticks). Short, to see what a farmhand's game makes of a world that's still arriving.</summary>
    public int JoinWait { get; set; } = 120;

    /// <summary>Draw one frame in this many (drawing is the slow part without a graphics card).</summary>
    public int DrawEvery { get; set; } = 30;

    /// <summary>Also check the mod's predictions of monster movement against what happens (see <see cref="Checker"/>).</summary>
    public bool CheckForesight { get; set; }

    /// <summary>How many hits per scenario get their lead-up written to the trace file.</summary>
    public int TraceHits { get; set; } = 3;

    /// <summary>Settings applied to the mod before every scenario (property name to value).</summary>
    public Dictionary<string, string> Config { get; set; } = new();

    public List<Scenario> Scenarios { get; set; } = new();

    /// <summary>Menu cases to run on the title screen, before the test save is made.</summary>
    public List<Scenario> Title { get; set; } = new();
}

internal sealed class Scenario
{
    public string Name { get; set; } = "";

    /// <summary>A name from <see cref="Monsters.Kinds"/>. Several kinds can be mixed with "+", e.g. "Bat+Skeleton".</summary>
    public string Monster { get; set; } = "Green Slime";

    /// <summary>How many monsters are kept alive at once.</summary>
    public int Count { get; set; } = 1;

    /// <summary>Qualified item ID of the weapon to hold, e.g. (W)4 for the Galaxy Sword.</summary>
    public string Weapon { get; set; } = "(W)4";

    /// <summary>How long to fight, in game ticks (60 a second).</summary>
    public int Ticks { get; set; } = 3600;

    /// <summary>What the player's feet do: still, strafe, circle, advance, retreat or wander.</summary>
    public string Move { get; set; } = "still";

    /// <summary>Monsters appear between these distances (tiles).</summary>
    public float MinRadius { get; set; } = 4f;
    public float MaxRadius { get; set; } = 6f;

    /// <summary>Replace monsters as they die, so the pressure stays the same for the whole fight.</summary>
    public bool Respawn { get; set; } = true;

    /// <summary>Settings for this scenario only (on top of the plan's).</summary>
    public Dictionary<string, string> Config { get; set; } = new();

    public int Seed { get; set; } = 1;

    /// <summary>Sleep, quit to the title and load the save again first, so that the case starts with nowhere been to yet.</summary>
    public bool Loaded { get; set; }

    /// <summary>Items: only see whether it finds a way there, and stop as soon as it sets off. (The save needn't be loaded again for the next of these from the same place.)</summary>
    public bool RouteOnly { get; set; }

    /// <summary>With <see cref="Loaded"/>: mail the farmer has had (what's been repaired goes by that).</summary>
    public List<string> Mail { get; set; } = new();

    /// <summary>Mine floor to fight on (0 = the test meadow). For a descent: the floor it starts on (121 and up is the Skull Cavern).</summary>
    public int MineLevel { get; set; }

    /// <summary>
    /// "fight" (the default), "descent": hand the player to the mod's mine descent and watch, or "fishing":
    /// make one cast at the test pond and count what the mod catches by itself.
    /// </summary>
    public string Kind { get; set; } = "fight";

    /// <summary>
    /// Farming: the ground to build, one string per row and one character per tile (see <c>Lab/Farming.cs</c>
    /// for the letters: <c>.</c> bare ground, <c>e</c> empty soil, <c>u</c> a thirsty crop, <c>R</c> a ripe one...).
    /// </summary>
    public List<string> Plot { get; set; } = new();

    /// <summary>Farming: the fields to mark, each "x,y,width,height" counted from the plot's top-left tile.</summary>
    public List<string> Fields { get; set; } = new();

    /// <summary>
    /// Farming: mark the fields the way the player does instead, in marking mode, by calling what the mod
    /// does for each thing a player does (no real button is pressed: see <see cref="Mouse"/> for that):
    /// "drag:x1,y1,x2,y2" (held on one tile, let go on another), "click:x,y", "remove:x,y" (the action
    /// button on a tile), "bar:Label" (a button on the bar), "cancel" (Esc), "key" (the farming key), in
    /// order, with tiles counted from the plot's top-left one.
    /// </summary>
    public List<string> Mark { get; set; } = new();

    /// <summary>Farming: the marking steps mark an area to clear once (Farming tab > Clear an area), not fields.</summary>
    public bool ClearMode { get; set; }

    /// <summary>Farming: start a clear-only run on this area ("x,y,width,height" from the plot's top-left tile) in place of the chores.</summary>
    public string Clear { get; set; } = "";

    /// <summary>
    /// Farming: mark with a real mouse and keyboard, on the lab's display (see <c>Lab/Mouse.cs</c> for the
    /// steps: "drag:x1,y1,x2,y2", "click:x,y", "rclick:x,y", "ctrl:x1,y1,x2,y2", "button:Label", "key:F10").
    /// </summary>
    public List<string> Mouse { get; set; } = new();

    /// <summary>Farming: move the real pointer by putting it there outright, not by moving it as a hand does.</summary>
    public bool Warp { get; set; }

    /// <summary>Farming: don't start the chores after marking; just write down what was marked.</summary>
    public bool NoStart { get; set; }

    /// <summary>Farming: the tools in the backpack, by name, with an upgrade level if not the basic one ("can,hoe,scythe,pickaxe2,axe1").</summary>
    public string Tools { get; set; } = "can,hoe,scythe,pickaxe,axe";

    /// <summary>Farming: what else is in the backpack, as "id*count" separated by commas (seeds, fertilizer, food).</summary>
    public string Give { get; set; } = "";

    /// <summary>Farming: play it as someone on a controller (the game's controller settings on, so the pointer is hidden).</summary>
    public bool Pad { get; set; }

    /// <summary>
    /// Farming: chests with things in them, each as "x,y:id*count,id*count" with the tile counted from the
    /// plot's top-left one ("big" or "junimo" after the tile, as "x,y,big:...", for those kinds of chest).
    /// </summary>
    public List<string> Chests { get; set; } = new();

    /// <summary>
    /// Farming: what to do when the mod asks about the chests, in order: "tick:Name" and "untick:Name" click a
    /// line, "take" and "without" click a button, "enter" and "esc" press the key,
    /// "pad:down" (or up, left, right) and "pad:A" are a controller, "pad:end" is down as far as the last line of all. Empty: nothing (the run
    /// ends at its time limit with the question still up).
    /// </summary>
    public List<string> Answer { get; set; } = new();

    /// <summary>Farming: when the chores are over, press the farming key again, and answer with these steps if it asks again.</summary>
    public bool Again { get; set; }
    public List<string> AnswerAgain { get; set; } = new();

    /// <summary>Descent: big boulders on every open tile round the floor's reward chest or coal cart, so there's no way to it but through one.</summary>
    public bool ShutIn { get; set; }

    /// <summary>
    /// Farming: the whole farm cleared of what it's strewn with first. (A new farm is strewn differently every
    /// time, and about one in seven has the pond walled off from the test plot.)
    /// </summary>
    public bool Open { get; set; }

    /// <summary>Farming: do it inside a building of this type ("Big Barn", "Big Coop"), with the plot's top-left tile at <see cref="HouseTile"/>.</summary>
    public string House { get; set; } = "";
    public string HouseTile { get; set; } = "5,7";

    /// <summary>Farming: other places of the farm with things to do in them, for a run that goes round all of it.</summary>
    public List<ElsewherePlan> Elsewhere { get; set; } = new();

    /// <summary>Farming: where the farmer starts, if it isn't by the plot: "bed", or one of the places in <see cref="Elsewhere"/> by its name or building type.</summary>
    public string StartIn { get; set; } = "";

    /// <summary>Farming: animals, each as "White Cow@x,y:ready" from the plot's top-left tile ("ready" = has milk or wool, "petted", "baby", "here" = on the very tile the farmer starts on; "Cat" and "Dog" too).</summary>
    public List<string> Animals { get; set; } = new();

    /// <summary>Farming: how much hay is in the silo (-1 = leave it).</summary>
    public int Hay { get; set; } = -1;

    /// <summary>Farming: the farmer is a level 10 farmer who chose Agriculturist.</summary>
    public bool Agriculturist { get; set; }

    /// <summary>Farming: the day of the month (0 = leave it as it is).</summary>
    public int FarmDay { get; set; }

    /// <summary>Farming: something that happens to the chests: "empty" (someone empties them once the question is answered), "lock" (someone else has them open), "shut" (the player closes the first one while it's being emptied).</summary>
    public string ChestTrouble { get; set; } = "";

    /// <summary>Farming: how much water is in the can at the start (-1 = full).</summary>
    public int CanWater { get; set; } = -1;

    /// <summary>Farming: put a fence round the plot and the farmer, so nothing outside it (water, for one) can be walked to.</summary>
    public bool Fence { get; set; }

    /// <summary>Farming: how many tiles of ground are cleared all round the plot (2, or more for trees, which lay their wood out to one side).</summary>
    public int Margin { get; set; } = 2;

    /// <summary>Farming: build the plot on ground that can't be dug (to see that it's never hoed).</summary>
    public bool Undiggable { get; set; }

    /// <summary>Festival: which one, by the game's name for it ("spring13" the Egg Festival, "fall16" the fair, "fall27" Spirit's Eve, "winter8" the Festival of Ice).</summary>
    public string Festival { get; set; } = "";

    /// <summary>Festival: the year it's held in (Spirit's Eve hides a different prize in even years).</summary>
    public int Year { get; set; } = 1;

    /// <summary>Festival: start its main event, as saying yes to the host does (the egg hunt, the ice-fishing contest).</summary>
    public bool Main { get; set; }

    /// <summary>
    /// Festival: play one of the Stardew Valley Fair's games, started the way its booth starts it:
    /// "fishing" (the fishing booth, once), or "strength:20" (the strength test, twenty times over).
    /// </summary>
    public string Game { get; set; } = "";

    /// <summary>Festival: after the contest, let the festival run on to its end (the winner is announced and the prize handed over).</summary>
    public bool After { get; set; }

    /// <summary>Festival: where to put the farmer before anything starts, as "x,y" (the maze from somewhere other than the entrance).</summary>
    public string StandAt { get; set; } = "";

    /// <summary>Play this scenario at the game's own speed and draw every frame, for one that looks at what's on the screen. (The others are drawn now and then, which is quicker.)</summary>
    public bool Drawn { get; set; }

    /// <summary>The game's Zoom Level and UI Scale options for this scenario (0 = 1, the lab's usual). A bar on screen is drawn at one and the world at the other.</summary>
    public float Zoom { get; set; }

    /// <inheritdoc cref="Zoom"/>
    public float UiScale { get; set; }

    /// <summary>
    /// Festival: keep the test save's "Fish bite fast" switch on (a bite half a second after every cast). Off
    /// by default: a contest is measured with the game's own wait for a bite, which is most of its two minutes.
    /// </summary>
    public bool FastBites { get; set; }

    /// <summary>Festival: the farmer's Fishing level for the contest (-1 = as it is: 10 in the test save). A beginner's bar is small.</summary>
    public int FishingLevel { get; set; } = -1;

    /// <summary>Festival: run this scenario at the game's real speed, every frame drawn, whatever the plan's speed is.</summary>
    public bool RealTime { get; set; }

    /// <summary>Festival: write down what the festival is made of (its script, who stands where, the props) and do nothing else.</summary>
    public bool Dump { get; set; }

    /// <summary>Walk: who to walk to (the game's name for a villager).</summary>
    public string Target { get; set; } = "";

    /// <summary>
    /// Walk: where the farmer starts. "Farm" (in front of the farmhouse), "FarmHouse" (inside it), "Town&lt;BusStop"
    /// (in town, where the way from the bus stop lands), or "Town:52,60" (a tile).
    /// </summary>
    public string From { get; set; } = "Farm";

    /// <summary>
    /// Walk: where the villager is put, and kept: as <see cref="From"/>, or "home" (where they live, in their
    /// own room), or "sched" (where their schedule has them at the scenario's time). Empty leaves them be.
    /// </summary>
    public string Put { get; set; } = "";

    /// <summary>
    /// Walk: a ring of fence round the villager, this many tiles off, with a shut gate in the west side of it
    /// ("3"), one that stands open ("3 open"), or none ("3 none").
    /// </summary>
    public string Pen { get; set; } = "";

    /// <summary>Walk: how many hearts the farmer has with the villager (for doors that need friendship).</summary>
    public int Hearts { get; set; }

    /// <summary>Walk: the villager's own doors have been opened by the farmer before (the game then lets them in without asking about friendship again).</summary>
    public bool Unlocked { get; set; }

    /// <summary>Walk: start it by pressing the People key and clicking the Go button with the real pointer, not by calling the mod.</summary>
    public bool ClickGo { get; set; }

    /// <summary>Home and walks: the season and day it is ("winter 16": the Night Market is on). Empty leaves the date be.</summary>
    public string Date { get; set; } = "";

    /// <summary>Home: how long before it's time to go the clock is set to, in ticks (when <see cref="StartTime"/> is 0).</summary>
    public int Ahead { get; set; } = 240;

    /// <summary>Home and walks: whether the minecarts run (and the landslide and the quarry's bridge are mended).</summary>
    public bool Rails { get; set; }

    /// <summary>Home: the landslide by the mines hasn't been cleared yet.</summary>
    public bool Landslide { get; set; }

    /// <summary>Home: the farmer knows nobody (or else has three hearts with everyone, as someone who gets into their rooms has).</summary>
    public bool Stranger { get; set; }

    /// <summary>Home: the farmhouse on the island has been mended.</summary>
    public bool IslandHouse { get; set; }

    /// <summary>For the way home: the railroad and the witch's swamp are as the game has them before anyone has walked in (it only clears the way there then).</summary>
    public bool JustLoaded { get; set; }

    /// <summary>Home: how the farmer is at the start, separated by spaces: "riding", "tired" (no energy left), "sitting", "fishing" (a line cast), "coffee", "bags" (a backpack with no room), "walks" (the game set to walk, not run).</summary>
    public string State { get; set; } = "";

    /// <summary>Home: something that's going on already: "farm" (the chores), "mine" (a descent), "walk:Lewis" (a walk to someone).</summary>
    public string Busy { get; set; } = "";

    /// <summary>Home: once home, the farmer turns up here, and the run goes on until they're home again.</summary>
    public string OutAgain { get; set; } = "";

    /// <summary>Home: have the map of the way home made this many times over, from nothing, with an idle loop timed beside it, and end there.</summary>
    public int Maps { get; set; }

    /// <summary>Home: how long to go on watching once it has been called off or can't be done, in ticks.</summary>
    public int Watch { get; set; } = 600;

    /// <summary>Farming: where ("Farm" or "Greenhouse").</summary>
    public string Place { get; set; } = "Farm";

    /// <summary>Farming: fill every empty backpack slot, so nothing more can be picked up.</summary>
    public bool FullPack { get; set; }

    /// <summary>Farming: the farmer's energy at the start (0 = full).</summary>
    public int Energy { get; set; }

    /// <summary>
    /// Farming: things that happen on the way, as "what@tick" separated by commas: <c>steer@120:90</c> (the
    /// player holds a movement key for 90 ticks), <c>menu@120</c> (a menu opens), <c>stop@120</c> (the
    /// farming key is pressed again), <c>hurt@120</c> (the farmer loses health), <c>esc@120</c> (the game
    /// drops the mod's held keys, as it does while Esc is down), <c>message@120</c> (one of the game's
    /// message boxes comes up), <c>question@120</c> (the game asks something).
    /// </summary>
    public string Act { get; set; } = "";

    /// <summary>Items: what to put in the world first, a line of words each (see <c>Lab/Items.cs</c>).</summary>
    public List<string> Set { get; set; } = new();

    /// <summary>Items: what to get: "quest", "order" or "bundle" (the first one, or ":text" with that in its title), or "(O)24*5" for a looked-up item.</summary>
    public string Want { get; set; } = "quest";

    /// <summary>Items: pick the source with this in its line, as on the list of places, instead of leaving it to the mod.</summary>
    public string Pick { get; set; } = "";

    /// <summary>Items: what to say when it asks about buying: "yes", "no" or "esc".</summary>
    public string Buy { get; set; } = "yes";

    /// <summary>Items: let the clock run (it stands still otherwise).</summary>
    public bool Clock { get; set; }

    /// <summary>Items: with ClickGo, what to type into the search box.</summary>
    public string Type { get; set; } = "";

    /// <summary>Fishing: qualified item ID of the rod to hold.</summary>
    public string Rod { get; set; } = "(T)IridiumRod";

    /// <summary>Fishing: qualified item ID of the fish that bites (empty = whatever the test save is set to).</summary>
    public string Fish { get; set; } = "";

    /// <summary>
    /// Fishing: with <see cref="Energy"/> set, the farmer starts with that much, isn't topped up, and has <see cref="Pack"/> in the
    /// backpack (on its third row with <see cref="Spread"/>). <see cref="Act"/> is then "walk", "menu" or "home" (nothing new is to be cast), at the first meal.
    /// This one is a food whose effect is on from the start.
    /// </summary>
    public string EffectOf { get; set; } = "";

    /// <summary>Fishing: start with the player's back to the water, so the mod has to turn them.</summary>
    public bool FaceAway { get; set; }

    /// <summary>Descent: qualified item ID of the pickaxe in the backpack.</summary>
    public string Pickaxe { get; set; } = "(T)Pickaxe";

    /// <summary>Descent: what else is in the backpack, as "id*count" separated by commas, e.g. "(O)196*10".</summary>
    public string Pack { get; set; } = "";

    /// <summary>Descent: the player's full health and energy (0 = as the test save has them).</summary>
    public int MaxHealth { get; set; }
    public int MaxEnergy { get; set; }

    /// <summary>Descent: how many backpack slots the player has (0 = as the test save has it).</summary>
    public int PackSlots { get; set; }

    /// <summary>
    /// Descent: lay the backpack out over its three rows the way a player's often is (pickaxe on the first,
    /// weapon on the second, everything else on the third) instead of all on the first.
    /// </summary>
    public bool Spread { get; set; }

    /// <summary>Descent: the same floors for the same seed in every run, to compare two builds on. (Otherwise they go by the save as well.)</summary>
    public bool SameFloors { get; set; }

    /// <summary>Descent: put the mines' rewards back first: every chest shut, every coal cart full, no Skull Key, no stardrop had from floor 100.</summary>
    public bool Rewards { get; set; }

    /// <summary>Descent: the starting floor's chest has been had already (and the Skull Key).</summary>
    public bool RewardsTaken { get; set; }

    /// <summary>Descent: fill every empty backpack slot, so nothing more fits.</summary>
    public bool PackFull { get; set; }

    /// <summary>Descent: rocks to stand near the player, as "id*count" separated by commas, e.g. "764*3" for three gold nodes. (The floor's own nodes and gems are taken away then.)</summary>
    public string Rocks { get; set; } = "";

    /// <summary>
    /// Descent: tell it to leave at once, from this many tiles of walking away from the ladder up (or as far as the floor goes).
    /// The floor's own ladders down are taken away.
    /// </summary>
    public int LeaveFrom { get; set; }

    /// <summary>Descent: put a ladder down this many tiles of walking from the farmer, as far from the ladder up as can be.</summary>
    public int LadderAway { get; set; }

    /// <summary>Descent: clear the floor of monsters.</summary>
    public bool NoMonsters { get; set; }

    /// <summary>Descent: the time on the clock at the start.</summary>
    public int StartTime { get; set; } = 600;

    /// <summary>Descent: what happens when the player would have died: "end" the run there, or "revive" and count it.</summary>
    public string OnDeath { get; set; } = "end";

    /// <summary>Descent: write a line to the trace file for every decision the mod makes.</summary>
    public bool Verbose { get; set; }

    /// <summary>For a descent: start on a floor that only opens when every monster on it is dead (the day is picked to make it so).</summary>
    public bool MustKill { get; set; }

    /// <summary>
    /// For a descent: swap every monster on the starting floor for this many rock crabs (the kind that
    /// lives at that depth). On a farmhand's game the host copy does it (its own plan says how many).
    /// </summary>
    public int Crabs { get; set; }

    /// <summary>Whether those crabs sit as rocks until a pickaxe hits them (the game makes four in ten like that).</summary>
    public bool CrabsWait { get; set; } = true;

    /// <summary>For a descent: stand this many barrels around the starting spot, and time how long each lasts.</summary>
    public int Barrels { get; set; }

    /// <summary>People: the day of the month and the season to play ("spring", "summer", "fall", "winter").</summary>
    public int Day { get; set; } = 1;
    public string Season { get; set; } = "spring";

    /// <summary>People: the times of day at which the mod's guesses are compared with where everyone really is.</summary>
    public List<int> Times { get; set; } = new();

    /// <summary>Menu: what to do with the mod's menu and what to expect of it, "what:arg" one after the other (see LabEntry.MakeMenuStep).</summary>
    public List<string> Steps { get; set; } = new();

    /// <summary>Shot: the menu tab to show, how many rows to scroll down, and the name of the picture.</summary>
    public string Tab { get; set; } = "";
    public int Scroll { get; set; }
    public string Shot { get; set; } = "";

    /// <summary>Watch: where to stand ("Town 29 67"), and the time of day at which to move on.</summary>
    public string Stand { get; set; } = "";
    public int Until { get; set; } = 2400;

    /// <summary>Shot: show the People tab as a co-op farmhand would see it (everyone placed by schedule).</summary>
    public bool AsFarmhand { get; set; }
}

/// <summary>Farming: another place of the farm, with a plot of its own.</summary>
internal sealed class ElsewherePlan
{
    /// <summary>The place, by the game's name for it ("Greenhouse", "FarmCave", "FarmHouse"), or empty for a building.</summary>
    public string Place { get; set; } = "";

    /// <summary>The inside of a building of this type ("Big Barn", "Shed").</summary>
    public string House { get; set; } = "";

    /// <summary>The plot's top-left tile, as "x,y" (empty = the first open ground there is).</summary>
    public string Tile { get; set; } = "";

    public List<string> Plot { get; set; } = new();
    public List<string> Fields { get; set; } = new();
    public List<string> Animals { get; set; } = new();
    public List<string> Chests { get; set; } = new();

    /// <summary>Put a ring of stones round the building's door, so there's no way in.</summary>
    public bool WalledOff { get; set; }
}
