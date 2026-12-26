#!/usr/bin/env python3
"""The in-game suite for the way-home safeguard, run in the real game with its clock running.

    homesuite.py plan  [--speed N] [--only text] [--part i/n] [--join] [--seeds a-b] <name>   write the lab plans; print a line for each game to run
    homesuite.py check [--only text] [--part i/n] [--join] [--seeds a-b] <name>               read the results; pass or fail per check; exit 1 if any fail
    homesuite.py list                                                                         the cases and what each one checks

home-suite.sh runs the lot. Nothing in a case tells the safeguard to go: the farmer is put somewhere, the
clock is set to a little before it will be time, and the rest is up to it.

Two kinds of case. "Everywhere" starts from every place in the game, on tiles picked by dice among all
those a farmer can walk to there (--seeds picks other dice); each one has to end beside the farmer's own bed
with the spare time that was asked for still on the clock. The others are what can go wrong on the way.
"""
import json, os, sys

S = os.environ.get('JUNIMOTONE_LAB', os.path.expanduser('~/junimotone-lab'))
CASES = []
PART = (0, 1)
SEEDS = (1, 2)


def case(group, name, checks, farmhand=False, **options):
    CASES.append(dict(group=group, name=name, checks=checks, farmhand=farmhand, options=options))


# ---------------------------------------------------------------- checks (each returns None, or what's wrong)
def home(spare=30, house='own'):
    """In time, in their own house, beside the bed, by itself, unharmed."""
    def check(r):
        if r['note']:
            return f"it didn't get there ({r['note']}): in {r['end']} at {r['time']}"
        if r['stage'] != 'Home':
            return f"it ended as {r['stage']}: {r['told']}"
        if house == 'own' and not r['ownHouse']:
            return f"that isn't the farmer's house: {r['endPlace']}"
        if house != 'own' and r['endPlace'] != house:
            return f"in {r['endPlace']}"
        if r['fromBed'] > 1 or r['fromBed'] < 0:
            return f"{r['fromBed']} tiles from the bed"
        if r['passedOut'] or r['money'] != 0:
            return f"passed out: {r['passedOut']}, money {r['money']}"
        if r['minutesLeft'] < spare:
            return f"home with {r['minutesLeft']} minutes to spare: {spare} were asked for"
    return check


def no_errors(r):
    if r['errors']:
        return f"{r['errors']} errors in the safeguard (see the game's log)"


def real_clock(r):
    """In co-op the host's copy of the game keeps the clock: ten minutes have to be as long as they really are (438 ticks) by the farmhand's own count."""
    if not r['pace']:
        return None if r['allowed'] < 900 else "ten minutes never went by from end to end"
    mean = sum(r['pace']) / len(r['pace'])
    if not 415 <= mean <= 461:
        return f"ten minutes took {mean:.0f} ticks, not 438: {r['pace']}"


def estimate(r):
    """What it reckoned with has to cover what the trip took."""
    if r['took'] > r['allowed']:
        return f"it took {r['took']} ticks, and {r['allowed']:.0f} were allowed for ({r['quickest']:.0f} at the quickest)"


def bar_clear(name):
    """The mod's bar at the top was drawn with the game's toolbar up there too, and never over it or off the screen."""
    def check(r):
        bar = r['bars'].get(name) or {'frames': 0, 'toolbarOnTop': 0}
        # (A busy computer draws few frames. Where the bar goes is worked out for each, so one with the toolbar up there will do.)
        if bar['toolbarOnTop'] < 1:
            return f"the toolbar was never at the top in {bar['frames']} frames with the bar: nothing to see"
        if bar['over'] or bar['offScreen']:
            return f"over the toolbar in {bar['over']} of {bar['frames']} frames, off the screen in {bar['offScreen']}: {bar['worst']}"
    return check


def smooth(r):
    # A frame is 16.7 ms: at the worst, one is dropped. (Slow while the map was made: it's made again, and the best of four counts.)
    if r['slowestMs'] > 25:
        return f"{r['slowestMs']} ms in one tick ({r['slowest']}); map after map: {r['maps']}"


def told_first(r):
    if not r['noticed']:
        return f"it set off without the five seconds' notice; it said {r['said']}"


def said(text, times=None):
    def check(r):
        if not any(text in line for line in r['said']):
            return f"it said {r['said']}"
    return check


def not_said(text):
    def check(r):
        if any(text in line for line in r['said']):
            return f"it said {r['said']}"
    return check


def passes(*places):
    """These places, in this order, with others between them or not."""
    def check(r):
        trail = iter(r['trail'])
        if not all(place in trail for place in places):
            return f"it went {' > '.join(r['trail'])}"
    return check


def avoids(place):
    def check(r):
        if place in r['trail']:
            return f"it went {' > '.join(r['trail'])}"
    return check


def is_(key, want, what=None):
    def check(r):
        got = r[key]
        if not (want(got) if callable(want) else got == want):
            return f"{what or key}: {got}"
    return check


def note(want):
    return is_('note', want, 'how it ended')


# ---------------------------------------------------------------- everywhere
# Every place in the game a farmer can be of an evening (a new save has 81 places; left out are their own house and its
# cellar, and the summit and the submarine, which only cutscenes and rides go to). The desert's and the beach's festival versions have cases of their own, on their dates.
PLACES = '''AbandonedJojaMart AdventureGuild AnimalShop ArchaeologyHouse Backwoods BathHouse_Entry BathHouse_MensLocker BathHouse_Pool
BathHouse_WomensLocker Beach Blacksmith BoatTunnel BugLand BusStop Caldera CaptainRoom Club CommunityCenter Desert ElliottHouse Farm FarmCave FishShop Forest
Greenhouse HaleyHouse HarveyRoom Hospital IslandEast IslandFarmCave IslandFieldOffice IslandHut IslandNorth
IslandNorthCave1 IslandShrine IslandSouth IslandSouthEast IslandSouthEastCave IslandWest IslandWestCave1 JojaMart JoshHouse LeahHouse LeoTreeHouse LewisBasement
ManorHouse MasteryCave MermaidHouse Mine Mountain MovieTheater QiNutRoom Railroad Saloon SamHouse SandyHouse ScienceHouse SebastianRoom SeedShop Sewer SkullCave
Sunroom Tent Town Trailer Trailer_Big Tunnel WitchHut WitchSwamp WitchWarpCave WizardHouse WizardHouseBasement Woods'''.split()
# (Reached only by the bus, the boat or a ride, so the way home has one in it.)
ISLAND = [p for p in PLACES if p.startswith('Island') or p in ('Caldera', 'CaptainRoom', 'LeoTreeHouse', 'QiNutRoom')]

ALL_THE_WAY = [
    ('home beside the bed, in time, with the half hour to spare', home()),
    ('the trip took no longer than it reckoned with', estimate),
    ('it said so five seconds before', told_first),
    ('no errors', no_errors),
    ('no tick of it took long', smooth),
]


def everywhere():
    for seed in range(SEEDS[0], SEEDS[1] + 1):
        for i, place in enumerate(PLACES):
            # Every other one with the minecarts running.
            case('Everywhere', f"{place} #{seed}", ALL_THE_WAY, From=f'any:{place}', Seed=seed, Rails=(i + seed) % 2 == 0)


# ---------------------------------------------------------------- the ways there are
def ways():
    ok = ALL_THE_WAY
    case('Ways', "from the mountain by the backwoods, the way everyone goes", ok + [('by the backwoods', passes('Mountain', 'Backwoods')), ('not round by the town', avoids('Town'))], From='any:Mountain', Seed=2)
    case('Ways', "the shortest road: from town by the bus stop", ok + [('by the bus stop, not the forest', avoids('Forest'))], From='Town<BusStop')
    case('Ways', "the bus out of the desert", ok + [('to the bus stop', passes('Desert', 'BusStop', 'Farm'))], From='any:Desert', Seed=11)
    case('Ways', "starting on the very tile that asks about the bus", ok, From='Desert:18,27')
    case('Ways', "the boat from the island", ok + [('to Willy\'s back room', passes('IslandSouth', 'BoatTunnel', 'Beach'))], From='any:IslandWest', Seed=11)
    case('Ways', "the island's own farmhouse, once it's mended", [('home there, in time', home(house='IslandFarmHouse')), ('no errors', no_errors), ('without the boat', avoids('BoatTunnel'))], From='any:IslandSouth', Seed=12, IslandHouse=True)
    case('Ways', "that house, from its own fields, before anyone has walked in", [('home there, in time', home(house='IslandFarmHouse')), ('no errors', no_errors)], From='any:IslandWest', Seed=3, IslandHouse=True, JustLoaded=True)
    case('Ways', "that house shut in by boulders: the boat instead", [('home beside the bed, in time', home()), ('no errors', no_errors), ('by the boat', passes('IslandSouth', 'BoatTunnel', 'Farm'))], From='any:IslandSouth', Seed=4, IslandHouse=True, State='ring:island')
    case('Ways', "the minecart from the mines", ok + [('by minecart to the bus stop', passes('Mine', 'BusStop')), ('not round by the mountain', avoids('Mountain'))], From='Mine:18,6', Rails=True)
    case('Ways', "the same with the minecarts not running", ok + [('on foot', passes('Mine', 'Mountain'))], From='Mine:18,6')
    case('Ways', "the minecart from the quarry", ok + [('straight to the bus stop', passes('Mountain', 'BusStop')), ('by the cart, not the mines or the town', lambda r: avoids('Town')(r) or avoids('Backwoods')(r))], From='Mountain:120,20', Rails=True)
    case('Ways', "the minecart in town, from the far east of it", ok + [('straight to the bus stop', lambda r: None if r['trail'][:2] == ['Town', 'BusStop'] else r['trail'])], From='Town:106,82', Rails=True)
    case('Ways', "with a landslide still across the road to the mines", ok, From='any:Mountain', Seed=3, Landslide=True)
    case('Ways', "the Night Market", ok, From='any:BeachNightMarket', Seed=5, Date='winter 16')
    case('Ways', "the Desert Festival", ok + [('by the bus', passes('DesertFestival', 'BusStop'))], From='any:DesertFestival', Seed=6, Date='spring 16')
    case('Ways', "to the beach's Night Market from town and back out", ok, From='any:FishShop', Seed=3, Date='winter 15')
    for level, seed in ((1, 1), (3, 2), (5, 3), (7, 4), (9, 5)):
        case('Ways', f"the volcano, floor {level}", [('home beside the bed, in time', home()), ('no errors', no_errors), ('down through the floors below', passes(f'VolcanoDungeon{level}', 'IslandNorth', 'BoatTunnel'))], From=f'volcano:{level}', Seed=seed, Give='(W)4,(T)Pickaxe,(O)196*10')
    case('Ways', "the crater, with the parrots' bridge: straight to the bottom", ok + [('not down through the floors', passes('Caldera', 'VolcanoDungeon0', 'IslandNorth')), ('not one of them', avoids('VolcanoDungeon9'))], From='any:Caldera', Seed=2, Rails=True)
    case('Ways', "out of the witch's hut by the swamp, a little quicker than the circle on its floor", ok + [('by the swamp and its cave', passes('WitchHut', 'WitchSwamp', 'WitchWarpCave', 'Railroad', 'Backwoods'))], From='any:WitchHut', Seed=3)
    # (Blocked only after setting off, and on some farms the short way from there is walled off too: see 'late' below.)
    case('Ways', "the same with that way blocked: the circle", [('home beside the bed, in time, with most of the half hour left', home(20)), ('no errors', no_errors),('to the wizard\'s cellar', passes('WitchHut', 'WizardHouseBasement', 'WizardHouse', 'Forest')), ('not by the swamp', avoids('WitchSwamp'))], From='any:WitchHut', Seed=3, Act='block@+20')
    case('Ways', "the witch's side of the railroad, before anyone has walked in there since loading", ok + [('by the cave', passes('WitchWarpCave', 'Railroad', 'Mountain'))], From='WitchWarpCave:4,7', JustLoaded=True)
    case('Ways', "the volcano, in by its shortcut halfway up", [('home beside the bed, in time', home()), ('no errors', no_errors), ('out by the shortcut', lambda r: None if r['trail'][:2] == ['VolcanoDungeon5', 'IslandNorth'] else f"{r['trail']}")], From='volcano:5 shortcut', Seed=6, Give='(W)4,(O)196*10')


# ---------------------------------------------------------------- the mines
def mines():
    kit = '(W)4,(T)Pickaxe,(O)196*10'
    out = [('home beside the bed, in time, with the half hour to spare', home()), ('no errors', no_errors), ('it said so five seconds before', told_first)]
    for floor in (1, 15, 35, 45, 65, 75, 95, 105, 119):
        case('Mines', f"from floor {floor}", out + [('out by the ladder', passes(f'UndergroundMine{floor}', 'Mine'))], From=f'mine:{floor}', Seed=floor % 7 + 1, Give=kit)
    for floor, seed in ((121, 1), (135, 2), (160, 3), (200, 4)):
        case('Mines', f"from floor {floor - 120} of the Skull Cavern", out + [('by the bus', passes('SkullCave', 'Desert', 'BusStop'))], From=f'mine:{floor}', Seed=seed, Give='(W)62,(T)IridiumPickaxe,(O)244*20')
    case('Mines', "from the quarry's mine", out, From='mine:77377', Seed=2, Give=kit, Rails=True)
    case('Mines', "in the middle of a mine descent", out + [('the descent was on', lambda r: None if 'descent on' in r['notes'] else str(r['notes'])), ('and is over', is_('running', '', 'still on'))], From='mine:45', Seed=3, Give=kit, Busy='mine', Ahead=1500)
    case('Mines', "with no pickaxe and no weapon", out, From='mine:35', Seed=4, Give='(O)196*5')
    case('Mines', "Esc on the way to the ladder", [('it stays out', is_('stage', 'Out')), ('it says so', said('Staying out')), ('no descent goes on', is_('running', '', 'still on'))], From='mine:85', Seed=5, Give=kit, Busy='mine', Ahead=1500, Act='key@+30:Escape')


# ---------------------------------------------------------------- what the farmer is doing when it's time
def doing():
    ok = ALL_THE_WAY
    case('Doing', "fishing, with the line out and nothing biting", ok + [('the rod is away', is_('fishing', False, 'still fishing'))], From='water:Beach', Seed=2, State='fishing', Give='(T)IridiumRod')
    case('Doing', "fishing for hours", ok + [('the rod is away', is_('fishing', False, 'still fishing')), ('it caught something meanwhile', lambda r: None if len(r['pack'].split(',')) > 1 else r['pack'])], From='water:Mountain', Seed=3, State='fishing', Give='(T)IridiumRod', Ahead=4000, Ticks=40000)
    case('Doing', "riding a horse", ok + [('off the horse', is_('riding', False, 'riding'))], From='any:Forest', Seed=4, State='riding')
    case('Doing', "sitting down", ok, From='any:Saloon', Seed=1, State='sitting')
    case('Doing', "swimming", ok, From='any:BathHouse_Pool', Seed=9)
    case('Doing', "worn out: it walks, and knows how long that takes", ok + [('it allows for walking pace', is_('quickest', lambda q: q > 3000, 'at the quickest'))], From='any:Town', Seed=1, State='tired')
    case('Doing', "coffee that wears off on the way isn't counted on", ok, From='any:Town', Seed=1, State='coffee')
    case('Doing', "the game set to walk", ok, From='any:Town', Seed=2, State='walks')
    case('Doing', "farm chores in full swing", ok + [('the chores were on', lambda r: None if 'chores on' in r['notes'] else str(r['notes'])), ('and are over', is_('running', '', 'still on'))], From='Farm', Seed=1, Busy='farm', Give='(T)Hoe,(T)WateringCan,(T)Pickaxe,(T)Axe,(O)472*20', Ahead=60)
    case('Doing', "on a walk to someone", ok + [('the walk was on', lambda r: None if 'walk on' in r['notes'] else str(r['notes']))], From='any:Forest', Seed=5, Busy='walk:Lewis', Ahead=100)
    case('Doing', "a menu open when it's time", ok, From='any:Town', Seed=3, Act='menu@20:900')
    case('Doing', "with a controller", ok, From='any:Mountain', Seed=6, Pad=True)
    case('Doing', "a full backpack", ok, From='any:Beach', Seed=7, State='bags', Give='(T)Pickaxe')


# ---------------------------------------------------------------- does it show while playing
def smooth_maps():
    """The map of the way home, made 25 times over from nothing, with an idle loop of the same length after every tick's share of it."""
    def beside_idle(r):
        mod, idle = (sum(ms > 25 for ms in r[k]) for k in ('modFrames', 'idleFrames'))
        if len(r['maps']) != 25 or len(r['modFrames']) < 1000:
            return f"only {len(r['maps'])} maps and {len(r['modFrames'])} frames"
        if mod > idle + 2:
            return f"{mod} of {len(r['modFrames'])} frames over 25 ms, and {idle} of the idle loop's: {r['modFrames'][:8]} beside {r['idleFrames'][:8]}"
    def usual(r):
        middle = sorted(r['maps'])[12]
        return f"the slowest tick of a map is usually {middle} ms: {r['maps']}" if middle > 16.7 else None
    for spot in ('any:Town', 'any:Farm', 'mine:45', 'any:IslandWest'):
        case('Smooth', f"25 maps from {spot.split(':')[1] if spot[0] == 'a' else 'the mines'}", [('no more slow frames than an idle loop has', beside_idle), ('the slowest tick of a map fits in a frame', usual), ('no errors', no_errors)], From=spot, Seed=2, Maps=25)


# ---------------------------------------------------------------- the five seconds between being told and setting off
def notice():
    """Whatever goes on in them, the time to spare is still there at the end (and nothing is hidden by setting the clock early)."""
    # (Going from one place to the next adds its fade.)
    full = ('the notice was the whole five seconds', is_('noticeTicks', lambda n: 295 <= n <= 400, 'ticks of notice'))
    walk = ('the walk was on', lambda r: None if 'walk on' in r['notes'] else str(r['notes']))
    case('Notice', "the bar keeps off the toolbar, at the south end of town", ALL_THE_WAY + [('the bar is never over the toolbar', bar_clear('HomePilot'))], From='Town<Beach', Act='shot@n60:bar-home', Drawn=True)
    case('Notice', "standing still", ALL_THE_WAY + [full], From='Farm:64,18', Ahead=0)
    # (Walking into the next place just as it's due adds the fade to the way home all at once: then it's told a little late, and sets off up to a second early.)
    border = ('the notice was the whole five seconds, or most of them at the edge of a place', is_('noticeTicks', lambda n: 240 <= n <= 400, 'ticks of notice'))
    case('Notice', "a walk to someone leads away, close to home", ALL_THE_WAY + [border, walk], From='Farm:64,18', Busy='walk:Lewis', Ahead=420)
    case('Notice', "a walk to someone leads away, on the road", ALL_THE_WAY + [border, walk], From='BusStop:20,24', Busy='walk:Lewis', Ahead=420)
    case('Notice', "a walk to someone leads away, further off", ALL_THE_WAY + [border, walk], From='Town:20,55', Busy='walk:Linus', Ahead=420)
    case('Notice', "a walk to someone leads homeward", ALL_THE_WAY + [full, walk], From='Beach:40,8', Busy='walk:Lewis', Ahead=420)
    case('Notice', "moved further off without the farmer walking", ALL_THE_WAY, From='BusStop:14,24', Act='slide@n0', Ahead=0)
    case('Notice', "carried to the next place", [('home beside the bed', home(13)), ('it set off as soon as it was there', is_('noticeTicks', lambda n: n < 200, 'ticks of notice'))], From='Farm:64,18', Act='carry@n60:BusStop<Town', Ahead=0)


# ---------------------------------------------------------------- what gets in the way
def trouble():
    ok = [('home beside the bed, in time, with the half hour to spare', home()), ('no errors', no_errors)]
    case('Trouble', "a cutscene on the way", ok, From='any:Town', Seed=1, Act='event@+200:300')
    case('Trouble', "a menu opened on the way", ok, From='any:Town', Seed=1, Act='menu@+200:300')
    case('Trouble', "one of the game's messages", ok, From='any:Town', Seed=2, Act='message@+200')
    case('Trouble', "one of the game's messages, just as it sets off", ok, From='any:Town', Seed=2, Act='message@+0')
    case('Trouble', "hurt on the way", ok, From='any:Town', Seed=2, Act='hurt@+100,hurt@+200,hurt@+300')
    case('Trouble', "the player's own keys for two seconds", ok, From='any:Town', Seed=4, Act='steer@+200:120')
    case('Trouble', "suddenly somewhere else", ok, From='any:Town', Seed=4, Act='carry@+200:Mountain<Town')
    # A new farm is strewn differently every time, and now and then its south side is shut off from the house. The lab asks the game itself.
    other = lambda way: ('by the game\'s own test the other way is ' + way, lambda r: None if any(n.endswith('the other way is ' + way) for n in r['notes']) else str(r['notes']))
    no_way = [('it says there is no way', said("There's no way home")), ('no errors', no_errors)]
    # (Blocked only after setting off, so the longer way round can't have been reckoned with: that's what the time to spare is for.)
    late = [('home beside the bed, in time, with most of the half hour left', home(20)), ('no errors', no_errors)]
    def as_it_is(r):
        for check in late if any(n.endswith('the other way is open') for n in r['notes']) else no_way + [other('shut')]:
            if check[1](r):
                return f"{check[0]}: {check[1](r)}"
    case('Trouble', "the way it was taking is blocked", late + [other('open')], From='any:Forest', Seed=2, Act='block@+60', Open=True)
    case('Trouble', "the same on a farm as wild as it comes", [('home by the other way if the game has one, and word of it if not', as_it_is)], From='any:Forest', Seed=2, Act='block@+60')
    case('Trouble', "the same with the farm's south side walled off", no_way + [other('shut')], From='any:Forest', Seed=2, Act='block@+60', State='south', Ticks=16000)
    case('Trouble', "all of it at once", ok, From='any:Mountain', Seed=8, Act='hurt@+60,event@+120:200,menu@+500:200,message@+900,steer@+1200:60,hurt@+1500')
    case('Trouble', "monsters all the way across the farm", ok, From='any:BusStop', Seed=2, Give='(O)196*3,(W)4', Act='monsters@+60')
    case('Trouble', "no way into the house: it says so in good time", [
        ('it says there is no way', said("no way home from here")),
        ('it never set off', is_('starts', 0, 'times it set off')),
        ('no errors', no_errors)], From='any:Town', Seed=3, State='ring', Ticks=9000)
    case('Trouble', "shut out after setting off", [
        ('it says there is no way', said("There's no way home")),
        ('no errors', no_errors)], From='any:Town', Seed=3, Act='ring@+60', Ticks=16000)


# ---------------------------------------------------------------- the player's say
def say():
    out = [('it stays out', is_('stage', 'Out')), ('it says so', said("Staying out. You won't be taken home tonight")), ('it never sets off again', is_('starts', lambda n: n <= 1, 'times it set off')), ('nothing goes on walking', is_('running', '', 'still on'))]
    case('Say', "Esc on the way", out, From='any:Town', Seed=1, Act='key@+100:Escape', Watch=1200)
    case('Say', "Esc the moment it sets off", out, From='any:Town', Seed=7, Act='key@+4:Escape', Watch=1200)
    case('Say', "the key during the notice (a real key press)", out + [('it never set off', is_('starts', 0, 'times it set off'))], From='any:Town', Seed=1, Act='key@n60:F3', Watch=1200)
    case('Say', "the key on the way (a real key press)", out, From='any:Town', Seed=1, Act='key@+100:F3')
    case('Say', "one more word when it's now or never", out + [('it says it is the last chance', said('Last chance'))], From='any:Town', Seed=1, Act='esc@+30', Watch=3200)
    case('Say', "the key at noon goes home at once", [('home beside the bed', lambda r: home(0)(r)), ('no waiting', is_('noticed', False, 'a notice')), ('it says who asked', is_('byKey', True))], From='any:Mountain', Seed=2, StartTime=1200, Act='key@60:F3')
    case('Say', "switched off, it does nothing", [('it stays put', is_('starts', 0, 'times it set off')), ('and says nothing', is_('said', lambda s: not [x for x in s if 'home' in x], 'said'))], From='any:Town', Seed=1, StartTime=2500, Config={'Home.Enabled': 'false'}, Ticks=2200)
    case('Say', "an hour and a half to spare", [('home with 90 minutes to spare', home(90)), ('no errors', no_errors)], From='any:Town', Seed=5, Config={'Home.SpareMinutes': '90'})
    case('Say', "ten minutes to spare", [('home with 10 minutes to spare', home(10)), ('no errors', no_errors)], From='any:Beach', Seed=5, Config={'Home.SpareMinutes': '10'})
    case('Say', "going out again after being brought home", [
        ('home again, in time', home(10)),
        ('home the first time, with the half hour', lambda r: home()({**r['first'], 'note': '', 'passedOut': False, 'money': 0}) if r['first'] else 'there was no first time'),
        ('it leaves them be until the last ten minutes', is_('minutesLeft', lambda m: m < 30, 'minutes left the second time'))], From='any:Town', Seed=1, OutAgain='Farm', Ticks=20000)
    case('Say', "to bed as well: the day ends asleep, not passed out", [('the day ended in bed', note('the day ended')), ('not by passing out', is_('passedOut', False)), ('no money lost', is_('money', 0)), ('in their own house', is_('ownHouse', True))], From='any:Town', Seed=6, Config={'Home.GoToBed': 'true'})


# ---------------------------------------------------------------- too late, and the ways of being there at once
def late():
    case('Late', "the Return Scepter, where it's quicker", [('home beside the bed, in time', home()), ('by the scepter', is_('by', 'Sceptre')), ('straight to the farm', lambda r: None if r['trail'][1:2] == ['Farm'] else str(r['trail'])), ('no errors', no_errors)], From='any:Desert', Seed=1, Give='(W)4,(T)ReturnScepter')
    case('Late', "the scepter on another row of the backpack", [('home beside the bed, in time', home()), ('by the scepter', is_('by', 'Sceptre'))], From='any:Mountain', Seed=2, Give='(W)4,' + ','.join(f'(O){i}' for i in range(192, 205)) + ',(T)ReturnScepter')
    case('Late', "not the scepter when home is next door", [('home beside the bed, in time', home()), ('on foot', is_('by', 'Foot'))], From='Farm', Give='(T)ReturnScepter')
    case('Late', "a warp totem when it's too late to walk", [('home before 2am', home(1)), ('by the totem', is_('by', 'Totem')), ('it is used up', is_('pack', lambda p: '(O)688' not in p, 'the backpack'))], From='any:Beach', Seed=2, StartTime=2520, Give='(O)688')
    case('Late', "the totem stays in the backpack when walking does it", [('home beside the bed, in time', home()), ('on foot', is_('by', 'Foot')), ('the totem is still there', is_('pack', '(O)688*2', 'the backpack'))], From='any:Beach', Seed=2, Give='(O)688*2')
    case('Late', "nor is it used when that's switched off", [('the totem is still there', is_('pack', '(O)688*1', 'the backpack')), ('it says it will be too late', said('too late'))], From='any:Beach', Seed=2, StartTime=2530, Give='(O)688', Config={'Home.UseTotem': 'false'})
    case('Late', "too late, and nothing to help: it says so and goes all the same", [('it says so', said('too late')), ('it set off at once', is_('noticed', False, 'a notice')), ('it was on its way', is_('starts', 1, 'times it set off'))], From='any:Mountain', Seed=2, StartTime=2540)
    case('Late', "already home, nothing happens", [('it stays put', is_('starts', 0, 'times it set off')), ('and says nothing', is_('said', lambda s: not [x for x in s if 'home' in x], 'said'))], From='FarmHouse', StartTime=2520, Ticks=1500)


# ---------------------------------------------------------------- co-op, as a farmhand
def together():
    ok = [('home in their own cabin, beside the bed, in time', home()), ('no errors', no_errors), ('this was a farmhand', is_('farmhand', True)), ('by a clock as fast as the real one', real_clock)]
    for place, seed in (('Town', 1), ('Beach', 2), ('Mountain', 3), ('Forest', 4), ('Desert', 5), ('IslandWest', 6), ('Saloon', 7), ('Farm', 8)):
        case('Co-op', f"from {place}", ok, farmhand=True, From=f'any:{place}', Seed=seed)
    case('Co-op', "from the host's farmhouse", ok, farmhand=True, From='any:FarmHouse', Seed=1)
    case('Co-op', "from the mines, floor 45", ok, farmhand=True, From='mine:45', Seed=2, Give='(W)4,(T)Pickaxe,(O)196*10')
    # (Ten seconds of the player's menu are ten seconds of the clock: a quarter of an hour of the spare time.)
    case('Co-op', "a menu left open while the clock runs on", [('home in time, for all that', home(15))] + ok[1:], farmhand=True, From='any:Town', Seed=2, Act='menu@+100')
    case('Co-op', "Esc on the way", [('it stays out', is_('stage', 'Out'))], farmhand=True, From='any:Town', Seed=3, Act='esc@+100')


GROUPS = dict(everywhere=everywhere, ways=ways, mines=mines, doing=doing, smooth=smooth_maps, notice=notice, trouble=trouble, say=say, late=late, together=together)


# ---------------------------------------------------------------- plan, check, list
def label(c):
    return f"{c['group']}: {c['name']}"


def chosen(only, farmhand):
    wanted = [text.strip().lower() for text in only.split('|') if text.strip()]
    return [c for c in CASES if c['farmhand'] == farmhand and (not wanted or any(text in label(c).lower() for text in wanted))][PART[0]::PART[1]]


def plan(name, speed, only, join):
    scenarios = []
    for c in chosen(only, join):
        sc = dict(Name=label(c), Kind='home', Ticks=30000, StartTime=0, Verbose=True, Give='(W)4,(T)Pickaxe')
        sc.update(c['options'])
        scenarios.append(sc)
    if not scenarios:
        sys.exit('no such cases')
    path = f'{S}/lab/plans/{name}.json'
    clock = f'{S}/lab/out/{name}.clock'
    json.dump(dict(Out=f'{S}/lab/out/{name}.jsonl', Trace=f'{S}/lab/out/{name}.trace', Speed=speed, DrawEvery=60, Join='127.0.0.1' if join else '', ClockFile=clock if join else '', Scenarios=scenarios),
              open(path, 'w'), indent=1)
    if not join:
        print(f'{name}\t{path}')
        return
    if os.path.exists(clock):
        os.remove(clock)
    # The host's copy of the game (which has no Junimotone): it keeps the clock, and sets it when a case asks.
    host = dict(Out=f'{S}/lab/out/{name}-host.jsonl', Ready=f'{S}/lab/out/{name}.ready', Speed=speed, DrawEvery=60, Season='spring', Day=5, ClockStop=1200, ClockFile=clock, Farm='clear')
    json.dump(host, open(f'{S}/lab/plans/{name}-host.json', 'w'), indent=1)
    print(f'{name}\t{path}\t{S}/lab/plans/{name}-host.json')


def check(name, only, join):
    results = {}
    path = f'{S}/lab/out/{name}.jsonl'
    if os.path.exists(path):
        for line in open(path):
            r = json.loads(line)
            if r.get('kind') == 'home':
                results[r['name']] = r
    passed = failed = 0
    group = None
    cases = chosen(only, join)
    for c in cases:
        if c['group'] != group:
            group = c['group']
            print(f'\n{group}')
        r = results.get(label(c))
        if r is None:
            print(f"  FAIL  {label(c)}: the game gave no result for it")
            failed += len(c['checks'])
            continue
        print(f"  {c['name']}  (from {r['from']}: {r['quickest']:.0f} ticks at the quickest, {r['allowed']:.0f} allowed, took {r['took']}; {r['minutesLeft']:.0f} minutes left)")
        wrongs = 0
        for text, fn in c['checks']:
            try:
                wrong = fn(r)
            except Exception as e:      # a check that can't read the result has failed
                wrong = f'{type(e).__name__}: {e}'
            if wrong is None:
                passed += 1
                print(f'    pass  {text}')
            else:
                wrongs += 1
                print(f"    FAIL  {label(c)}: {text}\n            {wrong}")
        failed += wrongs
        if wrongs or os.environ.get('HOME_VERBOSE'):
            print(f"          ended {r['stage']} ({r['told']}), note {r['note']!r}, at {r['end']} {r['time']}; {' > '.join(r['trail'][:14])}\n"
                  f"          said {r['said']}; walks {r['walks']}, no way {r['noWays']}, starts {r['starts']}; notes {r['notes']}")
    print(f"\n{passed} checks passed, {failed} failed, in {len(cases)} cases.")
    return 1 if failed else 0


def listing():
    group = None
    for c in CASES:
        if c['group'] != group:
            group = c['group']
            print(f'\n{group}')
        print(f"  {c['name']}")
        for text, _ in c['checks']:
            print(f'      {text}')
    print(f"\n{len(CASES)} cases, {sum(len(c['checks']) for c in CASES)} checks.")


if __name__ == '__main__':
    args = sys.argv[1:]
    if not args or args[0] not in ('plan', 'check', 'list'):
        sys.exit(__doc__)
    verb, args = args[0], args[1:]
    speed, only, join = 20, '', False
    while args and args[0].startswith('--'):
        opt = args.pop(0)
        if opt == '--speed':
            speed = int(args.pop(0))
        elif opt == '--only':
            only = args.pop(0)
        elif opt == '--join':
            join = True
        elif opt == '--seeds':
            a, _, b = args.pop(0).partition('-')
            SEEDS = (int(a), int(b or a))
        elif opt == '--part':
            i, n = args.pop(0).split('/')
            PART = (int(i) - 1, int(n))
    # (Two copies of the game keep the same pace only at a speed both can hold.)
    if join:
        speed = min(speed, 3)
    for group in GROUPS.values():
        group()
    if verb == 'list':
        listing()
    elif verb == 'plan':
        plan(args[0], speed, only, join)
    else:
        sys.exit(check(args[0], only, join))
