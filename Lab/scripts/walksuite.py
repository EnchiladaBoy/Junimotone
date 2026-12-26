#!/usr/bin/env python3
"""The in-game walking suite: the walk to a person picked on the People list, run in the real game.

    walksuite.py plan  [--speed N] [--only text] [--part i/n] [--join] <name>   write the lab plans; print a line for each game to run
                                                           (--join: the cases for a farmhand's game, with plans for the host's)
    walksuite.py check [--only text] [--part i/n] [--join] <name>               read the lab's results; pass or fail per check; exit 1 if any fail
    walksuite.py list                                              the cases and what each one checks

walk-suite.sh runs the lot. Each case puts the farmer and a villager somewhere, sets the clock and starts the
walk the way the Go button does. Places are named by where a way lands ("Town<BusStop" is in town, where the
road from the bus stop comes in) or by what the game knows of the villager ("home", "sched": where their
schedule has them at that time), so no case depends on a tile number picked by hand. The checks read what
the lab wrote down afterwards: where the farmer is, how far from the villager, the places walked through.
"""
import json, os, re, sys

S = os.environ.get('JUNIMOTONE_LAB', os.path.expanduser('~/junimotone-lab'))
CASES = []
PART = (0, 1)      # --part 2/4: the second of every four cases


def no_hitch(r):
    """No tick of the walk's own took longer than two frames (compiling what runs for the first time left out)."""
    ms = [(float(m[1]) - float(m[2]), text) for text in r['slow'] if (m := re.match(r'WalkPilot.*?: ([\d.]+) ms, ([-\d.]+) of them compiling', text))]
    worst = max(ms, default=(0, ''))
    return None if worst[0] < 33 else worst[1]


def case(group, name, checks, farmhand=False, host=None, **options):
    """host: for a farmhand's case, what the host's copy of the game does with its farm ("clear" or "box": see LabHost)."""
    checks = checks + [('no hitch', no_hitch)]
    CASES.append(dict(group=group, name=name, checks=checks, farmhand=farmhand, host=host or 'clear', options=options))


# ---------------------------------------------------------------- checks (each returns None, or what's wrong)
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


def reached(r):
    if r['note'] is not None:
        return f"the lab had to end it ({r['note']}): {r['ended']}"
    if not r['reached']:
        return f"it said: {r['ended']}"
    if r['distance'] != 1:
        return f"the farmer is at {r['end']} and they're at {r['them']}: {r['distance']} tiles apart"


def facing_them(r):
    if r['facing'] not in r['toward']:
        return f"facing {'up right down left'.split()[r['facing']]}, and they're {r['end']} -> {r['them']}"


def said(text):
    def check(r):
        if not r['ended'].startswith(text):
            return f"it said: {r['ended']}"
    return check


def through(*places):
    def check(r):
        if r['places'] != list(places):
            return f"it went {' > '.join(r['places'])}"
    return check


def ends_in(place):
    def check(r):
        if r['endPlace'] != place:
            return f"the farmer is in {r['endPlace']}"
    return check


def stopped(text, by=206):
    def check(r):
        if r['note'] is not None:
            return f"the lab had to end it ({r['note']})"
        if not r['ended'].startswith(text):
            return f"it said: {r['ended']}"
        if r['reached']:
            return 'it says it got there'
        if r['ticks'] > by:
            return f"it took until tick {r['ticks']}"
    return check


def never_set_off(text):
    def check(r):
        if r['note'] != "didn't start":
            return f"it set off: {r['ended']} ({r['places']})"
        if text not in r['hud']:
            return f"it said: {r['hud']}"
        if r['end'] != r['from']:
            return f"the farmer moved from {r['from']} to {r['end']}"
    return check


def count(what, key, want):
    def check(r):
        got = r[key]
        if not (want(got) if callable(want) else got == want):
            return f"{what}: {got}"
    return check


def game_said(text):
    def check(r):
        if text not in r['shut']:
            return f"the game's words it passed on: {r['shut']!r}; it said: {r['ended']}"
    return check


def not_the_other_two(r):
    if r['mining'] or r['farming']:
        return f"mine descent running: {r['mining']}, farm chores running: {r['farming']}"


# ---------------------------------------------------------------- the cases
# --- Getting there
case('Getting there', 'from the south end of town, with the toolbar at the top', From='Town<Beach', Target='Lewis', Put='Town<BusStop', Zoom=0.75, Drawn=True, checks=[
    ('it got there', reached), ('the bar is never over the toolbar', bar_clear('WalkPilot'))])
case('Getting there', 'across town', From='Town<BusStop', Target='Lewis', Put='Town<Beach', checks=[
    ('it ends beside them', reached),
    ('facing them', facing_them),
    ('without leaving town', through('Town')),
    ('it says so', said("You've reached Lewis")),
])
case('Getting there', 'from the farm to town, by the bus stop', From='Farm', Target='Abigail', Put='Town<Beach', checks=[
    ('it ends beside them', reached),
    ('by the bus stop, not round by the backwoods', through('Farm', 'BusStop', 'Town')),
    ('facing them', facing_them),
])
case('Getting there', 'out of the farmhouse first', From='FarmHouse', Target='Abigail', Put='BusStop<Town', checks=[
    ('it ends beside them', reached),
    ('facing them', facing_them),
    ('out of the door, across the farm, to the bus stop', through('FarmHouse', 'Farm', 'BusStop')),
])
case('Getting there', 'five places: the farmhouse to the beach', From='FarmHouse', Target='Elliott', Put='Beach<Town', checks=[
    ('it ends beside them', reached),
    ('facing them', facing_them),
    ('farm, bus stop, town, beach', through('FarmHouse', 'Farm', 'BusStop', 'Town', 'Beach')),
])
case('Getting there', 'into an open shop through its door', From='Town<BusStop', Target='Pierre', Put='sched', StartTime=1000, checks=[
    ('it ends beside them', reached),
    ('facing them', facing_them),
    ('through the shop door', through('Town', 'SeedShop')),
    ('one door opened', count('doors pressed', 'doors', 1)),
])
case('Getting there', "into the carpenter's on the mountain", From='Town<BusStop', Target='Robin', Put='sched', StartTime=1000, checks=[
    ('it ends beside them', reached),
    ('facing them', facing_them),
    ('up the mountain and in at the door', through('Town', 'Mountain', 'ScienceHouse')),
])
case('Getting there', 'into the saloon in the evening', From='Town<BusStop', Target='Gus', Put='sched', StartTime=1800, checks=[
    ('it ends beside them', reached),
    ('facing them', facing_them),
    ('in at the saloon door', through('Town', 'Saloon')),
])
case('Getting there', 'into a room behind a door inside the house', From='Town<BusStop', Target='Abigail', Put='home', Unlocked=True, StartTime=1000, checks=[
    ('it ends beside them, in their room', reached),
    ('facing them', facing_them),
    ('it opened the doors inside on the way', count('inside doors opened', 'insideDoors', lambda n: n >= 1)),
    ('in the shop', ends_in('SeedShop')),
])
# --- Minecarts
by_cart, on_foot = ('one minecart taken', count('minecarts taken', 'carts', 1)), ('no minecart taken', count('minecarts taken', 'carts', 0))
SMITH = dict(Target='Clint', Put='sched', StartTime=1000)
case('Minecarts', 'the farm to the smith', From='Farm', Rails=True, **SMITH, checks=[('it ends beside them', reached), by_cart, ('from the bus stop to the far side of town', through('Farm', 'BusStop', 'Town', 'Blacksmith'))])
case('Minecarts', 'the same with the minecarts not running', From='Farm', **SMITH, checks=[('it ends beside them', reached), on_foot, ('on foot', through('Farm', 'BusStop', 'Town', 'Blacksmith'))])
case('Minecarts', 'the mines to the smith', From='Mine@18,10', Rails=True, **SMITH, checks=[('it ends beside them', reached), by_cart, ('straight to town', through('Mine', 'Town', 'Blacksmith'))])
case('Minecarts', 'the same with the minecarts not running, down the mountain', From='Mine@18,10', Date='spring 10', **SMITH, checks=[('it ends beside them', reached), on_foot, ('on foot', through('Mine', 'Mountain', 'Town', 'Blacksmith'))])
case('Minecarts', 'the same in the first days, with the landslide across the road', From='Mine@18,10', Date='spring 3', **SMITH, checks=[('it says so, and stays put', said("Can't walk to Clint: the way is blocked in")), ('in the mines', ends_in('Mine'))])
case('Minecarts', 'the smith to the farm', From='Town@94,83', Rails=True, Target='Robin', Put='Farm', checks=[('it ends beside them', reached), by_cart, ('by the bus stop', through('Town', 'BusStop', 'Farm'))])
case('Minecarts', 'the farm to the quarry', From='Farm', Rails=True, Target='Linus', Put='Mountain@112,20', checks=[('it ends beside them', reached), by_cart, ('straight there', through('Farm', 'BusStop', 'Mountain'))])
case('Minecarts', 'not where it would be the long way round', From='Town<BusStop', Rails=True, Target='Lewis', Put='Town<Mountain', checks=[('it ends beside them', reached), on_foot, ('without leaving town', through('Town'))])
case('Minecarts', 'nor to the shop just up the road', From='BusStop<Farm', Rails=True, Target='Pierre', Put='sched', StartTime=1000, checks=[('it ends beside them', reached), on_foot, ('on foot', through('BusStop', 'Town', 'SeedShop'))])
case('Minecarts', 'someone who moves on while the farmer is on their way to the cart', From='Farm', Rails=True, Target='Clint', Put='Town@94,83', Act='move@500:Town<BusStop', checks=[('it ends beside them', reached)])
case('Minecarts', 'Esc while the cart asks where to', From='Mine@18,10', Rails=True, **SMITH, Act='esc@cart', checks=[('it stops', said('Walking stopped')), ('in the mines', ends_in('Mine'))])

case('Getting there', 'from the farm\'s side of the backwoods to the mountain, straight on', From='Backwoods<Farm', Target='Linus', Put='Mountain<Backwoods', checks=[
    ('reached them', reached), ('through the backwoods, not back round by the town', through('Backwoods', 'Mountain'))])
case('Getting there', 'into the forest from the top of town', From='Town<Mountain', Target='Leah', Put='Forest<Farm', checks=[
    ('it ends beside them', reached),
    ('facing them', facing_them),
    ('down through town', through('Town', 'Forest')),
])

# --- Keeping track
PENNED = dict(From='FarmHouse', Target='Abigail', Put='Farm<BusStop')


def gate(state, opened):
    def check(r):
        if (r['gate'], r['gates']) != (state, opened):
            return f"the gate is {r['gate']}, and it opened {r['gates']}"
    return check


case('Gates', 'someone in a pen with a shut gate', Pen='3', **PENNED, checks=[
    ('it gets there', reached),
    ('facing them', facing_them),
    ('it opened the gate and shut it again', gate('shut', 1)),
])
case('Gates', 'someone right behind the gate', Pen='2', **PENNED, checks=[
    ('it gets there', reached),
    ('it opened the one gate', lambda r: None if r['gates'] == 1 else f"it opened {r['gates']}"),
])
case('Gates', 'a gate that stands open is left open', Pen='3 open', **PENNED, checks=[
    ('it gets there', reached),
    ('the gate is as it was', gate('open', 0)),
])
case('Gates', 'a pen with no gate', Pen='3 none', **PENNED, checks=[
    ('it goes to the farm, and says something is in the way', said("Can't get to Abigail from here: something is in the way")),
])


case('Keeping track', 'someone walking is caught up with', From='Town<BusStop', Target='Lewis', Put='Town<Mountain', Act='walkto@1:Town<Beach', checks=[
    ('it ends beside them, wherever they had got to', reached),
])
case('Keeping track', 'someone who moves on within the place', From='Farm', Target='Abigail', Put='Town<Mountain', Act='move@400:Town<Beach', checks=[
    ('it ends beside them where they are now', reached),
    ('the same way into town', through('Farm', 'BusStop', 'Town')),
])
case('Keeping track', 'someone who leaves for another place', From='Town<BusStop', Target='Abigail', Put='Town<Beach', Act='move@300:Mountain<Town', checks=[
    ('it ends beside them', reached),
    ('it followed them up the mountain', through('Town', 'Mountain')),
])
case('Keeping track', 'someone who comes to meet you', From='Farm', Target='Abigail', Put='Town<Beach', Act='move@200:BusStop<Town', checks=[
    ('it ends beside them', reached),
    ('it stopped at the bus stop, and did not go on to where they had been', through('Farm', 'BusStop')),
])

# --- Shut ways: as far as it can, and why
case('Shut ways', 'a shop before it opens', From='Town<BusStop', Target='Abigail', Put='SeedShop<Town', StartTime=700, checks=[
    ('it stops, and passes on what the game said', said("Couldn't get to Abigail: It's locked")),
    ('with the opening hours', game_said('9:00')),
    ('it went as far as the door', count('doors pressed', 'doors', lambda n: n >= 1)),
    ('and no further', ends_in('Town')),
    ('it does not say it got there', count('reached', 'reached', False)),
])
case('Shut ways', "a bedroom you aren't friends enough for", From='Town<BusStop', Target='Abigail', Put='home', Hearts=0, StartTime=1000, checks=[
    ('it stops, and passes on what the game said', said("Couldn't get to Abigail: You're not good enough friends")),
    ('inside the shop, at their door', ends_in('SeedShop')),
    ('it does not say it got there', count('reached', 'reached', False)),
])

# --- No way on foot
case('No way', 'someone in the desert', From='Farm', Target='Sandy', checks=[
    ('it says there is no way on foot, and does not move', never_set_off('no way on foot')),
])
case('No way', 'someone who is away', From='Farm', Target='Willy', checks=[
    ('it says they are away, and does not move', never_set_off("they're away")),
])

# --- Stopping
FAR = dict(From='Town<BusStop', Target='Lewis', Put='Town<Beach')
for what, act, text in [('Esc', 'esc', 'Walking stopped'), ('a menu opening', 'menu', 'Walking stopped: a menu opened'),
                        ('a cutscene starting', 'event', 'Walking stopped: something is happening'), ('being hurt', 'hurt', 'Walking stopped: you were hurt')]:
    case('Stopping', f'{what} stops it', Act=f'{act}@200', **FAR, checks=[
        ('it stops within a tenth of a second, and says why', stopped(text)),
        ('where it was', ends_in('Town')),
    ])
case('Stopping', "the player's movement keys take over", Act='steer@200:120', **FAR, checks=[
    ('while the keys are held it does not walk', count('pixels walked', 'steerMoved', lambda d: d <= 8)),
    ('afterwards it carries on and gets there', reached),
])
for key, what in [('F5', 'the mine descent key'), ('F10', 'the farm chores key')]:
    case('Stopping', f'{what} stops it, and starts nothing', Act=f'key@200:{key}', **FAR, checks=[
        ('it stops', stopped('Walking stopped', by=260)),
        ('neither of the other two has started', not_the_other_two),
    ])

# --- The real thing
case('The real thing', 'the Go button, clicked in the People list', From='Town<BusStop', Target='Abigail', Put='Town<Beach', ClickGo=True, checks=[
    ('the People key opened the list and the click on Go started the walk', lambda r: None if r['note'] is None and r['places'] else f"{r['note']}: {r['notes']}"),
    ('it ends beside them', reached),
])

# --- Co-op, as a farmhand (walk-suite.sh --join)
# A farm the host has just made is strewn with rocks, weeds and trees, differently every time, and now and
# then so that the cabin is walled off from the rest (2 runs in 17 while this was being written, each of
# which the walk rightly refused). So the host's farm is cleared for the cases about walking, and walled in
# on purpose for the case about being walled in.
case('Co-op', 'to a villager placed by their schedule', farmhand=True, From='here', Target='Linus', StartTime=700, Ticks=14000, checks=[
    ('it is a farmhand', lambda r: None if r['farmhand'] else 'this ran on the host'),
    ('it ends beside them', reached),
    ('out of the cabin and off the farm', lambda r: None if len(r['places']) >= 3 and r['places'][1] == 'Farm' else f"it went {' > '.join(r['places'])}"),
])
case('Co-op', 'to the player hosting the farm', farmhand=True, From='here', Target='host', StartTime=700, checks=[
    ('it is a farmhand', lambda r: None if r['farmhand'] else 'this ran on the host'),
    ('it ends beside them', reached),
    ('in the farmhouse', ends_in('FarmHouse')),
])
case('Co-op', 'to the smith, with the minecarts running', farmhand=True, host='carts', From='here', Target='Clint', StartTime=700, Ticks=14000, checks=[
    # (It's seven in the morning there, and the smith opens at nine: as far as his door.)
    ('it is a farmhand', lambda r: None if r['farmhand'] else 'this ran on the host'), by_cart, ('to his door', said("Couldn't get to Clint: It's locked")), ('in town', ends_in('Town')),
])
case('Co-op', 'a cabin walled in by what the farm is strewn with', farmhand=True, host='box', From='here', Target='Linus', StartTime=700, checks=[
    ('it is a farmhand', lambda r: None if r['farmhand'] else 'this ran on the host'),
    ('it says the way is blocked, and where', said("Can't walk to Linus: the way is blocked in")),
    ('it does not say there is no way on foot, as it does for the desert', lambda r: None if 'no way on foot' not in r['ended'] else r['ended']),
    ('at once', count('ticks', 'ticks', lambda t: t <= 5)),
    ('the farmer has not left the cabin', lambda r: None if r['end'] == r['from'] else f"from {r['from']} to {r['end']}"),
    ('it does not say it got there', count('reached', 'reached', False)),
])


# ---------------------------------------------------------------- plan, check, list
def label(c):
    return f"{c['group']}: {c['name']}"


def chosen(only, farmhand):
    """The cases whose name has the text in it (several texts can be given, with | between them)."""
    wanted = [text.strip().lower() for text in only.split('|') if text.strip()]
    return [c for c in CASES if c['farmhand'] == farmhand and (not wanted or any(text in label(c).lower() for text in wanted))][PART[0]::PART[1]]


def rounds(name, only, join):
    """The cases in the games they're run in: one game for single-player; for co-op, one per kind of farm the host makes."""
    cases = chosen(only, join)
    if not join:
        return [(name, None, cases)]
    farms = []
    for c in cases:
        if c['host'] not in farms:
            farms.append(c['host'])
    return [(f'{name}-{farm}', farm, [c for c in cases if c['host'] == farm]) for farm in farms]


def plan(name, speed, only, join):
    """Writes the plans, and prints one line for each game to run: its name, its plan, and for co-op the host's plan."""
    for run, farm, cases in rounds(name, only, join):
        scenarios = []
        for c in cases:
            sc = dict(Name=label(c), Kind='walk', Ticks=9000, StartTime=1000, Verbose=name.startswith('v'))
            sc.update(c['options'])
            scenarios.append(sc)
        path = f'{S}/lab/plans/{run}.json'
        json.dump(dict(Out=f'{S}/lab/out/{run}.jsonl', Trace=f'{S}/lab/out/{run}.trace', Speed=speed, DrawEvery=30, Join='127.0.0.1' if join else '', Scenarios=scenarios),
                  open(path, 'w'), indent=1)
        if farm is None:
            print(f'{run}\t{path}')
            continue
        # The host's copy of the game (which has no Junimotone): it holds the clock in the morning.
        host = dict(Out=f'{S}/lab/out/{run}-host.jsonl', Ready=f'{S}/lab/out/{run}.ready', Speed=speed, DrawEvery=30, Season='spring', Day=5, ClockStop=700, Farm=farm)
        json.dump(host, open(f'{S}/lab/plans/{run}-host.json', 'w'), indent=1)
        print(f'{run}\t{path}\t{S}/lab/plans/{run}-host.json')


def check(name, only, join):
    results = {}
    for run, _, _ in rounds(name, only, join):
        path = f'{S}/lab/out/{run}.jsonl'
        if os.path.exists(path):
            for line in open(path):
                r = json.loads(line)
                if r.get('kind') == 'walk':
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
            print(f"  FAIL  {c['name']}: the game gave no result for it")
            failed += len(c['checks'])
            continue
        print(f"  {c['name']}  ({r['ticks'] / 60:.0f}s of game time, {r['walked']:.0f} tiles walked, {' > '.join(r['places']) or 'nowhere'})")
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
                print(f'    FAIL  {text}\n            {wrong}')
        failed += wrongs
        if wrongs or os.environ.get('WALK_VERBOSE'):
            print(f"          ended: {r['ended']!r}  hud: {r['hud']!r}  note: {r['note']}\n          from {r['from']} to {r['end']}, them {r['them']}; doors {r['doors']}, inside {r['insideDoors']}, "
                  f"stuck {r['stuck']}, replans {r['replans']}; notes {r['notes']}")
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
        listing()
    elif verb == 'plan':
        plan(args[0], speed, only, join)
    else:
        sys.exit(check(args[0], only, join))
