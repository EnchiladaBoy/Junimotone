#!/usr/bin/env python3
"""The in-game rod suite: fishing on and on with energy that runs out, run in the real game.

    rodsuite.py plan  [--speed N] [--only text] [--part i/n] <name>   write the lab plan, print its path
    rodsuite.py check [--only text] [--part i/n] <name>               pass or fail per check; exit 1 if any fail
    rodsuite.py list                                                  the cases and what each one checks

rod-suite.sh runs the lot. Each case stands the farmer at the test pond with so much energy and such a
backpack, makes one cast, and leaves the rest to the mod. The checks go by what the lab saw being eaten,
what's gone from the backpack, how many casts and catches there were, and what's in hand at the end.
"""
import json, os, sys

S = os.environ.get('JUNIMOTONE_LAB', os.path.expanduser('~/junimotone-lab'))
CASES = []
PART = (0, 1)
SALAD, LEEK, YAMS, HASH, COLA, DISH, SARDINE, SEAWEED, COFFEE = '(O)196', '(O)20', '(O)208', '(O)210', '(O)167', '(O)242', '(O)131', '(O)152', '(O)395'


def case(name, checks, **options):
    CASES.append(dict(name=name, checks=checks, options=options))


def eaten(r):
    return [m.split('@')[0] for m in r['meals']]


def ate(item, least=1):
    return lambda r: None if set(eaten(r)) == {item} and len(eaten(r)) >= least and r['gone'].get(item, 0) == len(eaten(r)) else f"eaten: {r['meals']}, gone: {r['gone']}"


def before(energy):
    return lambda r: None if r['meals'] and all(int(m.split('@')[1]) < energy for m in r['meals']) else f"eaten: {r['meals']}"


def said(text):
    return lambda r: None if text in r['told'] else f"told: {r['told']}"


ate_nothing = ('nothing is eaten', lambda r: None if not r['meals'] and not r['gone'] else f"eaten: {r['meals']}, gone: {r['gone']}")
fished_on = ('it goes on fishing afterwards', lambda r: None if r['landedAfter'] >= 2 and r['note'] is None else f"{r['landedAfter']} landed after it, {r['note']}")
stopped = ('it stops by itself', lambda r: None if r['note'] == 'it stopped fishing by itself' else f"{r['note']}, {r['casts']} casts")
TIRED = 'Stopped fishing: not enough energy for another cast'
# (Always: whatever happened, the farmer isn't worn out, and has the rod in hand with the toolbar on its row.)
ALWAYS = [
    ('never worn out', lambda r: None if r['lowest'] > 0 and not r['exhausted'] else f"down to {r['lowest']}"),
    ('the rod in hand again', lambda r: None if r['rodInHand'] else 'something else is in hand'),
    ('the toolbar on the row it was', lambda r: None if r['rowSame'] else 'another row is in front'),
]

case('salad when tired', Energy=40, Pack=f'{SALAD}*5', checks=[('it eats salad', ate(SALAD)), ('under 30 energy, not before', before(30)), fished_on])
case('the food on the third row', Energy=40, Pack=f'{SALAD}*5', Spread=True, checks=[('it eats salad', ate(SALAD)), fished_on])
case('several small ones', Energy=32, Pack='(O)16*30', Ticks=9000, checks=[('it eats more than one', ate('(O)16', 2)), fished_on])
case('the last one', Energy=40, Pack=f'{SALAD}*1', Ticks=12000, checks=[('it eats it', ate(SALAD)), ('and fishes on', lambda r: None if r['landedAfter'] >= 2 else r['landedAfter'])])
case('until it is all gone', Energy=24, Pack=f'{LEEK}*2', Ticks=20000, checks=[('it eats both', ate(LEEK, 2)), stopped, ('it says why', said(TIRED + ', and nothing to eat'))])
case('the cheapest first', Energy=40, Pack=f'{SALAD}*3,{LEEK}*3', checks=[('the leeks', ate(LEEK)), fished_on])
case('a drink', Energy=28, Pack=f'{COLA}*10', checks=[('it drinks', ate(COLA)), fished_on])
case('eating early, by the setting', Energy=140, Pack=f'{SALAD}*5', Config={'FishingEatEnergy': '120'}, checks=[('it eats', ate(SALAD)), ('under 120', before(120)), fished_on])
case('nothing to eat', Energy=40, Pack='(O)388*50', Ticks=12000, checks=[ate_nothing, stopped, ('it says why', said(TIRED + ', and nothing to eat'))])
case('only fish and seaweed', Energy=40, Pack=f'{SARDINE}*5,{SEAWEED}*5', Ticks=12000, checks=[ate_nothing, stopped, ('it says why', said(TIRED + ', and nothing to eat'))])
case('only coffee, which is not worth a cast', Energy=40, Pack=f'{COFFEE}*5', Ticks=12000, checks=[ate_nothing, stopped])
case('only food dearer than allowed', Energy=40, Pack=f'{SALAD}*5', Config={'FishingFoodPriceCap': '50'}, Ticks=12000, checks=[ate_nothing, stopped])
case('switched off', Energy=40, Pack=f'{SALAD}*5', Config={'FishingEatFood': 'false'}, Ticks=12000, checks=[ate_nothing, stopped, ('it says why, and no more', said(TIRED))])
case('Keep fishing switched off', Energy=20, Pack=f'{SALAD}*5', Config={'FishingMode': 'Custom', 'KeepFishing': 'false'}, Ticks=6000, checks=[ate_nothing, ('one cast', lambda r: None if r['casts'] == 1 else r['casts'])])
case('a fishing meal still at work: not undone by another', Energy=40, Pack=f'{HASH}*3,{YAMS}*3', EffectOf=DISH, checks=[
    ('it eats the one with no effect of its own', ate(YAMS)), ("the Dish O' The Sea is still on", lambda r: None if any('food' in b for b in r['buffs']) else r['buffs']), fished_on])
case('no effect on: then the cheaper one', Energy=40, Pack=f'{HASH}*3,{YAMS}*3', checks=[('hashbrowns', ate(HASH)), fished_on])
case('the player facing the water by themselves', Energy=40, Pack=f'{SALAD}*5', Config={'FishingMode': 'Custom', 'AimCast': 'false'}, checks=[('it eats salad', ate(SALAD)), ('every cast goes the same way', lambda r: None if len(r['facings']) == 1 else r['facings']), fished_on])
case('walking off in the middle of a meal', Energy=24, Pack=f'{SALAD}*5', Act='walk', Ticks=6000, checks=[('it has eaten once', lambda r: None if len(r['meals']) == 1 else r['meals']), ('no more casts', lambda r: None if r['castsAfterAct'] == 0 else r['castsAfterAct'])])
case('a menu opened in the middle of a meal', Energy=24, Pack=f'{SALAD}*5', Act='menu', Ticks=2400, checks=[('no more casts', lambda r: None if r['castsAfterAct'] == 0 else r['castsAfterAct'])])
case('time to go home in the middle of a meal', Energy=24, Pack=f'{SALAD}*5', Act='home', Ticks=6000, checks=[('it has eaten once', lambda r: None if len(r['meals']) == 1 else r['meals']), ('no more casts', lambda r: None if r['castsAfterAct'] == 0 else r['castsAfterAct'])])


# ---------------------------------------------------------------- plan, check, list
def chosen(only):
    wanted = [text.strip().lower() for text in only.split('|') if text.strip()]
    return [c for c in CASES if not wanted or any(text in c['name'].lower() for text in wanted)][PART[0]::PART[1]]


def plan(name, speed, only):
    scenarios = []
    for c in chosen(only):
        sc = dict(Name=c['name'], Kind='fishing', Fish='(O)137', Ticks=7200, Seed=1)
        sc.update(c['options'])
        sc['Config'] = {'AutoFishing': 'true', 'FishingMode': 'Auto', 'AimCast': 'true', 'KeepFishing': 'true', 'FishingEatFood': 'true', 'FishingEatEnergy': '30', 'FishingFoodPriceCap': '300', **sc.get('Config', {})}
        scenarios.append(sc)
    path = f'{S}/lab/plans/{name}.json'
    json.dump(dict(Out=f'{S}/lab/out/{name}.jsonl', Trace=f'{S}/lab/out/{name}.trace', Speed=speed, DrawEvery=30, Scenarios=scenarios), open(path, 'w'), indent=1)
    print(path)


def check(name, only):
    results = {}
    path = f'{S}/lab/out/{name}.jsonl'
    if os.path.exists(path):
        for line in open(path):
            r = json.loads(line)
            if r.get('kind') == 'fishing':
                results[r['name']] = r
    passed = failed = 0
    for c in chosen(only):
        checks = c['checks'] + ALWAYS
        r = results.get(c['name'])
        if r is None:
            print(f"  FAIL  {c['name']}: the game gave no result for it")
            failed += len(checks)
            continue
        print(f"  {c['name']}  ({r['ticks'] / 60:.0f}s, {r['casts']} casts, {r['landed']} landed, eaten {r['meals']})")
        wrongs = 0
        for text, fn in checks:
            try:
                wrong = fn(r)
            except Exception as e:
                wrong = f'{type(e).__name__}: {e}'
            print(f'    pass  {text}' if wrong is None else f'    FAIL  {text}\n            {wrong}')
            passed += wrong is None
            wrongs += wrong is not None
        failed += wrongs
        if wrongs:
            print(f"          note: {r['note']}, energy {r['energy']}, told {r['told']}\n          {r['timeline'][-900:]}")
    print(f"\n{passed} checks passed, {failed} failed, in {len(chosen(only))} cases.")
    return 1 if failed else 0


if __name__ == '__main__':
    args = sys.argv[1:]
    if not args or args[0] not in ('plan', 'check', 'list'):
        sys.exit(__doc__)
    verb, args = args[0], args[1:]
    speed, only = 8, ''
    while args and args[0].startswith('--'):
        opt = args.pop(0)
        if opt == '--speed':
            speed = int(args.pop(0))
        elif opt == '--only':
            only = args.pop(0)
        elif opt == '--part':
            i, n = args.pop(0).split('/')
            PART = (int(i) - 1, int(n))
    if verb == 'list':
        for c in CASES:
            print(f"  {c['name']}")
            for text, _ in c['checks'] + ALWAYS:
                print(f'      {text}')
        print(f"\n{len(CASES)} cases, {sum(len(c['checks'] + ALWAYS) for c in CASES)} checks.")
    elif verb == 'plan':
        plan(args[0], speed, only)
    else:
        sys.exit(check(args[0], only))
