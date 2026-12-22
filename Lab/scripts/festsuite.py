#!/usr/bin/env python3
"""The in-game festival suite: the festival helper's contests, run in the real game.

    festsuite.py plan  [--speed N] [--only text] [--part i/n] [--join] <name>   write the lab plans; print a line for each game to run
                                                           (--join: the co-op cases, each with a plan for the host's game)
    festsuite.py check [--only text] [--part i/n] [--join] <name>               read the lab's results; pass or fail per check; exit 1 if any fail
    festsuite.py odds-plan [--speed N] <n> <name>                  a plan that plays the two fishing contests n times each, as a beginner and at level 10
    festsuite.py odds-check <name>                                 how often they were won, and for how many tokens
    festsuite.py list                                     the cases and what each one checks

fest-suite.sh runs the lot (and --times N runs it N times over: fish bite when they like, and people walk
about). The lab holds each festival the way the game does (the day, the hour, the farmer walking in), starts
its contest the way saying yes to the host does, and leaves the playing to the mod. The checks go by the
game's own count (eggs, fish, star tokens), what's in the backpack and what Lewis says afterwards, not by
anything the mod says about itself.
"""
import json, os, sys

S = os.environ.get('JUNIMOTONE_LAB', os.path.expanduser('~/junimotone-lab'))
CASES = []
PART = (0, 1)      # --part 2/4: the second of every four cases
PUMPKIN, TICKET, STRAW_HAT = '(O)373', '(O)PrizeTicket', '(H)4'


def case(group, name, checks, base=None, host=None, **options):
    """base: options a group's cases share; a case's own options are laid over them.
    host: for a co-op case, what the host's copy of the game is told (see LabHost): the case is then run as a farmhand."""
    CASES.append(dict(group=group, name=name, checks=checks, host=host, options={**(base or {}), **options}))


# ---------------------------------------------------------------- checks (each returns None, or what's wrong)
def ran(r):
    if r['note'] is not None:
        return f"the lab had to end it ({r['note']})"


def score(want, what='score'):
    def check(r):
        if not (want(r['score']) if callable(want) else r['score'] == want):
            return f"{what}: {r['score']}"
    return check


def by_itself(r):
    if not r['everActive']:
        return "the helper never played"
    if not r['tally'].get('ByItself'):
        return "it didn't start by itself"


def by_button(r):
    if not r['everActive']:
        return f"the helper never played ({r['notes']})"
    if r['tally'].get('ByItself'):
        return "it started by itself"


def never_played(r):
    if r['everActive']:
        return f"the helper played: {r['tally']}"


def stood_still(r):
    if r['walked'] > 1.5:
        return f"the farmer walked {r['walked']} tiles"


def ended(text):
    def check(r):
        if r['tally'].get('Ended') != text:
            return f"it ended with: {r['tally'].get('Ended')!r}"
        if r['stillActive']:
            return 'it was still playing at the end'
    return check


def pack(item, want=1):
    def check(r):
        got = r['pack'].get(item, 0)
        if got != want:
            return f"{item} in the backpack changed by {got}; the backpack: {r['pack']}"
    return check


def pack_same(r):
    if r['pack']:
        return f"the backpack changed: {r['pack']}"


def said(text):
    def check(r):
        if not any(text in line for line in r['dialogue']):
            return f"nobody said '{text}'; they said: {r['dialogue']}"
    return check


def mail(flag):
    def check(r):
        if flag not in r['mail']:
            return f"the game hasn't marked '{flag}'; it has: {r['mail']}"
    return check


def tally(key, want, what=None):
    def check(r):
        got = r['tally'].get(key)
        if not (want(got) if callable(want) else got == want):
            return f"{what or key}: {got}"
    return check


def field(key, want, what=None):
    def check(r):
        got = r[key]
        if not (want(got) if callable(want) else got == want):
            return f"{what or key}: {got}"
    return check


def booth(key, want, what=None):
    def check(r):
        got = r['booth'].get(key)
        if got is None or not (want(got) if callable(want) else got == want):
            return f"{what or key}: {got} ({r['booth']})"
    return check


def fishing_help_released(r):
    if r['forced']:
        return 'the fishing help is still being forced on after the contest'


def notes_say(text):
    def check(r):
        if not any(text in n for n in r['notes']):
            return f"the lab's notes: {r['notes']}"
    return check


def no_more_than_it_picked(r):
    """After it's stopped, nothing more is collected: the game's count is what the helper itself picked up."""
    if r['score'] != r['tally'].get('Eggs'):
        return f"the game counted {r['score']} and the helper picked {r['tally'].get('Eggs')}"


# ---------------------------------------------------------------- the cases
# --- The Egg Festival's egg hunt (52 seconds; 9 eggs win it when there's one player)
EGGS = dict(Festival='spring13', Main=True)
case('Egg hunt', 'wins the hunt', base=EGGS, checks=[
    ('the hunt runs its 52 seconds', ran),
    ('it started by itself when Lewis said go', by_itself),
    ('9 eggs or more: enough to win', score(lambda n: n >= 9, 'eggs')),
    ('and well clear of it: 14 or more', score(lambda n: n >= 14, 'eggs')),
    ('every egg the game counted is one the helper picked up with the action button', no_more_than_it_picked),
    ('the first plan (the walk between every pair of eggs, and the order) took under a twentieth of a second', tally('PlanMs', lambda ms: 0 < ms < 50, 'milliseconds')),
    ('choosing the next egg on the way never took a hundredth of a second', tally('ChooseMs', lambda n: n is not None and n < 10, 'milliseconds')),
])
case('Egg hunt', 'to the end of the festival: the prize', base=EGGS, After=True, Ticks=14000, checks=[
    ('the festival runs to its end', ran),
    ('Lewis names the farmer the winner', said('Tester!')),
    ('the straw hat is in the backpack', pack(STRAW_HAT)),
    ('the game has marked the hunt as won', mail('Egg Festival')),
])
case('Egg hunt', 'in year 2', base=EGGS, Year=2, checks=[
    ('the hunt runs its 52 seconds', ran),
    ('9 eggs or more', score(lambda n: n >= 9, 'eggs')),
])
case('Egg hunt', 'at the game\'s real speed', base=EGGS, RealTime=True, checks=[
    ('the hunt runs its 52 seconds', ran),
    ('9 eggs or more', score(lambda n: n >= 9, 'eggs')),
])
case('Egg hunt', 'a rival it cannot see takes an egg every four seconds', base=EGGS, Act='steal@60:240', checks=[
    ('the hunt runs its 52 seconds', ran),
    ('eggs really are being taken: 12 or more of them', field('stolen', lambda n: n >= 12, 'eggs taken by someone else')),
    ('it plans again each time one goes, and still collects 9 or more', score(lambda n: n >= 9, 'eggs')),
    ('every egg the game counted is one the helper picked up', no_more_than_it_picked),
])
case('Egg hunt', 'switched off', base=EGGS, Config={'Festivals.EggHunt': 'false'}, checks=[
    ('the hunt runs its 52 seconds', ran),
    ('the helper never plays', never_played),
    ('the farmer stays where the hunt put them', stood_still),
    ('no eggs', score(0, 'eggs')),
])
case('Egg hunt', 'switched off, then the bar\'s button', base=EGGS, Config={'Festivals.EggHunt': 'false'}, Act='start@600', checks=[
    ('the button starts it, ten seconds in', by_button),
    ('it still collects 9 or more in what\'s left', score(lambda n: n >= 9, 'eggs')),
])
case('Egg hunt', 'the bar\'s button, clicked with the real pointer', base=EGGS, Config={'Festivals.EggHunt': 'false'}, Act='click@300', checks=[
    ('the click starts it', by_button),
    ('9 eggs or more', score(lambda n: n >= 9, 'eggs')),
])
case('Egg hunt', 'the bar\'s button, clicked with Zoom at 75% and UI Scale at 125%', base=EGGS, Config={'Festivals.EggHunt': 'false'}, Act='click@300',
     Zoom=0.75, UiScale=1.25, checks=[
    ('the game really is drawn that way', lambda r: None if (r['zoom'], r['uiScale']) == (0.75, 1.25) else f"zoom {r['zoom']}, UI scale {r['uiScale']}"),
    ('the click starts it', by_button),
    ('9 eggs or more', score(lambda n: n >= 9, 'eggs')),
])
case('Egg hunt', 'Esc stops it', base=EGGS, Act='esc@600', checks=[
    ('it stops, and stays stopped for the rest of the hunt', ended('you stopped it')),
    ('nothing more is collected after that', no_more_than_it_picked),
    ('fewer than it would have had', score(lambda n: 0 < n < 9, 'eggs')),
])
case('Egg hunt', 'a menu opening stops it', base=EGGS, Act='menu@600', checks=[
    ('it stops, and stays stopped', ended('a menu opened')),
    ('nothing more is collected after that', no_more_than_it_picked),
])
case('Egg hunt', "the player's movement keys take over", base=EGGS, Act='steer@600:180', checks=[
    ('while the keys are held it does not walk', field('steerMoved', lambda d: d <= 8, 'pixels walked')),
    ('afterwards it carries on, and still wins', score(lambda n: n >= 9, 'eggs')),
])

# --- Spirit's Eve: the maze
MAZE = dict(Festival='fall27', Ticks=9000)
case('Maze', 'to the Golden Pumpkin', base=MAZE, Year=1, Act='start@30', checks=[
    ('it gets there', ran),
    ('started by the button, not by itself', by_button),
    ('the Golden Pumpkin is in the backpack', pack(PUMPKIN)),
    ('it stops at the chest', ended('the chest is open')),
    ('with the prize taken there is nothing left to offer', field('offerAfter', 'None', 'on offer afterwards')),
])
case('Maze', 'an even year: the Prize Ticket, in another part of the maze', base=MAZE, Year=2, Act='start@30', checks=[
    ('it gets there', ran),
    ('the Prize Ticket is in the backpack', pack(TICKET)),
    ('and no Golden Pumpkin: there is none this year', pack(PUMPKIN, 0)),
])
case('Maze', 'it waits to be asked', Festival='fall27', Year=1, Ticks=600, checks=[
    ('the helper never plays', never_played),
    ('the farmer stays at the entrance', stood_still),
    ('the maze is on offer', field('offerAfter', 'Maze', 'on offer')),
    ('nothing is taken', pack_same),
])
case('Maze', 'the bar\'s button, clicked with the real pointer', base=MAZE, Year=1, Act='click@120', checks=[
    ('the click starts it', by_button),
    ('the Golden Pumpkin is in the backpack', pack(PUMPKIN)),
])
case('Maze', 'the bar\'s button, clicked with Zoom at 125% and UI Scale at 80%', base=MAZE, Year=1, Act='click@120', Zoom=1.25, UiScale=0.8, checks=[
    ('the game really is drawn that way', lambda r: None if (r['zoom'], r['uiScale']) == (1.25, 0.8) else f"zoom {r['zoom']}, UI scale {r['uiScale']}"),
    ('the click starts it', by_button),
    ('the Golden Pumpkin is in the backpack', pack(PUMPKIN)),
])
case('Maze', 'from the middle of the festival', base=MAZE, Year=1, StandAt='22,34', Act='start@30', checks=[
    ('it gets there', ran),
    ('the Golden Pumpkin is in the backpack', pack(PUMPKIN)),
])
case('Maze', 'from a part of town the festival has shut off', Festival='fall27', Year=1, Ticks=600, StandAt='60,90', Act='start@30', checks=[
    ('it says there is no way from here, and gives up at once', ended('no way to the prize from here')),
    ('the farmer does not move', stood_still),
    ('nothing is taken', pack_same),
])
case('Maze', 'Esc stops it, and the button starts it again', base=MAZE, Year=1, Act='start@30,esc@500,start@900', checks=[
    ('it gets there in the end', ran),
    ('the Golden Pumpkin is in the backpack', pack(PUMPKIN)),
    ('both presses of the button did something', lambda r: None if r['notes'].count('started by the button') == 2 else f"notes: {r['notes']}"),
])
case('Maze', 'Esc stops it for good', Festival='fall27', Year=1, Ticks=2400, Act='start@30,esc@500', checks=[
    ('it stops, and does not start again by itself', ended('you stopped it')),
    ('the chest is not opened', pack_same),
    ('the maze is still on offer', field('offerAfter', 'Maze', 'on offer')),
])
case('Maze', "the player's movement keys take over", base=MAZE, Year=1, Act='start@30,steer@500:180', checks=[
    ('while the keys are held it does not walk', field('steerMoved', lambda d: d <= 8, 'pixels walked')),
    ('afterwards it carries on to the chest', pack(PUMPKIN)),
])
case('Maze', 'a menu opening stops it', Festival='fall27', Year=1, Ticks=2400, Act='start@30,menu@500', checks=[
    ('it stops', ended('a menu opened')),
    ('the chest is not opened', pack_same),
])

# --- The Festival of Ice: the fishing contest (two minutes; 5 fish win it)
# The wait for a bite is the game's dice: anything from half a second to about twenty, so there's time for five or
# six fish in the two minutes and five win. These run with the game's own bite times unless they say otherwise, and
# ask for three (which can't fail short of a fish getting away); fest-suite.sh --odds says how often five are reached.
# A test save can make fish bite at once (FastBites), which is how the cases that need a win for certain get one.
ICE = dict(Festival='winter8', Main=True, Ticks=12000)
case('Ice fishing', "the contest, with the game's own wait for a bite", base=ICE, checks=[
    ('the contest runs its two minutes', ran),
    ('it started by itself when Lewis said begin', by_itself),
    ('3 fish or more', score(lambda n: n >= 3, 'fish')),
    ('one walk to a hole in the ice, and no wandering after', tally('Spots', 1, 'spots tried')),
    ('the fishing help goes back to the player\'s settings afterwards', fishing_help_released),
])
case('Ice fishing', 'with fish that bite at once: as many as two minutes allow', base=ICE, FastBites=True, checks=[
    ('the contest runs its two minutes', ran),
    ('10 fish or more: none got away, and no time was lost between them', score(lambda n: n >= 10, 'fish')),
])
case('Ice fishing', 'to the end of the festival, with fish that bite at once: the prize', base=ICE, FastBites=True, After=True, Ticks=16000, checks=[
    ('the festival runs to its end', ran),
    ('Lewis names the farmer the winner', said('Tester, with')),
    ('the game has marked the contest as won', mail('Ice Festival')),
    ('the prize is handed over', notes_say('prize:')),
])
case('Ice fishing', 'in year 2', base=ICE, Year=2, checks=[
    ('the contest runs its two minutes', ran),
    ('3 fish or more', score(lambda n: n >= 3, 'fish')),
])
case('Ice fishing', 'with the fishing helper switched off on the Fishing tab', base=ICE, Config={'AutoFishing': 'false'}, checks=[
    ('3 fish or more: the contest turns the fishing help on for itself', score(lambda n: n >= 3, 'fish')),
    ('afterwards it is released', fishing_help_released),
    ("and the player's own switch is still off", field('autoFishing', False, 'auto-fishing')),
])
case('Ice fishing', 'someone who has never fished: Fishing level 0', base=ICE, FishingLevel=0, checks=[
    ('the contest runs its two minutes', ran),
    ('it really is a beginner fishing', field('fishingLevel', 0, 'Fishing level')),
    ('3 fish or more, with the small bar a beginner has', score(lambda n: n >= 3, 'fish')),
])
case('Ice fishing', 'switched off', base=ICE, Config={'Festivals.IceFishing': 'false', 'AutoFishing': 'false'}, checks=[
    ('the contest runs its two minutes', ran),
    ('the helper never plays', never_played),
    ('the farmer stays where the contest put them', stood_still),
    ('no fish', score(0, 'fish')),
])
case('Ice fishing', 'Esc stops it', base=ICE, Config={'AutoFishing': 'false'}, Act='esc@900', checks=[
    ('it stops, and stays stopped for the rest of the contest', ended('you stopped it')),
    ('the fishing help is released at once', fishing_help_released),
    ('fewer than 5 fish: no more casts are made', score(lambda n: n < 5, 'fish')),
])

# --- The Stardew Valley Fair
FAIR = dict(Festival='fall16')
case('Fair', "the fishing booth, with the game's own wait for a bite", base=FAIR, Game='fishing', Ticks=12000, checks=[
    ('the game is played to its end', ran),
    ('it started by itself', by_itself),
    ('50g paid at the booth', booth('moneySpent', 50, 'spent')),
    ('3 fish or more', booth('fish', lambda n: n >= 3, 'fish')),
    ('most of them Perfect catches', lambda r: None if 2 * r['booth'].get('perfect', 0) >= r['booth'].get('fish', 0) else f"{r['booth']}"),
    ('200 star tokens or more', booth('tokensGained', lambda n: n >= 200, 'tokens')),
    ('the fishing help goes back to the player\'s settings afterwards', fishing_help_released),
])
case('Fair', 'the fishing booth, with fish that bite at once', base=FAIR, Game='fishing', Ticks=12000, FastBites=True, checks=[
    ('the game is played to its end', ran),
    ('7 fish or more', booth('fish', lambda n: n >= 7, 'fish')),
    # (Not "every one": in the odds run about one catch in sixteen at the booth wasn't Perfect, which with
    # eight fish is two games in five. The check said "every one" until a run came back 7 of 8.)
    ('most of them Perfect catches', lambda r: None if 2 * r['booth'].get('perfect', 0) >= r['booth'].get('fish', 0) else f"{r['booth']}"),
    ('500 star tokens or more', booth('tokensGained', lambda n: n >= 500, 'tokens')),
])
case('Fair', 'the fishing booth, with the fishing helper switched off on the Fishing tab', base=FAIR, Game='fishing', Ticks=12000, Config={'AutoFishing': 'false'}, checks=[
    ('3 fish or more', booth('fish', lambda n: n >= 3, 'fish')),
    ("the player's own switch is still off", field('autoFishing', False, 'auto-fishing')),
    ('and the help is released', fishing_help_released),
])
case('Fair', 'the fishing booth, someone who has never fished: Fishing level 0', base=FAIR, Game='fishing', Ticks=12000, FishingLevel=0, checks=[
    ('the game is played to its end', ran),
    ('2 fish or more', booth('fish', lambda n: n >= 2, 'fish')),
    ('more star tokens than the 50g it costs would buy', booth('tokensGained', lambda n: n >= 50, 'tokens')),
])
case('Fair', 'the fishing booth, switched off', base=FAIR, Game='fishing', Ticks=12000, Config={'Festivals.FairFishing': 'false', 'AutoFishing': 'false'}, checks=[
    ('the game runs its time', ran),
    ('the helper never plays', never_played),
    ('no fish, no tokens', booth('tokensGained', 0, 'tokens')),
])
case('Fair', 'the strength test, thirty times', base=FAIR, Game='strength:30', Ticks=14000, checks=[
    ('all thirty are played', ran),
    ('the bell rings every time', field('gamesWon', 30, 'wins')),
    ('a star token each', score(30, 'tokens')),
])
case('Fair', "the strength test, at the game's real speed", base=FAIR, Game='strength:6', RealTime=True, Ticks=6000, checks=[
    ('all six are played', ran),
    ('the bell rings every time', field('gamesWon', 6, 'wins')),
])
case('Fair', 'the strength test, switched off', base=FAIR, Game='strength:2', Ticks=4000, Config={'Festivals.StrengthTest': 'false'}, checks=[
    ('the helper never plays', never_played),
    ('nobody swings the hammer', lambda r: None if r['notes'].count('nobody swung') == 2 else f"notes: {r['notes']}"),
    ('no tokens', score(0, 'tokens')),
])


# --- Co-op, as a farmhand (fest-suite.sh --join). The host's copy of the game has no mods: it goes to the
# festival, starts the contest, and in the egg hunt plays a rival, going from egg to egg and taking one every
# five seconds.
case('Co-op', 'the egg hunt as a farmhand, against another player', Festival='spring13', Main=True, After=True, Ticks=16000,
     host=dict(Season='spring', Day=13, ClockStop=910, Festival='spring13', Take=300), checks=[
    ('it is a farmhand, in a festival the host started', lambda r: None if r['farmhand'] else 'this ran on the host'),
    ('it started by itself', by_itself),
    ('the other player really was taking eggs: 8 or more', field('othersAtEnd', lambda n: n >= 8, "the other player's eggs")),
    ('6 eggs or more: what wins with two players', score(lambda n: n >= 6, 'eggs')),
    ('more than the other player', lambda r: None if r['score'] > r['othersAtEnd'] else f"{r['score']} to their {r['othersAtEnd']}"),
    ('every egg the game counted is one the helper picked up', no_more_than_it_picked),
    ('it left eggs to the other player when they were nearer', tally('LeftToOthers', lambda n: n is not None and n > 0, 'eggs left to others')),
    ('Lewis names the farmhand the winner', said('Hand!')),
])
case('Co-op', 'the egg hunt as a farmhand, with another player who just stands there', Festival='spring13', Main=True, After=True, Ticks=16000,
     host=dict(Season='spring', Day=13, ClockStop=910, Festival='spring13', Take=0), checks=[
    ('it is a farmhand, in a festival the host started', lambda r: None if r['farmhand'] else 'this ran on the host'),
    ('the other player collected nothing', field('othersAtEnd', 0, "the other player's eggs")),
    ('eggs near them are not left lying: 14 or more collected', score(lambda n: n >= 14, 'eggs')),
    ('Lewis names the farmhand the winner', said('Hand!')),
])
case('Co-op', 'the ice-fishing contest as a farmhand', Festival='winter8', Main=True, After=True, Ticks=18000,
     host=dict(Season='winter', Day=8, ClockStop=910, Festival='winter8'), checks=[
    ('it is a farmhand, in a festival the host started', lambda r: None if r['farmhand'] else 'this ran on the host'),
    ('it started by itself', by_itself),
    ('3 fish or more (a farmhand\'s game has the game\'s own bite times, and this farmhand has never fished)', score(lambda n: n >= 3, 'fish')),
    ('Lewis gives the result', lambda r: None if any('fish' in line.lower() or 'winner' in line.lower() for line in r['dialogue']) else f"said: {r['dialogue']}"),
])

case('Co-op', 'the maze as a farmhand', Festival='fall27', Ticks=6000, Act='start@60',
     host=dict(Season='fall', Day=27, Time=2150, ClockStop=2210, Festival='fall27'), checks=[
    ('it is a farmhand, in a festival the host is at too', lambda r: None if r['farmhand'] else 'this ran on the host'),
    ('it gets there', ran),
    ('it stops at the chest', ended('the chest is open')),
    ('the Golden Pumpkin is in the backpack', pack(PUMPKIN)),
])
case('Co-op', 'the fair\'s strength test as a farmhand, six times', Festival='fall16', Game='strength:6', Ticks=6000,
     host=dict(Season='fall', Day=16, ClockStop=910, Festival='fall16'), checks=[
    ('it is a farmhand, in a festival the host is at too', lambda r: None if r['farmhand'] else 'this ran on the host'),
    ('the bell rings every time', field('gamesWon', 6, 'wins')),
])
case('Co-op', 'the fair\'s fishing booth as a farmhand who has never fished', Festival='fall16', Game='fishing', Ticks=12000,
     host=dict(Season='fall', Day=16, ClockStop=910, Festival='fall16'), checks=[
    ('it is a farmhand, in a festival the host is at too', lambda r: None if r['farmhand'] else 'this ran on the host'),
    ('the game is played to its end', ran),
    ('3 fish or more', booth('fish', lambda n: n >= 3, 'fish')),
])

# ---------------------------------------------------------------- plan, check, list
def label(c):
    return f"{c['group']}: {c['name']}"


def chosen(only, join=False):
    """The cases whose name has the text in it (several texts can be given, with | between them): the co-op ones, or the rest."""
    wanted = [text.strip().lower() for text in only.split('|') if text.strip()]
    return [c for c in CASES if (c['host'] is not None) == join and (not wanted or any(text in label(c).lower() for text in wanted))][PART[0]::PART[1]]


def rounds(name, only, join):
    """The cases in the games they're run in: one game for all the single-player ones; one each for the co-op ones (a day has one festival)."""
    cases = chosen(only, join)
    if not join:
        return [(name, None, cases)]
    return [(f'{name}-{i + 1}', c['host'], [c]) for i, c in enumerate(cases)]


def plan(name, speed, only, join=False):
    """Writes the plans, and prints one line for each game to run: its name, its plan, and for co-op the host's plan."""
    for run, host, cases in rounds(name, only, join):
        scenarios = []
        for c in cases:
            sc = dict(Name=label(c), Kind='festival', Ticks=9000, Verbose=name.startswith('v'))
            sc.update(c['options'])
            scenarios.append(sc)
        path = f'{S}/lab/plans/{run}.json'
        out = f'{S}/lab/out/{run}.jsonl'
        json.dump(dict(Out=out, Trace=f'{S}/lab/out/{run}.trace', Speed=speed, DrawEvery=30, Join='127.0.0.1' if join else '', Scenarios=scenarios), open(path, 'w'), indent=1)
        if host is None:
            print(f'{run}\t{path}')
            continue
        # The host's copy of the game (which has no Junimotone). The farmhand's lab makes the Go file when it's standing in the festival.
        told = dict(Out=f'{S}/lab/out/{run}-host.jsonl', Ready=f'{S}/lab/out/{run}.ready', Speed=speed, DrawEvery=30, Go=out[:-len('.jsonl')] + '.go', **host)
        json.dump(told, open(f'{S}/lab/plans/{run}-host.json', 'w'), indent=1)
        print(f'{run}\t{path}\t{S}/lab/plans/{run}-host.json')


def check(name, only, join=False):
    results = {}
    for run, _, _ in rounds(name, only, join):
        path = f'{S}/lab/out/{run}.jsonl'
        if os.path.exists(path):
            for line in open(path):
                r = json.loads(line)
                if r.get('kind') == 'festival':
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
        what = (f"{r['booth'].get('fish', 0)} fish, {r['booth'].get('tokensGained', 0)} tokens" if r['booth'] else
                f"{r['gamesWon']} wins" if 'strength' in c['options'].get('Game', '') else f"score {r['score']}")
        print(f"  {c['name']}  ({what}, {r['walked']:.0f} tiles walked, {r['contestTicks'] / 60:.0f}s of game time)")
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
        if wrongs or os.environ.get('FEST_VERBOSE'):
            print(f"          note {r['note']}; from {r['from']} to {r['end']}; ever played {r['everActive']}, still {r['stillActive']}; backpack {r['pack']}\n"
                  f"          the helper: {r['tally']}\n          notes {r['notes'][:12]}; said {r['dialogue'][:6]}")
    print(f"\n{passed} checks passed, {failed} failed, in {len(cases)} cases.")
    return 1 if failed else 0


# ---------------------------------------------------------------- odds: the fishing contests, many times over
# The wait for a bite is the game's dice (anything up to about twenty seconds), so one contest says little about the
# next. This plays the ice contest and the fair's booth n times each, as a farmer who has never fished and as one at
# Fishing level 10, with the game's own bite times, and counts.
ODDS_LEVELS = (0, 10)


def odds_plan(name, speed, n):
    scenarios = []
    for level in ODDS_LEVELS:
        for i in range(n):
            scenarios.append(dict(Name=f'odds ice {level} {i + 1}', Kind='festival', Festival='winter8', Main=True, Ticks=9000, FishingLevel=level))
        for i in range(n):
            scenarios.append(dict(Name=f'odds booth {level} {i + 1}', Kind='festival', Festival='fall16', Game='fishing', Ticks=12000, FishingLevel=level))
    path = f'{S}/lab/plans/{name}.json'
    json.dump(dict(Out=f'{S}/lab/out/{name}.jsonl', Trace='', Speed=speed, DrawEvery=30, Scenarios=scenarios), open(path, 'w'), indent=1)
    print(f'{name}\t{path}')


def odds_check(name):
    ice, booth = {}, {}
    for line in open(f'{S}/lab/out/{name}.jsonl'):
        r = json.loads(line)
        if r.get('kind') != 'festival' or not r['name'].startswith('odds '):
            continue
        _, what, level, _ = r['name'].split()
        if what == 'ice':
            ice.setdefault(int(level), []).append(r['score'])
        else:
            booth.setdefault(int(level), []).append((r['booth'].get('fish', 0), r['booth'].get('perfect', 0), r['booth'].get('tokensGained', 0)))
    print("The Festival of Ice's contest, at the game's own bite times (five fish win it):")
    for level, scores in sorted(ice.items()):
        won = sum(1 for n in scores if n >= 5)
        spread = ', '.join(f'{n} fish x{scores.count(n)}' for n in sorted(set(scores)))
        print(f'  Fishing level {level:2}: won {won} of {len(scores)} ({100 * won / len(scores):.0f}%); mean {sum(scores) / len(scores):.1f} fish; {spread}')
    print("The fair's fishing booth, at the game's own bite times (50g a go):")
    for level, games in sorted(booth.items()):
        tokens = sorted(t for _, _, t in games)
        print(f'  Fishing level {level:2}: {len(games)} games; mean {sum(f for f, _, _ in games) / len(games):.1f} fish, {sum(p for _, p, _ in games) / len(games):.1f} of them Perfect; '
              f'star tokens mean {sum(tokens) / len(tokens):.0f}, least {tokens[0]}, middle {tokens[len(tokens) // 2]}, most {tokens[-1]}')
    return 0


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
    if not args or args[0] not in ('plan', 'check', 'list', 'odds-plan', 'odds-check'):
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
    elif verb == 'odds-plan':
        odds_plan(args[1], speed, int(args[0]))
    elif verb == 'odds-check':
        sys.exit(odds_check(args[0]))
    elif verb == 'plan':
        plan(args[0], speed, only, join)
    else:
        sys.exit(check(args[0], only, join))
