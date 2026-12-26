#!/usr/bin/env python3
"""The in-game quest suite: doing what's in the journal, run in the real game.

    questsuite.py plan  [--speed N] [--only text] [--part i/n] [--join] <name>   write the lab plans; print a line for each game to run
                                                           (--join: the cases for a farmhand's game, with plans for the host's)
    questsuite.py check [--only text] [--part i/n] [--join] <name>               read the lab's results; pass or fail per check; exit 1 if any fail
    questsuite.py list                                              the cases and what each one checks

quest-suite.sh runs the lot. Each case puts quests and special orders in the journal and what they ask for
somewhere in the world, starts the round, answers its question, and then reads from the game itself what came
of it: which quests are finished, what was paid, what's left in the backpack, the chests and the shipping bin,
and that nobody was given a quest's things as a present.
"""
import json, os, re, sys

S = os.environ.get('JUNIMOTONE_LAB', os.path.expanduser('~/junimotone-lab'))
CASES = []
PART = (0, 1)      # --part 2/4: the second of every four cases


def case(group, name, checks, farmhand=False, host=None, **options):
    CASES.append(dict(group=group, name=name, checks=checks, farmhand=farmhand, host=host or 'clear', options=options))


# ---------------------------------------------------------------- checks (each returns None, or what's wrong)
def over(r):
    """It ended of itself."""
    if r['note'] is not None:
        return f"the lab had to end it ({r['note']}): {r['ended']}"
    if r['how'] != 'Done':
        return f"it ended as {r['how']}: {r['ended']}"
    if r['menuOpen']:
        return f"a menu was left open: {r['menuOpen']}"


def ended(how, text='', by=None):
    def check(r):
        if r['note'] is not None:
            return f"the lab had to end it ({r['note']}): {r['ended']}"
        if r['how'] != how or text not in r['ended']:
            return f"it ended as {r['how']}: {r['ended']}"
        if by is not None and r['ticks'] > by:
            return f"it took until tick {r['ticks']}"
    return check


def refused(text):
    def check(r):
        if r['note'] != "didn't start":
            return f"it set off: {r['how']} {r['ended']}"
        if not any(text in line for line in r['said']):
            return f"it said: {r['said']}"
        if r['end'] != r['from']:
            return f"the farmer moved from {r['from']} to {r['end']}"
    return check


def finished(*titles):
    """These quests are finished, by the journal, in whichever order; and the mod says so."""
    def check(r):
        if sorted(r['finished']) != sorted(titles):
            return f"finished: {r['finished']}, open: {r['open']}"
        if any(title not in r['done'] for title in titles):
            return f"the mod only says {r['done']}"
    return check


def in_order(*titles):
    return lambda r: None if r['finished'] == list(titles) else f"finished: {r['finished']}"


still_open = lambda *titles: (lambda r: None if sorted(r['open']) == sorted(titles) else f"open: {r['open']}")


def earned(gold):
    return lambda r: None if r['earned'] == gold else f"{r['earned']}g more than before (the mod says {r['collected']}g collected)"


def has(item, count):
    return lambda r: None if r['pack'].get(item, 0) == count else f"{r['pack'].get(item, 0)} of {item} in the backpack: {r['pack']}"


def left_in(chest, item, count):
    return lambda r: None if r['chests'][chest].get(item, 0) == count else f"{r['chests'][chest].get(item, 0)} of {item} left in it: {r['chests']}"


def left_over(title, why):
    """What's left, and why, as it says at the end."""
    def check(r):
        if title not in r['left']:
            return f"left: {r['left']}"
        if why not in r['left'][title]:
            return f"it says: {r['left'][title]}"
    return check


nothing_left = lambda r: None if not r['left'] else f"left: {r['left']}"


def asked(*lines):
    """The questions it asked, in order; each a list of bits, one for each line of it."""
    def check(r):
        got = [n.split(': ', 1)[1] for n in r['notes'] if n.startswith('question ')]
        if len(got) != len(lines):
            return f"it asked {len(got)} times: {got}"
        for text, want in zip(got, lines):
            have = text.split('; to pay')[0].split('; ')
            if len(have) != len(want) or any(not any(bit in line for line in have) for bit in want):
                return f"it asked about {have}"
    return check


not_asked = asked()
to_pay = lambda gold: (lambda r: None if any(n.endswith(f'to pay {gold}') for n in r['notes']) else f"{[n for n in r['notes'] if n.startswith('question ')]}")
said = lambda text: (lambda r: None if any(text in line for line in r['said']) else f"it said: {r['said']}")
ends_in = lambda place: (lambda r: None if r['endPlace'] == place else f"the farmer is in {r['endPlace']}")
order_is = lambda key, state: (lambda r: None if r['orders'].get(key) == state else f"{r['orders']}, {r['parts']}")
in_bin = lambda item, count: (lambda r: None if r['bin'].get(item, 0) == count else f"in the bin: {r['bin']}")
through = lambda place: (lambda r: None if place in r['places'] else f"it went through {r['places']}")
never_in = lambda place: (lambda r: None if place not in r['places'] else f"it went through {r['places']}")
greeted = lambda *names: (lambda r: None if all(name in r['met'] for name in names) else f"met: {r['met']}")


def bar_says(text):
    return lambda r: None if any(text in line for line in r['lines']) else f"the bar said: {r['lines']}"


def no_hitch(r):
    """No tick of the mod's own took longer than two frames (compiling what runs for the first time left out)."""
    ms = [(float(m[1]) - float(m[2]), text) for text in r['slow'] if (m := re.match(r'\w+ tick.*?: ([\d.]+) ms, ([-\d.]+) of them compiling', text))]
    worst = max(ms, default=(0, ''))
    return None if worst[0] < 33 else f"{worst[1]} ({r['slowestAt']})"


ALWAYS = [
    ('nobody got a present', lambda r: None if not r['presents'] else f"presents for {r['presents']}"),
    ('the farmer can move afterwards, and nothing is still going', lambda r: None if (r['canMove'] or r['menuOpen']) and not [what for what in r['busy'] if what != r.get('going')] else f"can move {r['canMove']}, still going: {r['busy']}"),
    ('the toolbar is as it was', lambda r: None if r['firstTool'] == r.get('first', '(T)Axe') or r['farmhand'] else f"the first slot has {r['firstTool']}"),
    ('no hitch', no_hitch),
]

# ---------------------------------------------------------------- the cases
FARM = dict(From='Farm')
TOWN = dict(From='Town<BusStop')
MOUNT = dict(From='Mountain<Town', Pack='(T)Axe,(T)Hoe,(T)SteelPickaxe,(W)47,(W)4', PackSlots=36)
SEA = dict(From='Beach<Town', Pack='(T)Axe,(T)IridiumRod,(T)Hoe,(W)47')
FOOD = 'give (O)196*20'
JODI = 'npc Jodi Town<BusStop+6,3'
LEWIS = 'npc Lewis Town<BusStop+9,4'
ROBIN = 'npc Robin Town<BusStop+3,5'
CAULI = 'deliver Jodi (O)190*1 title=Cauliflower pay=350'

# --- Handing over
case('Handing over', 'something that is in the backpack', **FARM, Set=[CAULI, JODI, 'give (O)190*3'], checks=[
    ('it is done', over), ('the quest is finished', finished('Cauliflower')), ('350g collected', earned(350)), ('one is gone', has('(O)190', 2)), ('nothing was asked', not_asked), ('nothing is left', nothing_left), ('it says so', said('Done: Cauliflower. 350g collected')), ('the bar says what it is at', bar_says('Cauliflower: ')),
])
case('Handing over', 'ten out of twelve, from a far row', **FARM, Pack='(T)Axe,(T)Hoe,(T)Pickaxe,(T)WateringCan,(W)47,(T)CopperAxe,(T)CopperHoe,(T)SteelAxe,(T)SteelHoe,(T)GoldAxe,(T)GoldHoe,(T)IridiumAxe,(T)IridiumHoe,(T)SteelPickaxe', Set=['deliver Robin (O)709*10 title=Hardwood pay=500', ROBIN, 'give (O)709*12'], checks=[
    ('it is done', over), ('the quest is finished', finished('Hardwood')), ('500g', earned(500)), ('2 are left', has('(O)709', 2)),
])
case('Handing over', 'the plain one, not the gold one', **FARM, Set=[CAULI, JODI, 'give (O)190*1@2 (O)190*1'], checks=[
    ('it is done', over), ('the quest is finished', finished('Cauliflower')), ('one is left', has('(O)190', 1)),
])
case('Handing over', 'everything collected: just the talking', **FARM, Set=['collect Clint (O)378*0 title=Copper pay=100', 'npc Clint Town<BusStop+6,3', 'give (O)378*5'], checks=[
    ('it is done', over), ('the quest is finished', finished('Copper')), ('the ore is still the farmer\'s', has('(O)378', 5)),
])
case('Handing over', 'talking to someone with every slot taken by things', **FARM, Pack='(O)16,(O)18,(O)20,(O)22,(O)24,(O)78,(O)88,(O)90,(O)92,(O)152,(O)153,(O)157', PackSlots=12, Set=['collect Clint (O)378*0 title=Copper pay=100', 'npc Clint Town<BusStop+6,3'], checks=[
    ('it ends of itself', over), ('it says why not', left_over('Copper', 'it would be a present')), ('all 12 are there', lambda r: None if len(r['pack']) == 12 else r['pack']),
], first='(O)16')
case('Handing over', 'to someone who is walking', **FARM, Set=[CAULI, 'npc Jodi Town<BusStop+6,3', 'give (O)190*1', 'walk Jodi Town<Beach'], checks=[
    ('it is done', over), ('the quest is finished', finished('Cauliflower')), ('350g', earned(350)),
])
case('Handing over', "Robin's lost axe", **FARM, Set=['quest 100', ROBIN], Ticks=16000, checks=[
    ('it is done', over), ('the quest is finished', finished("Robin's Lost Axe")), ('250g', earned(250)), ('the axe is hers', has('(O)788', 0)),
])

# --- Asking
case('Asking', 'out of a chest: yes', **FARM, Shot='quest-ask-one', Set=[CAULI, JODI, 'chest Farm+5,4 (O)190*4'], checks=[
    ('it asks about that one thing', asked(['Cauliflower, from a chest'])), ('it is done', over), ('the quest is finished', finished('Cauliflower')), ('one was taken', left_in('Farm+5,4', '(O)190', 3)), ('and none is left in the backpack', has('(O)190', 0)), ('350g', earned(350)),
])
case('Asking', 'out of a chest: no', **FARM, Buy='no', Set=[CAULI, JODI, 'chest Farm+5,4 (O)190*4'], checks=[
    ('it ends of itself', over), ('the quest is open', still_open('Cauliflower')), ('it says why', left_over('Cauliflower', 'you said no')), ('nothing was taken', left_in('Farm+5,4', '(O)190', 4)), ('the farmer stayed', ends_in('Farm')),
])
case('Asking', 'Esc: it does not set off', **FARM, Buy='esc', Set=[CAULI, JODI, 'chest Farm+5,4 (O)190*4', 'greet Lewis', LEWIS], checks=[
    ('it stops', ended('ByPlayer', 'Quests stopped', by=300)), ('nothing was taken', left_in('Farm+5,4', '(O)190', 4)), ('nobody was met', still_open('Cauliflower', 'Introductions')), ('the farmer stayed', ends_in('Farm')),
])
case('Asking', 'one of two unticked', **FARM, Buy='untick:Cauliflower', Set=[CAULI, JODI, 'deliver Robin (O)709*10 title=Hardwood pay=500', ROBIN, 'chest Farm+5,4 (O)190*4 (O)709*30'], checks=[
    ('it asks about both', asked(['Cauliflower, from a chest', '10 Hardwood, from a chest'])), ('it is done', over), ('the other is finished', finished('Hardwood')), ('10 taken', left_in('Farm+5,4', '(O)709', 20)), ('the unticked one untouched', left_in('Farm+5,4', '(O)190', 4)), ('it says why', left_over('Cauliflower', 'you said no')), ('500g', earned(500)),
])
case('Asking', 'bought at the shop', **TOWN, Set=['deliver Lewis (O)472*5 title=Seeds pay=300', LEWIS, 'npc Pierre SeedShop:4,17', 'money 500'], checks=[
    ('it asks', asked(["5 Parsnip Seeds, bought at Pierre's General Store = 100g"])), ('and says what it comes to', to_pay(100)), ('it is done', over), ('the quest is finished', finished('Seeds')), ('100g paid, 300g had', earned(200)), ('none are left over', has('(O)472', 0)),
])
case('Asking', 'too dear', **TOWN, Set=['deliver Lewis (O)472*5 title=Seeds pay=300', LEWIS, 'npc Pierre SeedShop:4,17', 'money 60'], checks=[
    ('it ends of itself', over), ('nothing is bought', earned(0)), ('the quest is open', still_open('Seeds')), ('it says why', left_over('Seeds', 'is more than the 60g')),
])
case('Asking', 'two want the same: one has to come from the chest', **FARM, Set=[CAULI, JODI, 'deliver Lewis (O)190*1 title=Another pay=100', LEWIS, 'give (O)190*1', 'chest Farm+5,4 (O)190*4'], checks=[
    ('it asks about one', asked(['Cauliflower, from a chest'])), ('it is done', over), ('both are finished', finished('Cauliflower', 'Another')), ('one was taken', left_in('Farm+5,4', '(O)190', 3)), ('450g', earned(450)),
])
case('Asking', 'two want the same, and there is one: nobody gets two', **FARM, Set=[CAULI, JODI, 'deliver Lewis (O)190*1 title=Another pay=100', LEWIS, 'give (O)190*1'], checks=[
    ('nothing is asked', not_asked), ('it ends of itself', over), ('one is finished', lambda r: None if len(r['finished']) == 1 and len(r['open']) == 1 else f"{r['finished']}, {r['open']}"), ('the other is left', lambda r: None if len(r['left']) == 1 else r['left']),
])
case('Asking', 'money for one of two', **TOWN, Set=['deliver Lewis (O)472*5 title=Seeds', LEWIS, 'deliver Robin (O)472*5 title=More', ROBIN, 'npc Pierre SeedShop:4,17', 'money 150'], checks=[
    ('it asks about one', asked(['5 Parsnip Seeds, bought at'])), ('it ends of itself', over), ('100g paid', earned(-100)), ('it says why not the other', lambda r: None if any('is more than the 50g' in why for why in r['left'].values()) else r['left']), ('one is finished', lambda r: None if len(r['finished']) == 1 else f"{r['finished']}"),
])
case('Asking', 'the chest is empty when it gets there, and there is another', **FARM, Act='take@30;set@30:chest Farm+8,6 (O)190*2', Buy='yes', Set=[CAULI, JODI, 'chest Farm+12,12 (O)190*4'], checks=[
    ('it is done', over), ('the quest is finished', finished('Cauliflower')), ('one from the other', left_in('Farm+8,6', '(O)190', 1)),
])
case('Asking', 'a new need on the way is asked about again', **FARM, Buy='yes|yes', Act='set@30:deliver Lewis (O)24*2 title=Late pay=50', Set=[CAULI, JODI, LEWIS, 'chest Farm+5,4 (O)190*4 (O)24*5'], checks=[
    ('it asks twice', asked(['Cauliflower, from a chest'], ['2 Parsnip, from a chest'])), ('it is done', over), ('both are finished', finished('Cauliflower', 'Late')), ('3 parsnips left', left_in('Farm+5,4', '(O)24', 3)),
])
case('Asking', 'and may be said no to, and the rest goes on', **FARM, Buy='yes|no', Act='set@30:deliver Lewis (O)24*2 title=Late pay=50', Set=[CAULI, JODI, LEWIS, 'chest Farm+5,4 (O)190*4 (O)24*5'], checks=[
    ('it asks twice', asked(['Cauliflower, from a chest'], ['2 Parsnip, from a chest'])), ('it is done', over), ('the first is finished', finished('Cauliflower')), ('no parsnips taken', left_in('Farm+5,4', '(O)24', 5)), ('it says why', left_over('Late', 'you said no')),
])
case('Asking', 'enough lines to scroll', **FARM, Shot='quest-ask-many', Set=[*[f'deliver {who} {item}*{n} title={title} pay={pay}' for who, item, n, title, pay in (
    ('Jodi', '(O)190', 1, 'Cauliflower', 350), ('Lewis', '(O)24', 2, 'Parsnips', 50), ('Robin', '(O)709', 10, 'Hardwood', 500), ('Pam', '(O)303', 1, 'Pam_Is_Thirsty', 350), ('Gus', '(O)705', 1, 'Fish_Stew', 400),
    ('Evelyn', '(O)20', 1, "Granny's_Gift", 500), ('George', '(O)260', 1, 'Knee_Therapy', 200), ('Caroline', '(O)276', 1, 'Carving_Pumpkins', 500), ('Demetrius', '(O)254', 1, 'Crop_Research', 550))],
    JODI, LEWIS, ROBIN, 'npc Pam Town<BusStop+12,4', 'npc Gus Town<BusStop+12,7', 'npc Evelyn Town<BusStop+9,7', 'npc George Town<BusStop+6,7', 'npc Caroline Town<BusStop+3,8', 'npc Demetrius Town<BusStop+15,5',
    'chest Farm+5,4 (O)190*4 (O)24*5 (O)709*30 (O)303*2 (O)705*1 (O)20*3 (O)260*1 (O)276*1 (O)254*2'], Ticks=20000, checks=[
    ('it asks once, about all nine', lambda r: None if r['questions'] == 1 and len(r['asked']) == 10 else r['asked']), ('it is done', over), ('all nine are finished', lambda r: None if len(r['finished']) == 9 and not r['open'] else f"{r['finished']}, {r['open']}"), ('3400g', earned(3400)),
])

# --- People
case('People', 'introductions, to three', **FARM, Set=['greet Jodi Lewis Robin', JODI, LEWIS, ROBIN], checks=[
    ('it is done', over), ('everyone was met', greeted('Jodi', 'Lewis', 'Robin')), ('the quest is finished', finished('Introductions')), ('three talks', lambda r: None if r['greeted'] == 3 else r['greeted']),
])
case('People', 'introductions, with one behind a shut door', **FARM, StartTime=700, Set=['greet Jodi Pierre', JODI, 'npc Pierre SeedShop:4,17'], checks=[
    ('it ends of itself', over), ('one was met', greeted('Jodi')), ('the quest is open', still_open('Introductions')), ('it says who is left', left_over('Introductions', 'Pierre')),
])
case('People', 'behind the counter: that one waits, the others are done', **TOWN, Set=['deliver Harvey (O)190*1 title=Sashimi pay=100', 'npc Harvey Hospital:4,3', 'deliver Lewis (O)24*1 title=Parsnip pay=50', LEWIS, 'give (O)190*1 (O)24*1'], checks=[
    ('it ends of itself', over), ('the other is finished', finished('Parsnip')), ('it says why', left_over('Sashimi', "Harvey can't be got next to")), ('and still has it', has('(O)190', 1)), ('50g', earned(50)),
])
case('People', 'comes out from behind the counter', **TOWN, Act='set@Hospital:npc Harvey Hospital:8,17', Set=['deliver Harvey (O)190*1 title=Sashimi pay=100', 'npc Harvey Hospital:4,3', 'deliver Caroline (O)24*1 title=Parsnip pay=50', 'npc Caroline Hospital:12,17', 'give (O)190*1 (O)24*1'], checks=[
    ('it is done', over), ('both are finished', finished('Sashimi', 'Parsnip')), ('150g', earned(150)),
])
for who, counter in (('Pierre', 'SeedShop:4,17'), ('Clint', 'Blacksmith:3,13'), ('Marnie', 'AnimalShop:12,14'), ('Robin', 'ScienceHouse:8,18'), ('Willy', 'FishShop:5,4'), ('Gus', 'Saloon:10,18')):
    case('People', f'{who}, at the counter: there is a way round it', **TOWN, StartTime=1300, Set=[f'deliver {who} (O)190*1 title=Sashimi pay=100', f'npc {who} {counter}', 'give (O)190*1'], checks=[
        ('it is done', over), ('the quest is finished', finished('Sashimi')), ('100g', earned(100)),
    ])
case('People', 'someone else on the very same spot: no present for them', **FARM, Set=[CAULI, 'npc Clint Town<BusStop+6,3', JODI, 'give (O)190*1'], checks=[
    ('it ends of itself', over), ('it says why', left_over('Cauliflower', 'in the same spot as Jodi')), ('the farmer still has it', has('(O)190', 1)), ('the quest is open', still_open('Cauliflower')),
])
case('People', 'two of the very same from one person', **FARM, Set=[CAULI, CAULI, JODI, 'give (O)190*2'], checks=[
    ('it is done', over), ('nothing is open', still_open()), ('it says both', lambda r: None if r['done'] == ['Cauliflower'] * 2 else r['done']), ('700g', earned(700)), ('none are left', has('(O)190', 0)),
])
case('People', 'asleep', **TOWN, Set=[CAULI, JODI, 'sleep Jodi', 'give (O)190*1'], checks=[
    ('it ends of itself', over), ('it says why', left_over('Cauliflower', 'asleep')), ('the farmer stayed', ends_in('Town')),
])
case('People', 'nobody here by that name today', **TOWN, Set=['deliver Leo (O)190*1 title=Island pay=100', 'chest Farm+5,4 (O)190*1', 'give (O)24*1'], checks=[
    ('it ends of itself', over), ('nothing is asked or fetched for it', not_asked), ('it says why', left_over('Island', 'Leo')),
])

# --- Places
case('Places', 'an outing', **TOWN, Set=['go Beach title=Outing pay=100'], checks=[
    ('it is done', over), ('the quest is finished', finished('Outing')), ('in the place', ends_in('Beach')), ('100g', earned(100)),
])
case('Places', 'To The Beach: the scene there is the player\'s, and then it goes on', **TOWN, Act='skip@event', Set=['quest 13', 'mail spring_2_1', 'unseen 739330', LEWIS, 'deliver Lewis (O)24*1 title=Parsnip pay=50 days=1', 'give (O)24*1'], Ticks=16000, checks=[
    ('it is done', over), ('both are finished', finished('To The Beach', 'Parsnip')), ('there was a scene', lambda r: None if any(n.startswith('cutscene') for n in r['notes']) else r['notes']),
])
case('Places', 'To The Beach, after five', **TOWN, StartTime=1730, Set=['quest 13', 'unseen 739330'], checks=[
    ('it ends of itself', over), ('it says why', left_over('To The Beach', 'only until 5')), ('the farmer stayed', ends_in('Town')),
])
case('Places', 'ore to Clint, by minecart', From='Farm', Set=['deliver Clint (O)378*5 title=Copper pay=100', 'npc Clint Blacksmith:3,13', 'give (O)378*5', 'mail ccBoilerRoom'], checks=[
    ('it is done', over), ('the quest is finished', finished('Copper')), ('by minecart', lambda r: None if r['places'][:4] == ['Farm', 'BusStop', 'Town', 'Blacksmith'] and r['ticks'] < 2000 else f"{r['ticks']} ticks by {' > '.join(r['places'])}"),
])
case('Places', 'the note in the Community Center', **TOWN, Set=['quest 26', 'mail ccDoorUnlock'], checks=[
    ('it is done', over), ('the quest is finished', finished('"Rat Problem"')), ('in there', ends_in('CommunityCenter')),
])
case('Places', "Marnie's cave carrot, out of a chest", **FARM, Act='skip@event', Set=['quest 21', 'chest Farm+5,4 (O)78*2', 'npc Marnie AnimalShop:12,14', 'unseen 92'], Ticks=16000, checks=[
    ('it asks', asked(['Cave Carrot, from a chest'])), ('in her shop', through('AnimalShop')), ('it ends of itself', over),
])
case('Places', 'a casserole: not before the evening', **FARM, Set=['quest 22', 'give (O)136*1'], checks=[
    ('it ends of itself', over), ('it says when', left_over('Fish Casserole', 'not until 6')), ('the farmer stayed', ends_in('Farm')),
])

# --- What only the player can do
case('Yours', 'left alone, and said so', **FARM, Set=['riddle', 'quest 7', CAULI, JODI, 'give (O)190*1'], checks=[
    ('it is done', over), ('the other is finished', finished('Cauliflower')), ('the riddle is left', left_over('Lab riddle', 'yours to do')), ('the building too', left_over('Raising Animals', 'yours to do')),
])
case('Yours', 'nothing else in the journal', **FARM, Set=['riddle'], checks=[
    ('it ends at once', ended('Done', "nothing to be done", by=200)), ('the farmer stayed', ends_in('Farm')), ('it says why', left_over('Lab riddle', 'yours to do')),
])
case('Yours', 'an empty journal', **FARM, checks=[('it says so', refused('nothing in your journal'))])

# --- The order of things
case('Order', 'the last day goes first', **FARM, Set=['deliver Jodi (O)190*1 title=Near', 'npc Jodi Farm+6,6', 'deliver Lewis (O)24*1 title=Last days=1', LEWIS, 'give (O)190*1 (O)24*1'], checks=[
    ('it is done', over), ('in that order', in_order('Last', 'Near')),
])
case('Order', 'otherwise the near one', **FARM, Set=['deliver Lewis (O)24*1 title=Far days=4', LEWIS, 'deliver Jodi (O)190*1 title=Near', 'npc Jodi Farm+6,6', 'give (O)190*1 (O)24*1'], checks=[
    ('it is done', over), ('in that order', in_order('Near', 'Far')),
])
case('Order', 'what a finished one brings on is done as well', **FARM, Set=['deliver Jodi (O)24*1 title=First next=101', JODI, 'give (O)24*1 (O)190*1'], checks=[
    ('it is done', over), ('both, one after the other', in_order('First', "Jodi's Request")), ('350g', earned(350)),
])
case('Order', 'only the one that was asked for', **FARM, Want='Parsnip', Set=[CAULI, JODI, 'deliver Lewis (O)24*1 title=Parsnip pay=50', LEWIS, 'give (O)190*1 (O)24*1'], checks=[
    ('it is done', over), ('that one is finished', finished('Parsnip')), ('the other is not', still_open('Cauliflower')), ('50g', earned(50)),
])

# --- The journal
case('Journal', 'a reward that was waiting', **FARM, Set=['finished 300', CAULI, JODI, 'give (O)190*1'], checks=[
    ('it is done', over), ('both were paid', earned(650)), ('nothing is waiting', lambda r: None if not r['uncollected'] else r['uncollected']),
])
case('Journal', 'nothing but rewards, on two pages', **FARM, Set=[*[f'finished {n * 10}' for n in range(1, 9)]], Act='shot@journal:quest-journal', checks=[
    ('it is done', over), ('all eight were paid', earned(360)), ('nothing is waiting', lambda r: None if not r['uncollected'] else r['uncollected']), ('the farmer stayed', ends_in('Farm')),
])
case('Journal', 'a long name with days left: the reward is lower down', **FARM, Set=['finished 300 title=The_Very_Long_Name_Of_A_Request_From_Somebody_In_Town days=2'], checks=[
    ('it is done', over), ('paid', earned(300)),
])
case('Journal', 'closed by the player', **FARM, Act='close@journal', Set=['finished 300', CAULI, JODI, 'give (O)190*1'], checks=[
    ('it stops', ended('ByPlayer', 'Quests stopped')), ('the farmer stayed', ends_in('Farm')),
])

# --- Special orders
case('Orders', 'the drop box', **FARM, Set=['order Willy found', 'give (O)684*200'], Ticks=20000, checks=[
    ('it is done', over), ('the order is complete', order_is('Willy', 'Complete')), ('100 were given', has('(O)684', 100)), ('paid', lambda r: None if r['earned'] > 0 and not r['uncollected'] else f"{r['earned']}g, waiting: {r['uncollected']}"),
])
case('Orders', 'into the shipping bin', **FARM, Set=['order Lewis found', 'date spring 5', 'give (O)248*150'], checks=[
    ('it ends of itself', over), ('it is in the bin', lambda r: None if sum(r['bin'].values()) >= 1 else f"in the bin: {r['bin']}, {r['parts']}, left: {r['left']}"), ('no more than asked for', lambda r: None if sum(r['bin'].values()) <= 100 else r['bin']),
])
case('Orders', 'found first: it does not count what is in a chest', **FARM, Set=['order Evelyn', 'chest Farm+5,4 (O)20*30'], checks=[
    ('it ends of itself', over), ('nothing is taken', left_in('Farm+5,4', '(O)20', 30)), ('the order is open', order_is('Evelyn', 'InProgress')), ('it says why', lambda r: None if r['left'] else 'it left nothing'),
])

# --- Stopping
GOING = [CAULI, JODI, 'give (O)190*1']
case('Stopping', 'Esc on the way', **FARM, Act='esc@120', Set=GOING, checks=[('it stops', ended('ByPlayer', 'Quests stopped', by=260)), ('the quest is open', still_open('Cauliflower'))])
case('Stopping', 'the key again', **FARM, Act='key@120:F1', Set=GOING, checks=[('it stops', ended('ByPlayer', 'Quests stopped', by=400)), ('the quest is open', still_open('Cauliflower'))])
case('Stopping', 'another key that starts something', **FARM, Act='key@120:F2', Set=GOING, checks=[('it stops, and that does not start', ended('ByPlayer', 'Quests stopped', by=400))])
case('Stopping', 'a menu', **FARM, Act='menu@120', Set=GOING, checks=[('it stops', lambda r: None if r['how'] != 'Done' and r['ticks'] < 260 else f"{r['how']} at {r['ticks']}")])
case('Stopping', 'hurt', **FARM, Act='hurt@120', Set=GOING, checks=[('it stops and says so', ended('Interrupted', 'you were hurt', by=260))])
case('Stopping', 'the player steers for a while', **FARM, Act='steer@120:90', Set=GOING, checks=[('it goes on, and is done', over), ('the quest is finished', finished('Cauliflower'))])
case('Stopping', 'steering beside whoever it is for', **FARM, Act='steer@Town:200', Set=GOING, checks=[('it goes on, and is done', over), ('the quest is finished', finished('Cauliflower'))])
case('Stopping', 'the chest shut by the player', **FARM, Act='close@chest', Set=[CAULI, JODI, 'chest Farm+5,4 (O)190*4'], checks=[('it stops', ended('ByPlayer', 'Quests stopped')), ('the quest is open', still_open('Cauliflower'))])
case('Stopping', 'the drop box shut by the player', **FARM, Act='close@box', Set=['order Willy found', 'give (O)684*200'], Ticks=20000, checks=[('it stops', ended('ByPlayer', 'Quests stopped'))])
case('Stopping', 'what it was bringing is gone on the way', **FARM, Act='drop@Town:(O)190', Set=GOING, checks=[('it ends of itself', over), ('it says why', left_over('Cauliflower', ''))])
case('Stopping', 'time to go home', **FARM, going='walking', Clock=True, StartTime=2430, Config={'Home.Enabled': 'true'}, Set=['deliver Lewis (O)24*1 title=Far', 'npc Lewis Beach<Town+3,4', 'give (O)24*1'], Ticks=20000, checks=[
    ('it gives way', lambda r: None if r['how'] != 'Done' or 'Far' in r['finished'] or r['left'] else f"{r['how']}: {r['ended']}"),
])

# --- By hand
case('By hand', 'the key', **FARM, Pick='key', Set=GOING, checks=[('it is done', over), ('the quest is finished', finished('Cauliflower'))])
case('By hand', 'Start on the first page, and yes to the question', **FARM, Pick='overview', Set=[CAULI, JODI, 'chest Farm+5,4 (O)190*4'], checks=[('it asked', lambda r: None if r['questions'] == 1 else r['asked']), ('it is done', over), ('the quest is finished', finished('Cauliflower'))])
case('By hand', 'Do my quests on the Quests page', **FARM, Pick='page', Set=[*GOING, 'riddle', 'greet Lewis Robin', LEWIS, ROBIN, 'order Willy', 'finished 120', 'quest 102'], Ticks=9000, checks=[('it set off', lambda r: None if r['steps'] else r['ended']), ('the quest is finished', lambda r: None if 'Cauliflower' in r['finished'] else r['finished'])])
case('By hand', 'Do it on one line', **FARM, Pick='row', Type='Parsnip', Set=[CAULI, JODI, 'deliver Lewis (O)24*1 title=Parsnip pay=50', LEWIS, 'give (O)190*1 (O)24*1'], checks=[('it is done', over), ('that one is finished', finished('Parsnip')), ('the other is not', still_open('Cauliflower'))])

# --- Longer ones
case('Longer', 'three slimes, and back to say so', **MOUNT, Ticks=60000, Set=[FOOD, 'elevator 0', 'slay Green_Slime*3 Lewis title=Slimes pay=360', LEWIS], checks=[
    ('it is done', over), ('the quest is finished', finished('Slimes')), ('360g', earned(360)), ('out of the mines again', ends_in('Town')),
])
case('Longer', 'the first five floors, and only that quest', **MOUNT, Ticks=60000, Want='Explore', Set=[FOOD, 'elevator 0', 'quest 14'], checks=[
    ('it is done', over), ('the quest is finished', lambda r: None if r['finished'] == ['Explore The Mine'] else r['finished']), ('floor 5', lambda r: None if r['deepest'] >= 5 else r['deepest']),
])
case('Longer', 'ore for Clint', **MOUNT, Ticks=60000, Set=[FOOD, 'elevator 0', 'collect Clint (O)378*6 title=Copper pay=100', 'npc Clint Town<BusStop+6,3'], checks=[
    ('it is done', over), ('the quest is finished', finished('Copper')), ('the ore is still the farmer\'s', lambda r: None if r['pack'].get('(O)378', 0) >= 6 else r['pack']), ('100g', earned(100)),
])
case('Longer', 'two sardines for Willy', **SEA, Ticks=60000, Set=['fish Willy (O)131*2 title=Sardines pay=80', 'npc Willy Beach<Town+4,6', 'chest Farm+5,4 (O)131*9'], checks=[
    ('it is done', over), ('nothing is asked: the chest does not count', not_asked), ('the quest is finished', finished('Sardines')), ('80g', earned(80)),
])
case('Longer', 'a whole morning', **FARM, Clock=True, StartTime=900, Ticks=60000, Set=['date spring 8', CAULI, 'quest 100', 'greet Lewis Robin Jodi Gus Emily Caroline', 'deliver Lewis (O)472*5 title=Seeds pay=300', 'go Beach title=Outing', 'collect Clint (O)378*0 title=Copper pay=100', 'chest Farm+5,4 (O)190*4', 'money 500'], checks=[
    ('it ends of itself', over), ('most of it is done', lambda r: None if len(r['finished']) >= 3 else f"{r['finished']}, left {r['left']}"), ('what is left is said', lambda r: None if len(r['open']) == len(r['left']) else f"{r['open']} / {r['left']}"),
])

# --- As a farmhand, in a game somebody else hosts (they have no mods, it's 10am on spring 5)
FARMHAND = dict(farmhand=True)
case('Farmhand', 'out of a chest, to Lewis', **FARM, **FARMHAND, Ticks=16000, Set=['deliver Lewis (O)24*1 title=Parsnip pay=50', 'chest Farm+5,4 (O)24*4'], checks=[
    ('it asks', asked(['Parsnip, from a chest'])), ('it ends of itself', over), ('it is finished, or it says why not', lambda r: None if 'Parsnip' in r['finished'] or 'Parsnip' in r['left'] else f"{r['finished']} {r['left']}"),
])
case('Farmhand', 'an outing and a reward', **TOWN, **FARMHAND, Set=['go Beach title=Outing pay=100', 'finished 200'], checks=[
    ('it is done', over), ('the quest is finished', finished('Outing')), ('300g', earned(300)),
])
case('Farmhand', 'introductions', **TOWN, **FARMHAND, Ticks=30000, Set=['greet Jodi Emily Haley Marnie'], checks=[
    ('it ends of itself', over), ('somebody was met', lambda r: None if r['greeted'] >= 1 else f"{r['left']}"),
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
            sc = dict(Name=label(c), Kind='quest', Ticks=12000, StartTime=1000, Pack='(T)Axe,(T)Hoe,(T)Pickaxe,(T)WateringCan,(W)47', Verbose=name.startswith('v'))
            sc.update({key: value for key, value in c['options'].items() if key not in ('first', 'going')})
            sc['Set'] = [s for s in sc.get('Set', []) if s.startswith('date')] + [s for s in sc.get('Set', []) if not s.startswith('date')]
            if not any(s.startswith('date') for s in sc['Set']):
                sc['Set'].insert(0, 'date spring 5')
            scenarios.append(sc)
        path = f'{S}/lab/plans/{run}.json'
        json.dump(dict(Out=f'{S}/lab/out/{run}.jsonl', Trace=f'{S}/lab/out/{run}.trace', Speed=speed, DrawEvery=30, Join='127.0.0.1' if join else '', Scenarios=scenarios),
                  open(path, 'w'), indent=1)
        if farm is None:
            print(f'{run}\t{path}')
            continue
        host = dict(Out=f'{S}/lab/out/{run}-host.jsonl', Ready=f'{S}/lab/out/{run}.ready', Speed=speed, DrawEvery=30, Season='spring', Day=5, ClockStop=1000, Farm=farm)
        json.dump(host, open(f'{S}/lab/plans/{run}-host.json', 'w'), indent=1)
        print(f'{run}\t{path}\t{S}/lab/plans/{run}-host.json')


def check(name, only, join):
    results = {}
    for run, _, _ in rounds(name, only, join):
        path = f'{S}/lab/out/{run}.jsonl'
        if os.path.exists(path):
            for line in open(path):
                r = json.loads(line)
                if r.get('kind') == 'quest':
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
        r.update({key: c['options'][key] for key in ('first', 'going') if key in c['options']})
        print(f"  {c['name']}  ({r['ticks'] / 60:.0f}s of game time, {r['walked']:.0f} tiles walked, {len(r['steps'])} steps, slowest {r['slowest']} ms)")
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
        if wrongs or os.environ.get('QUEST_VERBOSE'):
            print(f"          {r['how']}: {r['ended']!r}, note {r['note']}; said {r['said']}\n          steps {r['steps']}\n          finished {r['finished']}, open {r['open']}, waiting {r['uncollected']}, left {r['left']}, orders {r['orders']} {r['parts']}\n"
                  f"          from {r['from']} to {r['end']} through {r['places']}; earned {r['earned']}, pack {r['pack']}, chests {r['chests']}, bin {r['bin']}\n          menus {r['menus']}, asked {r['asked']}, notes {r['notes']}, slowest {r['slowest']} ms: {r['slowestAt']}")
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
        elif opt == '--part':
            i, n = args.pop(0).split('/')
            PART = (int(i) - 1, int(n))
    if verb == 'list':
        listing()
    elif verb == 'plan':
        plan(args[0], speed, only, join)
    else:
        sys.exit(check(args[0], only, join))
