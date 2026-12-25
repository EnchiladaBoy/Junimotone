#!/usr/bin/env python3
"""The in-game foraging suite: gathering what grows wild, run in the real game.

    foragesuite.py plan  [--speed N] [--only text] [--part i/n] [--join] [--seeds a-b] [--dice n] <name>   write the lab plans; print a line for each game to run
                                                           (--join: the cases for a farmhand's game, with plans for the host's)
    foragesuite.py check [--only text] [--part i/n] [--join] [--seeds a-b] <name>               read the lab's results; pass or fail per check; exit 1 if any fail
    foragesuite.py list                                            the cases and what each one checks

forage-suite.sh runs the lot. The small cases put a thing or two somewhere. The rounds have the game itself grow what
some days bring, on a farm with dice of its own, and before the mod starts the lab works out what of it a farmer could
walk up to, by the game's collision test and nothing of the mod's: all of that has to be gone at the end.
"""
import json, os, sys

S = os.environ.get('JUNIMOTONE_LAB', os.path.expanduser('~/junimotone-lab'))
CASES = []
PART = (0, 1)      # --part 2/4: the second of every four cases


def case(group, name, checks, farmhand=False, **options):
    CASES.append(dict(group=group, name=name, checks=checks, farmhand=farmhand, options=options))


# ---------------------------------------------------------------- checks (each returns None, or what's wrong)
def ended(how, text='', by=None):
    def check(r):
        if r['note'] is not None:
            return f"the lab had to end it ({r['note']}): {r['ended']}"
        if r['how'] != how or text not in r['ended']:
            return f"it ended as {r['how']}: {r['ended']}"
        if by is not None and r['ticks'] > by:
            return f"it took until tick {r['ticks']}"
    return check


done = ended('Done')


def refused(text):
    def check(r):
        if r['note'] != "didn't start":
            return f"it set off: {r['how']} {r['ended']}"
        if not any(text in line for line in r['said']):
            return f"it said: {r['said']}"
        if r['end'] != r['from']:
            return f"the farmer moved from {r['from']} to {r['end']}"
    return check


def got(**want):
    """Just that many of each, by the game's number ("o18=2"), and nothing else."""
    want = {f'(O){k[1:]}': n for k, n in want.items()}
    return lambda r: None if r['got'] == want else f"it got {r['got']}"


def left(count, why):
    return lambda r: None if r['leftWhy'].get(why, 0) == count and f'{count} ({why})' in r['note2'] else f"left: {r['leftWhy']}; it said {r['note2']!r}"


none_left_out = lambda r: None if not r['leftWhy'] and not r['note2'] else f"it said: {r['note2']}"
still = lambda *things: lambda r: None if sorted(x.split(' ')[2] for x in r['left'] + r['leftFar']) == sorted(things) else f"still there: {r['left'] + r['leftFar']}"
says = lambda text: lambda r: None if any(text in line for line in r['said']) else f"it said: {r['said']}"
shown = lambda text: lambda r: None if any(text in line for line in r['lines']) else f"the bar said: {r['lines']}"
ends_in = lambda place: lambda r: None if r['endPlace'] == place else f"the farmer is in {r['endPlace']}"
not_through = lambda place: lambda r: None if place not in r['places'] else f"it went through {r['places']}"
nothing_got = lambda r: None if not r['got'] else f"it got {r['got']}"


def all_gathered(r):
    """Everything the lab could walk up to beforehand is gone, and there was something."""
    if r['left']:
        return f"{len(r['left'])} of {r['inReach']} still there: {r['left'][:8]}"
    if r['inReach'] < 1:
        return 'nothing was in reach: nothing to see'


def far_told(r):
    """What nobody could walk up to is still there, and it says so."""
    # (The desert, the island, the lab's own meadow and what stands in for the beach on some days aren't part of a round: it says nothing of those.)
    far = [x for x in r['leftFar'] if not x.startswith(('Desert', 'Island', 'BeachNightMarket', 'Junimotone_'))]
    told = r['leftWhy'].get('out of reach', 0) + r['leftWhy'].get('the Secret Woods have slimes, and you have no weapon', 0)
    if told != len(far):
        return f"{len(far)} can't be walked up to, and it says {told}: {far[:12]}"


picked_up = lambda r: None if not r['onGround'] else f"still on the ground, near enough to be drawn in: {r['onGround']}"
in_time = lambda r: None if r['time'] < 2600 and r['home'] != 'Going' else f"it was {r['time']}, and the way home: {r['home']}"


def bar_clear(name):
    """The mod's bar at the top was drawn with the game's toolbar up there too, and never over it or off the screen."""
    def check(r):
        bar = r['bars'].get(name) or {'frames': 0, 'toolbarOnTop': 0}
        if bar['toolbarOnTop'] < 1:
            return f"the toolbar was never at the top in {bar['frames']} frames with the bar: nothing to see"
        if bar['over'] or bar['offScreen']:
            return f"over the toolbar in {bar['over']} of {bar['frames']} frames, off the screen in {bar['offScreen']}: {bar['worst']}"
    return check


# (Every case, whatever it's about.)
def hands_back(r):
    if not r['canMove'] and r['health'] > 0:
        return "the farmer can't move"
    if r['walking'] and not r['errand'] and r['home'] != 'Going':
        return 'a walk is still on'


def in_hand_again(r):
    if r['note'] is None and r['how'] == 'Done' and r['slot'] != r['slotBefore']:
        return f"slot {r['slot']} in hand, {r['slotBefore']} before: {r['tools']}"


one_bar = lambda r: None if not {'WalkPilot', 'ErrandPilot'} & set(r['bars']) or r['errand'] else f"another bar was up as well: {list(r['bars'])}"
quick = lambda r: None if r['slowestMs'] < 60 else f"{r['slowestAt']} held the game up for {r['slowestMs']} ms"
def walks_smoothly(r):
    """The walk's part in it. A few slow ticks are let through: code is compiled the first time it runs in a session, and now and
    then memory is tidied up (the result's 'slow' says which it was). Something the walk does over and over would be more than three."""
    _, _, longest, slow = r['cost'].get('WalkPilot', [0, 0, 0, 0])
    return None if slow <= 3 and longest < 120 else f'{slow:.0f} ticks of the walk took over 30 ms, the longest {longest} ms'


ALWAYS = [('the controls are handed back', hands_back), ('the same thing in hand as before', in_hand_again), ('one bar at a time', one_bar), ('no hitch', quick), ('nor in the walk', walks_smoothly)]

# ---------------------------------------------------------------- the cases
TOOLS = '(T)Axe,(T)Hoe,(T)Pickaxe,(T)WateringCan,(W)47'
FARM = dict(From='Farm')
BEACH = dict(From='Beach<Town')
FOREST = dict(From='Forest<Farm')

# --- Kinds
case('Kinds', 'a daffodil', **FARM, Set=['lie Farm+5,4 (O)18'], checks=[('it is done', done), ('1', got(o18=1)), ('it says so', says('Foraged 1: 1 Daffodil')), ('nothing left behind', none_left_out)])
case('Kinds', 'several, by their plurals', **FARM, Set=['lie Farm+5,4 (O)18', 'lie Farm+6,4 (O)18', 'lie Farm+3,6 (O)20'], checks=[('it is done', done), ('all', got(o18=2, o20=1)), ('it says so', says('Foraged 3: 2 Daffodils, 1 Leek')), ('the bar counted', shown('to go'))])
case('Kinds', 'a spring onion', **FOREST, Set=['onion Forest<Farm+3,4'], checks=[('it is done', done), ('1', got(o399=1))])
for size in (0, 1, 2):
    case('Kinds', f'salmonberries, off a bush of size {size}', **FOREST, Set=['date spring 16', f'bush Forest<Farm+3,5 {size}'], checks=[('it is done', done), ('some', lambda r: None if set(r['got']) == {'(O)296'} else f"it got {r['got']}"), ('the bush is bare', still()), ('none left on the ground', picked_up)])
case('Kinds', 'blackberries', **FOREST, Set=['date fall 9', 'bush Forest<Farm+3,5 1'], checks=[('it is done', done), ('some', lambda r: None if set(r['got']) == {'(O)410'} else f"it got {r['got']}"), ('none left on the ground', picked_up)])
case('Kinds', 'bushes with no berries in season', **FOREST, Set=['date spring 5', 'bush Forest<Farm+3,5 1'], checks=[('it leaves them be', ended('Done', "There's nothing to forage right now"))])
case('Kinds', 'something buried', From='Town<BusStop', Set=['buried Town<BusStop+4,2'], checks=[('it is done', done), ('dug', lambda r: None if r['dug'] == 1 else f"dug {r['dug']}"), ('nothing left there', still()), ('none left on the ground', picked_up)])
case('Kinds', 'buried seeds', **FOREST, Set=['buried Forest<Farm+3,4 seeds'], checks=[('it is done', done), ('dug', lambda r: None if r['dug'] == 1 else f"dug {r['dug']}"), ('none left on the ground', picked_up)])
case('Kinds', 'buried, with an iridium hoe', **FOREST, Pack='(T)Axe,(T)IridiumHoe,(T)Pickaxe,(W)47', Set=['buried Forest<Farm+3,4'], checks=[('it is done', done), ('one tile dug, no more', lambda r: None if r['dug'] == 1 and r['tilled'] <= 1 else f"dug {r['dug']}, tilled {r['tilled']}"), ('nothing left there', still())])
case('Kinds', 'shells and coral', **BEACH, Set=['lie Beach<Town+2,6 (O)372', 'lie Beach<Town+4,8 (O)393', 'lie Beach<Town+-3,9 (O)397'], checks=[('it is done', done), ('all', got(o372=1, o393=1, o397=1))])
case('Kinds', 'a gold star, by foraging level', **FARM, Set=['foraging 10 botanist', 'lie Farm+5,4 (O)18'], checks=[('it is done', done), ('1', got(o18=1))])

# --- Left alone
case('Left alone', "what a quest has put there", **FARM, Set=['wanted Farm+5,4 (O)18', 'lie Farm+3,6 (O)20'], checks=[('it is done', done), ('only the leek', got(o20=1))])
case('Left alone', 'truffles and eggs on the farm, for the chores', **FARM, Set=['lie Farm+5,4 (O)430', 'lie Farm+6,6 (O)176', 'lie Farm+3,6 (O)20'], checks=[('it is done', done), ('only the leek', got(o20=1))])
case('Left alone', 'crops', **FARM, Set=['crop Farm+4,4 472 2,2', 'lie Farm+3,7 (O)20'], checks=[('it is done', done), ('only the leek', got(o20=1))])
case('Left alone', 'what lies indoors', **FARM, Set=['lie FarmHouse+1,-2 (O)18', 'lie Farm+3,6 (O)20'], checks=[('it is done', done), ('only the leek', got(o20=1)), ('it did not go in', not_through('FarmHouse'))])
case('Left alone', 'berries, by the setting', **FOREST, Config={'Foraging.Berries': 'false'}, Set=['date spring 16', 'bush Forest<Farm+3,5 1', 'lie Forest<Farm+4,3 (O)18'], checks=[('it is done', done), ('only the daffodil', got(o18=1)), ('and not a word about them', none_left_out)])
case('Left alone', "what's buried, by the setting", **FOREST, Config={'Foraging.Dig': 'false'}, Set=['buried Forest<Farm+3,4', 'lie Forest<Farm+4,3 (O)18'], checks=[('it is done', done), ('only the daffodil', got(o18=1)), ('and not a word about it', none_left_out)])
case('Left alone', 'what the player unticked', **FARM, Set=['leave (O)18', 'lie Farm+5,4 (O)18', 'lie Farm+3,6 (O)20'], checks=[('it is done', done), ('only the leek', got(o20=1)), ('the daffodil is there', still('(O)18')), ('and not a word about it', none_left_out)])
case('Left alone', 'other places, by the setting', **FARM, Config={'Foraging.Everywhere': 'false'}, Set=['lie Forest<Farm+3,4 (O)18', 'lie Farm+3,6 (O)20'], checks=[('it is done', done), ('only the leek', got(o20=1)), ('it stayed', lambda r: None if r['places'] == ['Farm'] else f"it went through {r['places']}")])

# --- What stands in the way of it
case('Hindrances', 'nothing out at all', **FARM, checks=[('it says so at once', ended('Done', "There's nothing to forage right now", by=1000)), ('and stays', ends_in('Farm'))])
case('Hindrances', 'no hoe', **FOREST, Pack='(T)Axe,(W)47', Set=['buried Forest<Farm+3,4', 'lie Forest<Farm+4,3 (O)18'], checks=[('it is done', done), ('the rest', got(o18=1)), ('it says why', left(1, 'you have no hoe'))])
case('Hindrances', 'too tired to dig', **FOREST, Set=['energy 12', 'buried Forest<Farm+3,4', 'lie Forest<Farm+4,3 (O)18'], checks=[('it is done', done), ('the rest', got(o18=1)), ('it says why', left(1, 'too tired to dig'))])
case('Hindrances', 'a full backpack', **FARM, Set=['foraging 0', 'give (O)18*3', 'full', 'lie Farm+5,4 (O)18', 'lie Farm+3,6 (O)20'], checks=[('it is done', done), ('what stacks', got(o18=1)), ('it says why', left(1, 'no room in the backpack')), ('the leek is there', still('(O)20'))])
case('Hindrances', "a full backpack, and better ones than those in it", **FARM, Set=['foraging 10 botanist', 'give (O)18*3', 'full', 'lie Farm+5,4 (O)18'], checks=[('it is done', done), ('it leaves it', nothing_got), ('it says why', left(1, 'no room in the backpack'))])
case('Hindrances', 'a full backpack and berries', **FOREST, Set=['date spring 16', 'full', 'bush Forest<Farm+3,5 1'], checks=[('it is done', done), ('they stay on the bush', still('(O)296')), ('it says why', left(1, 'no room in the backpack'))])
case('Hindrances', 'a full stack and one free slot', **FARM, Set=['give (O)18*999', 'full 1', 'lie Farm+5,4 (O)18', 'lie Farm+3,6 (O)20'], checks=[('it is done', done), ('the nearer one', lambda r: None if sum(r['got'].values()) == 1 else f"it got {r['got']}"), ('it says why', left(1, 'no room in the backpack'))])
case('Hindrances', 'one walled in', **FARM, Set=['lie Farm+7,8 (O)18', 'wall Farm+7,8 2', 'lie Farm+3,3 (O)20'], checks=[('it is done', done), ('the other', got(o20=1)), ('it says why', left(1, 'out of reach'))])
case('Hindrances', 'one that only a corner is open to', **FARM, Set=['lie Farm+7,8 (O)18', 'wall Farm+7,8 1 corners', 'lie Forest<Farm+3,4 (O)20', 'wall Forest<Farm+3,4 1 corners'], checks=[('it is done', done), ('both', got(o18=1, o20=1))])
case('Hindrances', 'something buried that only a corner is open to', **FARM, Set=['buried Farm+7,8', 'wall Farm+7,8 1 corners', 'lie Farm+3,3 (O)20'], checks=[('it is done', done), ('the other', got(o20=1)), ('it says why', left(1, 'out of reach'))])
case('Hindrances', 'someone else takes the rest', **FARM, Set=['lie Farm+4,3 (O)18', 'lie Farm+10,10 (O)20', 'lie Farm+12,8 (O)20'], Act='take@picked', checks=[('it is done', done), ('what it had by then', lambda r: None if r['got'].get('(O)18') == 1 and sum(r['got'].values()) <= 2 else f"it got {r['got']}")])
case('Hindrances', 'too late in the day', **FARM, StartTime=2430, Set=['lie Forest<Farm+3,4 (O)18'], checks=[('it stays', ends_in('Farm')), ('it says why', left(1, 'no time for them today'))])
case('Hindrances', 'a festival', From='Farm', Act='', Set=['festival', 'lie Farm+5,4 (O)18'], checks=[('it says so', refused('Not while something is going on'))])

# --- Where to
case('Rounds', 'another place', **FARM, Set=['lie Forest<Farm+3,4 (O)18', 'lie Forest<Farm+4,7 (O)20'], checks=[('it is done', done), ('both', got(o18=1, o20=1)), ('in the forest', ends_in('Forest')), ('the bar said where', shown('Foraging in Cindersap Forest: 2 to go'))])
case('Rounds', 'several places, the nearest first', **FARM, Set=['lie Forest<Farm+3,4 (O)18', 'lie BusStop<Farm+3,3 (O)20', 'lie Town<BusStop+4,2 (O)16', 'lie Beach<Town+2,6 (O)372'], checks=[('it is done', done), ('all', got(o18=1, o20=1, o16=1, o372=1)), ('no way twice', lambda r: None if len(r['round']) == 4 and r['round'][0] in ('Forest', 'BusStop') else f"round: {r['round']}, through {r['places']}")])
case('Rounds', 'over the mended bridge', **BEACH, Set=['bridge', 'lie Beach<Town+2,6 (O)372', 'wild 3'], checks=[('it is done', done), ('all of it', all_gathered)])
case('Rounds', 'by the railway, in its far corner', From='Mountain<Town', Set=['date summer 12', 'lie Railroad@58,51 (O)402'], checks=[('it is done', done), ('1', got(o402=1))])
case('Rounds', 'starting indoors', From='FarmHouse', Set=['lie Farm+5,4 (O)18'], checks=[('it is done', done), ('1', got(o18=1)), ('outside', ends_in('Farm'))])
case('Rounds', 'the bar and the toolbar, at the south end of town', Drawn=True, Zoom=0.75, From='Town<Beach', Set=['lie Town<Beach+2,-2 (O)18', 'lie Town<Beach+-4,-4 (O)20'], checks=[('it is done', done), ('its bar keeps clear of the toolbar', bar_clear('ForagePilot'))])

# --- The Secret Woods
WOODS = dict(From='Forest<Farm', Ticks=40000)
case('Secret Woods', 'the log in front', **WOODS, Set=['wild 3'], checks=[('it is done', done), ('not gone in', not_through('Woods')), ('all else', all_gathered), ('it says how many it could not get to', far_told)])
case('Secret Woods', 'no weapon', **WOODS, Pack='(T)Axe,(T)Hoe', Set=['woods', 'lie Woods<Forest+-6,3 (O)18'], checks=[('it is done', done), ('not gone in', not_through('Woods')), ('it says why', left(1, 'the Secret Woods have slimes, and you have no weapon'))])
for n, (season, day) in enumerate([('spring', 5), ('summer', 12), ('fall', 20), ('winter', 9)]):
    case('Secret Woods', f'in {season}, slimes and all', **WOODS, Pack='(T)Axe,(T)Hoe,(W)4', Seed=n + 1, Set=[f'date {season} {day}', f'farm {600 + n}', 'woods', 'give (O)196*10', 'wild 4'], checks=[('it is done', done), ('all of it', all_gathered), ('and out again', lambda r: None if r['endPlace'] != 'Woods' else 'it stands among the slimes')])
case('Secret Woods', 'in danger, and nothing to eat', **WOODS, Pack='(T)Axe,(T)Hoe,(W)47', Set=['date winter 9', 'woods', 'health 15', 'wild 4', 'lie Forest<Farm+3,4 (O)20'], checks=[('it ends by itself', done), ('alive', lambda r: None if r['health'] > 0 else 'knocked out'), ('and out of there', lambda r: None if r['endPlace'] != 'Woods' else 'it stands among the slimes')])

# --- Whole-day rounds
SEASONS = [('spring', 5), ('summer', 12), ('fall', 20), ('winter', 9), ('spring', 16), ('fall', 9)]


def whole_day(seed):
    season, day = SEASONS[seed % len(SEASONS)]
    # (Every other farm in its second year: the railroad is open then.)
    return dict(From='Farm', Ticks=80000, Seed=seed, Set=[f'date {season} {day} {1 + seed // 2 % 2}', f'farm {seed}', 'wild 3'])


for seed in range(1, 13):
    season, day = SEASONS[seed % len(SEASONS)]
    case('Whole days', f'{season} {day}, farm {seed}', **whole_day(seed), checks=[('it is done', done), ('nothing in reach is left', all_gathered), ('it says how many it could not get to', far_told), ('what fell is picked up', picked_up)])

# --- With the clock running, and home in time
CLOCKED = dict(Clock=True, Ticks=120000)
for seed, start in ((21, 600), (22, 1200), (23, 1700), (24, 2000), (25, 2200), (26, 2330)):
    season, day = SEASONS[seed % len(SEASONS)]
    case('Against the clock', f'from {start}, farm {seed}', **CLOCKED, From='Farm', StartTime=start, Seed=seed, Set=[f'date {season} {day}', f'farm {seed}', 'wild 5'], checks=[
        ('it ends of itself, before the safeguard has to', done), ('and in time', in_time),
        ('all, or it says there was no time', lambda r: None if not r['left'] or r['leftWhy'].get('no time for them today') else f"left {len(r['left'])}: {r['leftWhy']}")])

# --- Stopping
FAR = dict(From='Farm', Set=['lie Town<BusStop+4,2 (O)18'])
for what, act, how, text in [('Esc', 'esc', 'ByPlayer', 'Foraging stopped'), ('a menu opening', 'menu', 'Interrupted', 'Foraging stopped: a menu opened'),
                             ('a cutscene starting', 'event', 'Interrupted', 'Foraging stopped: something is happening'), ('being hurt', 'hurt', 'Interrupted', 'Foraging stopped: you were hurt')]:
    case('Stopping', f'{what} stops it on the way', Act=f'{act}@200', **FAR, checks=[('it stops at once, and says why', ended(how, text, by=210))])
for key, what in [('F2', 'its own key'), ('F5', 'the mine descent key'), ('F10', 'the farm chores key'), ('Escape', 'the real Esc key')]:
    case('Stopping', f'{what} stops it, and starts nothing', Act=f'key@200:{key}', **FAR, checks=[('it stops', ended('ByPlayer', 'Foraging stopped', by=280)), ('nothing else is on', lambda r: None if not (r['farming'] or r['walking'] or r['errand']) else 'something else is on')])
case('Stopping', 'the way-home key takes over', Act='key@200:F3', **FAR, checks=[('it stops for that', ended('ByPlayer', "it's time to go home", by=280))])
case('Stopping', 'an errand takes over', From='Farm', Set=['lie Town<BusStop+4,2 (O)18', 'chest Farm+6,4 (O)24*5'], Act='errand@200:(O)24', checks=[('it stops', ended('ByPlayer', 'Foraging stopped', by=280)), ('the errand is on', lambda r: None if r['errand'] else 'no errand')])
case('Stopping', 'Esc with the hoe in the air', **FOREST, Set=['buried Forest<Farm+3,4', 'lie Forest<Farm+4,8 (O)18'], Act='esc@digging', checks=[('it stops', ended('ByPlayer', 'Foraging stopped'))])
case('Stopping', "the player's movement keys take over", Act='steer@200:120', **FAR, checks=[('afterwards it carries on and gets it', done), ('1', got(o18=1))])
case('Stopping', "the player's movement keys, among the flowers", **FARM, Set=['lie Farm+5,4 (O)18', 'lie Farm+9,9 (O)20'], Act='steer@picked:90', checks=[('afterwards it carries on', done), ('both', got(o18=1, o20=1))])

# --- Together with the rest, and the real thing
case('The real thing', 'F2', Pick='key', **FARM, Set=['lie Farm+5,4 (O)18'], checks=[('it is done', done), ('1', got(o18=1))])
case('The real thing', 'Start on the first page of the menu, clicked', Pick='menu', **FARM, Set=['lie Farm+5,4 (O)18'], checks=[('it is done', done), ('1', got(o18=1))])
case('The real thing', 'with a controller', Pad=True, **FARM, Set=['lie Farm+5,4 (O)18', 'buried Farm+8,8', 'lie Forest<Farm+3,4 (O)20'], checks=[('it is done', done), ('the flowers', lambda r: None if r['got'].get('(O)18') == 1 and r['got'].get('(O)20') == 1 else f"it got {r['got']}"), ('and dug', lambda r: None if r['dug'] == 1 else f"dug {r['dug']}")])

# --- As a farmhand, in a game somebody else hosts, who grows it and tells what's left of it
for n, spot in enumerate(['Farm', 'Town<BusStop', 'Forest<Farm']):
    case('Farmhand', f'a round from {spot.split("<")[0]}', farmhand=True, From=spot, Ticks=90000, Set=[f'wild {3 + n}'], checks=[('it is done', done), ('nothing in reach is left', all_gathered), ('what fell is picked up', picked_up), ('it went and looked', lambda r: None if len(r['places']) > 3 else f"it went through {r['places']}")])
case('Farmhand', 'a farm full of buried things', farmhand=True, From='Farm', Ticks=60000, Config={'Foraging.Everywhere': 'false'}, Set=['wild 3', 'bury 25'], checks=[('it is done', done), ('all of it there', lambda r: None if not any(x.startswith('Farm:') for x in r['left']) else f"left: {r['left']}"), ('what fell is picked up', picked_up), ('and that was a lot', lambda r: None if r['dug'] >= 8 else f"dug {r['dug']}")])
case('Farmhand', 'only where they stand', farmhand=True, From='Town<BusStop', Config={'Foraging.Everywhere': 'false'}, Set=['wild 3'], checks=[('it is done', done), ('it stayed', lambda r: None if r['places'] == ['Town'] else f"it went through {r['places']}"), ('all of it there', lambda r: None if not any(x.startswith('Town:') for x in r['left']) else f"left: {r['left']}")])


USUAL = {'Foraging.Everywhere': 'true', 'Foraging.Berries': 'true', 'Foraging.Dig': 'true'}      # (one case's settings aren't the next one's)


# ---------------------------------------------------------------- plan, check, list
DICE = ''      # --dice 517: the wild things grow by that throw, not by one of their own


def label(c):
    return f"{c['group']}: {c['name']}"


def more_days(seeds):
    """--seeds 101-140: whole-day rounds on those farms, in place of the usual twelve."""
    first, last = (int(n) for n in seeds.split('-'))
    CASES[:] = [c for c in CASES if c['group'] != 'Whole days']
    for seed in range(first, last + 1):
        season, day = SEASONS[seed % len(SEASONS)]
        case('Whole days', f'{season} {day}, farm {seed}', **whole_day(seed), checks=[('it is done', done), ('nothing in reach is left', all_gathered), ('it says how many it could not get to', far_told), ('what fell is picked up', picked_up)])


def chosen(only, farmhand):
    """The cases whose name has the text in it (several texts can be given, with | between them)."""
    wanted = [text.strip().lower() for text in only.split('|') if text.strip()]
    return [c for c in CASES if c['farmhand'] == farmhand and (not wanted or any(text in label(c).lower() for text in wanted))][PART[0]::PART[1]]


def plan(name, speed, only, join):
    """Writes the plans, and prints one line for each game to run: its name, its plan, and for co-op the host's plan."""
    scenarios = []
    for c in chosen(only, join):
        sc = dict(Name=label(c), Kind='forage', Ticks=20000, StartTime=1000, Pack=TOOLS, Verbose=name.startswith('v'))
        sc.update(c['options'])
        sc['Set'] = [s for s in sc.get('Set', []) if s.startswith('date')] + [s for s in sc.get('Set', []) if not s.startswith('date')]
        if DICE:
            sc['Set'] = [f'{s} {DICE}' if s.startswith('wild ') else s for s in sc['Set']]
        if not any(s.startswith('date') for s in sc['Set']):
            sc['Set'].insert(0, 'date spring 5')
        scenarios.append(sc)
    path = f'{S}/lab/plans/{name}.json'
    out = f'{S}/lab/out/{name}'
    json.dump(dict(Out=f'{out}.jsonl', Trace=f'{out}.trace', Speed=speed, DrawEvery=30, Config=USUAL, Join='127.0.0.1' if join else '', WildFile=f'{out}.wild' if join else '', Scenarios=scenarios), open(path, 'w'), indent=1)
    if not join:
        print(f'{name}\t{path}')
        return
    host = dict(Out=f'{out}-host.jsonl', Ready=f'{out}.ready', Speed=speed, DrawEvery=30, Season='spring', Day=5, ClockStop=1000, Farm='clear', WildFile=f'{out}.wild')
    json.dump(host, open(f'{S}/lab/plans/{name}-host.json', 'w'), indent=1)
    print(f'{name}\t{path}\t{S}/lab/plans/{name}-host.json')


def check(name, only, join):
    results = {}
    path = f'{S}/lab/out/{name}.jsonl'
    if os.path.exists(path):
        for line in open(path):
            r = json.loads(line)
            if r.get('kind') == 'forage':
                results[r['name']] = r
    passed = failed = 0
    group = None
    cases = chosen(only, join)
    for c in cases:
        if c['group'] != group:
            group = c['group']
            print(f'\n{group}')
        checks = c['checks'] + ALWAYS
        r = results.get(label(c))
        if r is None:
            print(f"  FAIL  {c['name']}: the game gave no result for it")
            failed += len(checks)
            continue
        print(f"  {c['name']}  ({r['ticks'] / 60:.0f}s of game time, {r['walked']:.0f} tiles walked, {sum(r['got'].values())} got, {len(r['round'])} places, slowest {r['slowestMs']} ms: {r['slowestAt']})")
        wrongs = 0
        for text, fn in checks:
            try:
                wrong = fn(r)
            except Exception as e:      # a check that can't read the result has failed
                wrong = f'{type(e).__name__}: {e}'
            if wrong is None:
                passed += 1
                print(f'    pass  {text}')
            else:
                wrongs += 1
                print(f'    FAIL  {text}\n            {wrong}')
        failed += wrongs
        if wrongs and any(s.startswith('wild') for s in c['options'].get('Set', [])):
            print(f"          {r['free']} free slots in the backpack at the end; the same things grow again with --dice {r['dice']}")
        if wrongs or os.environ.get('FORAGE_VERBOSE'):
            print(f"          {r['how']}: {r['ended']!r}; {r['note2']!r}; said {r['said']}; note: {r['note']}\n          from {r['from']} to {r['end']} through {r['places']}, round {r['round']}, {r['time']}, health {r['health']}, energy {r['energy']}\n          grown {r['grown']}, in reach {r['inReach']}, picked {r['picked']}, shaken {r['shaken']}, dug {r['dug']}, got {r['got']}, left {r['left'][:12]}, far {r['leftFar'][:12]}, why {r['leftWhy']}\n          bar {r['lines'][-6:]}; {r['notes']}")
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
    print(f"\n{len(CASES)} cases, {sum(len(c['checks']) + len(ALWAYS) for c in CASES)} checks.")


if __name__ == '__main__':
    args = sys.argv[1:]
    if not args or args[0] not in ('plan', 'check', 'list'):
        sys.exit(__doc__)
    verb, args = args[0], args[1:]
    speed, only, join = 8, '', False
    while args and args[0].startswith('--'):
        opt = args.pop(0)
        if opt == '--speed':
            speed = int(args.pop(0))
        elif opt == '--only':
            only = args.pop(0)
        elif opt == '--join':
            join = True
        elif opt == '--seeds':
            more_days(args.pop(0))
        elif opt == '--dice':
            DICE = args.pop(0)
        elif opt == '--part':
            i, n = args.pop(0).split('/')
            PART = (int(i) - 1, int(n))
    if verb == 'list':
        listing()
    elif verb == 'plan':
        plan(args[0], speed, only, join)
    else:
        sys.exit(check(args[0], only, join))
