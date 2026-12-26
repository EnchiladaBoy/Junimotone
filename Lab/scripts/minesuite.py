#!/usr/bin/env python3
"""The in-game mine suite: what a descent opens on the way, run in the real game.

    minesuite.py plan  [--speed N] [--only text] [--part i/n] [--join] <name>   write the lab plan, print its path
    minesuite.py check [--only text] [--part i/n] [--join] <name>               pass or fail per check; exit 1 if any fail
    minesuite.py list                                                           the cases and what each one checks

mine-suite.sh runs the lot. Each case puts the mines' rewards back (every chest shut, every coal cart full),
puts the player on a floor and starts the descent. The checks go by the game's own record of which chests
have been taken, what's in the backpack, and what's still standing on the floor.
"""
import json, os, sys

S = os.environ.get('JUNIMOTONE_LAB', os.path.expanduser('~/junimotone-lab'))
COAL = '(O)382'
FOOD = '(O)403*10,(O)196*10'
CASES = []
PART = (0, 1)      # --part 2/4: the second of every four cases


def case(name, floor, checks, join=False, **options):
    CASES.append(dict(name=name, floor=floor, checks=checks, join=join, options=options))


def ended(text):
    return lambda r: None if r['pilotSaid'].startswith(text) and r['ended'] != 'died' else f"it said: {r['pilotSaid']} ({r['ended']})"


def done_at(floor):
    return ended(f'Mine descent done: floor {floor}')


def taken(*floors):
    return lambda r: None if set(floors) <= set(r['chestFloorsTaken']) else f"the game has these chests down as taken: {r['chestFloorsTaken']}"


def not_taken(floor):
    return lambda r: None if floor not in r['chestFloorsTaken'] else 'the chest was taken'


def got(item, least=1):
    return lambda r: None if r['gained'].get(item, 0) >= least else f"gained: {r['gained']}"


def something(r):
    if not r['gained']:
        return 'nothing in the backpack'


def value(key, want):
    return lambda r: None if r[key] == want else f"{key}: {r[key]}, expected {want}"


def at_least(key, want):
    return lambda r: None if r[key] >= want else f"{key}: {r[key]}, expected {want} or more"


def said(text):
    return lambda r: None if text in ' '.join(r['told']) else f"told the player: {r['told']}"


def quick(seconds):
    return lambda r: None if r['ticks'] <= seconds * 60 else f"{r['ticks'] / 60:.0f} seconds"


STAY = {'Mining.StopAtFloor': '{floor}'}      # the floor it starts on is the floor to stop at: only what's to be opened is left to do

for floor, item, what in [(10, '(B)506', 'boots'), (20, '(W)11', 'a sword'), (40, '(W)32', 'a slingshot'), (50, '(B)509', 'boots'), (60, '(W)21', 'a dagger'),
                          (70, '(W)33', 'a slingshot'), (80, '(B)512', 'boots'), (90, '(W)8', 'a sword'), (110, '(B)514', 'boots')]:
    case(f'the chest on floor {floor}', floor, Config=STAY, checks=[
        ('it stops at the floor it was to stop at', done_at(floor)),
        ('the chest was opened first', taken(floor)),
        (f'{what} in the backpack', got(item)),
        ('it counts one chest', value('chestsOpened', 1)),
    ])
case('the stardrop on floor 100', 100, Config=STAY, checks=[
    ('it stops at floor 100', done_at(100)),
    ('the stardrop is eaten: 34 more full energy', value('fullEnergyGained', 34)),
    ('no chest is left shut', value('chestsShut', 0)),
])
case('the Skull Key on the last floor', 120, checks=[
    ('it stops at the bottom', done_at(120)),
    ('the Skull Key is the player\'s', value('skullKey', True)),
])
case('down to the last floor, and its chest', 119, Ticks=9000, checks=[
    ('it stops at the bottom', done_at(120)),
    ('the Skull Key is the player\'s', value('skullKey', True)),
])
case('a chest on the way: opened, and on down', 10, checks=[
    ('the chest was opened', taken(10)),
    ('boots in the backpack', got('(B)506')),
    ('it went on down', at_least('floors', 1)),
])
case('a chest on the way, clearing each floor', 50, Config={'Mining.EachFloor': 'ClearIt'}, checks=[
    ('the chest was opened', taken(50)),
    ('boots in the backpack', got('(B)509')),
    ('it went on down', at_least('floors', 1)),
])
case('the last floor, its chest already had', 120, Rewards=False, RewardsTaken=True, checks=[
    ('it says there is nothing below', lambda r: None if r['ended'] == "didn't start" else f"it started: {r['ended']}"),
])
case('no chest: stops at once', 11, Config=STAY, checks=[
    ('it stops at the floor it was to stop at', done_at(11)),
    ('within a few seconds', quick(4)),
])
case('switched off', 10, Config=dict(STAY, **{'Mining.OpenChests': 'false'}), checks=[
    ('it stops', done_at(10)),
    ('the chest is left alone', not_taken(10)),
    ('and still there', value('chestsShut', 1)),
])
for floor in (12, 18, 28, 38, 52, 98, 118):
    case(f'the coal cart on floor {floor}', floor, Config=STAY, checks=[
        ('it stops at the floor it was to stop at', done_at(floor)),
        ('the cart is empty', value('cartsFull', 0)),
        ('it counts one cart', value('cartsEmptied', 1)),
        ('the coal is picked up (6 pieces)', got(COAL, 6)),
        ('none is left lying about the cart', value('coalLying', 0)),
    ])
for pickaxe, name in (('(T)IridiumPickaxe', 'an iridium pickaxe'), ('(T)Pickaxe', 'a plain pickaxe')):
    case(f'a coal cart shut in by boulders, with {name}', 28, Config=STAY, ShutIn=True, Pickaxe=pickaxe, checks=[
        ('it stops at the floor it was to stop at', done_at(28)),
        ('the cart is empty', value('cartsFull', 0)),
        # (Some may roll in behind another of the boulders, where it's left.)
        ('coal is picked up', got(COAL, 1)),
    ])
case('a chest shut in by boulders', 10, Config=STAY, ShutIn=True, checks=[
    ('it stops at the floor it was to stop at', done_at(10)),
    ('the chest is taken', taken(10)),
])
case('a coal cart on the way: emptied, and on down', 12, checks=[
    ('it counts the cart', at_least('cartsEmptied', 1)),
    ('coal in the backpack', got(COAL, 6)),
    ('it went on down', at_least('floors', 1)),
])
case('a coal cart, clearing each floor', 28, Ticks=9000, Config={'Mining.EachFloor': 'ClearIt'}, checks=[
    ('it counts the cart', at_least('cartsEmptied', 1)),
    ('coal in the backpack', got(COAL, 6)),
    ('it went on down', at_least('floors', 1)),
])
case('a full backpack: the chest is left shut', 10, PackFull=True, Config={'Mining.LeaveWhenFull': 'false', 'Mining.StopAtFloor': '10'}, checks=[
    ('it stops at floor 10', done_at(10)),
    ('the chest was not opened', not_taken(10)),
    ('its contents are still in it', value('chestsShut', 1)),
    ('it says so', said('left shut: no room in your backpack')),
])
case('a full backpack at the bottom: the Skull Key takes no room', 120, PackFull=True, Ticks=9000, checks=[
    ('the Skull Key is the player\'s', value('skullKey', True)),
    ('then it leaves, as it does with a full backpack', ended('Left the mine: ')),
])
case('a full backpack on floor 100: the stardrop takes no room', 100, PackFull=True, Config=dict(STAY, **{'Mining.LeaveWhenFull': 'false'}), checks=[
    ('it stops at floor 100', done_at(100)),
    ('the stardrop is eaten', value('fullEnergyGained', 34)),
])
# --- No empty slot: what still stacks is collected all the same. (The lab stands the rocks; the floor's own nodes are taken away.)
GOLD, COPPER, IRON, IRIDIUM, AMETHYST = '(O)384', '(O)378', '(O)380', '(O)386', '(O)66'
FULL_SAID = ('it says so, once', lambda r: None if sum('backpack is full: from here on' in t for t in r['toldAll']) == 1 else r['toldAll'])


def standing(**want):
    """How many of the rocks the lab stood there are left (n764=0: none of the gold)."""
    return lambda r: None if {k[1:]: v for k, v in want.items()}.items() <= r['rocksStanding'].items() else f"still standing: {r['rocksStanding']}"


def went_on(r):
    return None if not r['pilotSaid'].startswith('Left the mine') and r['floors'] >= 1 else f"{r['pilotSaid']}, floors {r['floors']}"


for mode in ('GoDown', 'ClearIt'):
    how = 'going down' if mode == 'GoDown' else 'clearing each floor'
    case(f'full, with a few gold ore: gold nodes are mined, {how}', 85, PackFull=True, Pack=f'{FOOD},{GOLD}*5', Rocks='764*4,290*3', Ticks=7200, Config={'Mining.StopAtFloor': '86', 'Mining.EachFloor': mode, 'Mining.DetourTiles': '60'}, checks=[
        ('it does not leave for the full backpack', went_on),
        ('all four gold nodes are mined', standing(n764=0)),
        ('and the ore is in the backpack (4 or more)', got(GOLD, 4)),
        FULL_SAID,
    ])
case('full, with a few gold ore: iron, which has no room, is left', 85, PackFull=True, Pack=f'{FOOD},{GOLD}*5', Rocks='764*2,290*4', Ticks=7200, Config={'Mining.StopAtFloor': '86', 'Mining.EachFloor': 'ClearIt', 'Mining.KnowLadderRock': 'true'}, checks=[
    ('the gold is mined', standing(n764=0)),
    ('iron nodes still stand', lambda r: None if r['rocksStanding'].get('290', 0) >= 2 else r['rocksStanding']),
])
case('full, a few of two kinds', 85, PackFull=True, Pack=f'{FOOD},{GOLD}*5,{IRON}*1', Rocks='764*2,290*2', Ticks=7200, Config={'Mining.StopAtFloor': '86', 'Mining.EachFloor': 'ClearIt'}, checks=[
    ('both are mined', standing(n764=0, n290=0)), ('gold', got(GOLD, 2)), ('iron', got(IRON, 2)),
])
case('full, with an amethyst: gems too', 20, PackFull=True, Pack=f'{FOOD},{AMETHYST}*1', Rocks='8*3', Ticks=7200, Config={'Mining.StopAtFloor': '21', 'Mining.EachFloor': 'ClearIt', 'Mining.OpenChests': 'false'}, checks=[
    ('it does not leave', went_on), ('all three are mined', standing(n8=0)), ('and in the backpack', got(AMETHYST, 3)),
])
case('full, with iridium ore, in the Skull Cavern', 145, PackFull=True, Pack=f'{FOOD},{IRIDIUM}*2', Rocks='765*3', Ticks=7200, Config={'Mining.StopAtFloor': '26', 'Mining.EachFloor': 'ClearIt', 'Mining.JumpDownHoles': 'false'}, checks=[
    ('it does not leave', went_on), ('all three are mined', standing(n765=0)), ('and in the backpack', got(IRIDIUM, 3)),
])
case('full, and nothing stacks: it leaves', 85, PackFull=True, Rocks='764*3', Ticks=9000, checks=[
    ('it leaves for that', ended('Left the mine: the backpack is full')), ('no gold is mined for nothing', lambda r: None if r['gained'].get(GOLD, 0) == 0 else r['gained']),
])
case('full, and the gold ore is a whole stack: it leaves', 85, PackFull=True, Pack=f'{FOOD},{GOLD}*999', Rocks='764*3', Ticks=9000, checks=[('it leaves for that', ended('Left the mine: the backpack is full'))])
case('full, with only copper, far below where copper is: it leaves', 95, PackFull=True, Pack=f'{FOOD},{COPPER}*5', Rocks='764*3', Ticks=9000, checks=[('it leaves for that', ended('Left the mine: the backpack is full'))])
case('full, with gold ore, but ore is not to be collected: it leaves', 85, PackFull=True, Pack=f'{FOOD},{GOLD}*5', Rocks='764*3', Ticks=9000, Config={'Mining.MineOre': 'false'}, checks=[('it leaves for that', ended('Left the mine: the backpack is full'))])
case('full, and nothing stacks, but it is to keep going', 85, PackFull=True, Rocks='764*4', Ticks=7200, Config={'Mining.LeaveWhenFull': 'false', 'Mining.StopAtFloor': '86'}, checks=[
    ('it goes on down', went_on), ('most of the gold still stands', lambda r: None if r['rocksStanding'].get('764', 0) >= 2 else r['rocksStanding']),
])
case('the treasure room on Skull Cavern floor 100', 220, Config={'Mining.StopAtFloor': '100'}, checks=[
    ('it stops at floor 100', done_at(100)),
    ('the chest was opened', taken(220)),
    ('something in the backpack', something),
    ('no chest is left shut', value('chestsShut', 0)),
])
case('two chests on Skull Cavern floor 200', 320, Config={'Mining.StopAtFloor': '200'}, checks=[
    ('it stops at floor 200', done_at(200)),
    ('both were opened', value('chestsOpened', 2)),
    ('no chest is left shut', value('chestsShut', 0)),
])
case('three chests on Skull Cavern floor 300', 420, Config={'Mining.StopAtFloor': '300'}, checks=[
    ('it stops at floor 300', done_at(300)),
    ('all three were opened', value('chestsOpened', 3)),
    ('no chest is left shut', value('chestsShut', 0)),
])
# Leaving, from as far off as the floor goes: by whichever ladder is nearer. (Floors 19, 59 and 99 are the spiral: one
# corridor three tiles wide that winds all the way in. The floors are the same in every run.)
def left_by(way, floor):
    def check(r):
        down = r['deepest'] > floor
        if r['place'] != 'Mine':
            return f"it ended in {r['place']}: {r['pilotSaid']}"
        return None if down == (way == 'down') else f"it left by the ladder {'down' if down else 'up'} (up {r['ladderUpAway']} tiles away, down {r['ladderDownAway']})"
    return check


LEFT = ended("Left the mine: it's time to go home")
for floor, seed in [(19, 1), (59, 1), (99, 1), (46, 1), (23, 2)]:
    case(f'leaving floor {floor}: the ladder down is nearer', floor, SameFloors=True, Seed=seed, LeaveFrom=400, LadderAway=10, Ticks=7200, checks=[
        ('it leaves', LEFT), ('down, and out from the next floor', left_by('down', floor)), ('at once', quick(15))])
for floor, seed, up, down in [(59, 2, 20, 45), (46, 2, 12, 40), (23, 1, 10, 10)]:
    case(f'leaving floor {floor}: the ladder up is nearer', floor, SameFloors=True, Seed=seed, LeaveFrom=up, LadderAway=down, Ticks=7200, checks=[
        ('it leaves', LEFT), ('up', left_by('up', floor)), ('at once', quick(20))])
for floor, seed, what in [(19, 2, 'the whole spiral'), (99, 2, 'the whole spiral, a boulder across it')]:
    case(f'leaving floor {floor}: {what}', floor, SameFloors=True, Seed=seed, LeaveFrom=400, Ticks=9000, checks=[
        ('it leaves', LEFT), ('up', left_by('up', floor)), ('without going astray', lambda r: None if r['tilesWalked'] <= r['ladderUpAway'] * 1.1 else f"{r['tilesWalked']} tiles walked, the ladder is {r['ladderUpAway']} away"), ('in good time', quick(90))])
for floor, seed in [(19, 1), (19, 4), (19, 5), (59, 1), (99, 2), (99, 4)]:
    case(f'down the spiral, floor {floor}, seed {seed}', floor, SameFloors=True, Seed=seed, Ticks=9000, Config={'Mining.StopAtFloor': str(floor + 1), 'Mining.OpenChests': 'false'}, checks=[
        ('it gets down', done_at(floor + 1)), ('in good time', quick(75)), ('nothing walked past and come back for', value('cameBackFor', 0))])
for floor, seed in [(19, 1), (99, 2), (26, 2), (47, 1)]:
    case(f'clearing floor {floor}, seed {seed}', floor, SameFloors=True, Seed=seed, Ticks=12000, Config={'Mining.StopAtFloor': str(floor + 1), 'Mining.OpenChests': 'false', 'Mining.EachFloor': 'ClearIt'}, checks=[
        ('it gets down', done_at(floor + 1)), ('with something to show for it', something), ('all but nothing walked past and come back for', lambda r: None if r['cameBackFor'] <= 1 else f"{r['cameBackFor']} times")])

case('as a farmhand: a chest', 10, join=True, Config=STAY, checks=[
    ('it stops at floor 10', done_at(10)),
    ('the chest was opened', taken(10)),
    ('boots in the backpack', got('(B)506')),
])
case('as a farmhand: a coal cart', 12, join=True, Config=STAY, checks=[
    ('it stops at floor 12', done_at(12)),
    ('the coal is picked up', got(COAL, 6)),
])
case('as a farmhand: full, with a few gold ore', 85, join=True, PackFull=True, Pack=f'{FOOD},{GOLD}*5', Ticks=7200, Config={'Mining.StopAtFloor': '90', 'Mining.EachFloor': 'ClearIt'}, checks=[
    ('it does not leave for the full backpack', went_on), FULL_SAID,
])
case('as a farmhand: leaving, the ladder down is nearer', 59, join=True, LeaveFrom=400, LadderAway=10, Ticks=9000, checks=[
    ('it leaves', LEFT), ('down, and out from the next floor', left_by('down', 59)), ('at once', quick(20)),
])
case('as a farmhand: the Skull Key', 120, join=True, checks=[
    ('it stops at the bottom', done_at(120)),
    ('the Skull Key is the player\'s', value('skullKey', True)),
])


# ---------------------------------------------------------------- plan, check, list
def chosen(only, join):
    wanted = [text.strip().lower() for text in only.split('|') if text.strip()]
    return [c for c in CASES if c['join'] == join and (not wanted or any(text in c['name'].lower() for text in wanted))][PART[0]::PART[1]]


def plan(name, speed, only, join):
    scenarios = []
    for c in chosen(only, join):
        sc = dict(Name=c['name'], Kind='descent', MineLevel=c['floor'], Ticks=5400, Weapon='(W)4', Pickaxe='(T)IridiumPickaxe', Pack=FOOD,
                  MaxHealth=150, MaxEnergy=270, Rewards=True, OnDeath='revive', Verbose=True, Seed=1)
        sc.update(c['options'])
        sc['Config'] = {k: v.replace('{floor}', str(c['floor'])) for k, v in sc.get('Config', {}).items()}
        scenarios.append(sc)
    path = f'{S}/lab/plans/{name}.json'
    json.dump(dict(Out=f'{S}/lab/out/{name}.jsonl', Trace=f'{S}/lab/out/{name}.trace', Speed=speed, DrawEvery=30, Join='127.0.0.1' if join else '', Scenarios=scenarios),
              open(path, 'w'), indent=1)
    if join:
        host = dict(Out=f'{S}/lab/out/{name}-host.jsonl', Ready=f'{S}/lab/out/{name}.ready', Speed=speed, DrawEvery=30, Season='spring', Day=5, ClockStop=700)
        json.dump(host, open(f'{S}/lab/plans/{name}-host.json', 'w'), indent=1)
    print(path)


def check(name, only, join):
    results = {}
    path = f'{S}/lab/out/{name}.jsonl'
    if os.path.exists(path):
        for line in open(path):
            r = json.loads(line)
            if r.get('kind') == 'descent':
                results[r['name']] = r
    passed = failed = 0
    for c in chosen(only, join):
        r = results.get(c['name'])
        if r is None:
            print(f"  FAIL  {c['name']}: the game gave no result for it")
            failed += len(c['checks'])
            continue
        print(f"  {c['name']}  ({r['ticks'] / 60:.0f}s, floors {r['floors']}, hits {r['hits']})")
        wrongs = 0
        for text, fn in c['checks']:
            try:
                wrong = fn(r)
            except Exception as e:
                wrong = f'{type(e).__name__}: {e}'
            print(f'    pass  {text}' if wrong is None else f'    FAIL  {text}\n            {wrong}')
            passed += wrong is None
            wrongs += wrong is not None
        failed += wrongs
        if wrongs:
            print(f"          ended: {r['ended']} | {r['pilotSaid']} | told: {r['told']}\n          coal lying at: {r['coalAt']}\n          {r['state']}")
    print(f"\n{passed} checks passed, {failed} failed, in {len(chosen(only, join))} cases.")
    return 1 if failed else 0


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
        elif opt == '--part':
            i, n = args.pop(0).split('/')
            PART = (int(i) - 1, int(n))
    if verb == 'list':
        for c in CASES:
            print(f"  {c['name']}")
            for text, _ in c['checks']:
                print(f'      {text}')
        print(f"\n{len(CASES)} cases, {sum(len(c['checks']) for c in CASES)} checks.")
    elif verb == 'plan':
        plan(args[0], speed, only, join)
    else:
        sys.exit(check(args[0], only, join))
