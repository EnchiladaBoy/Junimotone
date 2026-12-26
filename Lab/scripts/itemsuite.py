#!/usr/bin/env python3
"""The in-game item suite: getting what's picked on the Items tab, run in the real game.

    itemsuite.py plan  [--speed N] [--only text] [--part i/n] [--join] <name>   write the lab plans; print a line for each game to run
                                                           (--join: the cases for a farmhand's game, with plans for the host's)
    itemsuite.py check [--only text] [--part i/n] [--join] <name>               read the lab's results; pass or fail per check; exit 1 if any fail
    itemsuite.py list                                              the cases and what each one checks

item-suite.sh runs the lot. Each case puts something wanted in the world (a quest, an order, a bundle, or an
item to look up), puts it somewhere (a chest, the ground, a tree, a shop's shelves), starts the errand the way
the Find items page does (for a quest: the way a click on one of its places on the Quests page does) and then reads what's in the backpack, the chests and the purse, and where the farmer is.
"""
import json, os, re, sys

S = os.environ.get('JUNIMOTONE_LAB', os.path.expanduser('~/junimotone-lab'))
CASES = []
PART = (0, 1)      # --part 2/4: the second of every four cases


def case(group, name, checks, farmhand=False, host=None, **options):
    CASES.append(dict(group=group, name=name, checks=checks, farmhand=farmhand, host=host or 'clear', options=options))


# ---------------------------------------------------------------- checks (each returns None, or what's wrong)
def done(r):
    if r['note'] is not None:
        return f"the lab had to end it ({r['note']}): {r['ended']}"
    if r['how'] != 'Done':
        return f"it ended as {r['how']}: {r['ended']}"
    if r['open']:
        return f"a menu was left open: {r['open']}"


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
        if text not in r['hud']:
            return f"it said: {r['hud']}"
        if r['end'] != r['from']:
            return f"the farmer moved from {r['from']} to {r['end']}"
    return check


def went(*places):
    """The first places it goes through."""
    return lambda r: None if r['places'][:len(places)] == list(places) else f"it went {' > '.join(r['places'])}"


def has(item, count):
    def check(r):
        got = r['pack'].get(item, 0)
        if got != count:
            return f"{got} of {item} in the backpack: {r['pack']}"
    return check


def only_has(**_):
    pass


def left_in(chest, item, count):
    def check(r):
        got = r['chests'][chest].get(item, 0)
        if got != count:
            return f"{got} of {item} left in it: {r['chests']}"
    return check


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


def beside_person(r):
    if r['person'] != 1:
        return f"{r['person']} tiles from them, at {r['end']}"


def in_hand(item, count):
    def check(r):
        if r['held'] != f'{item}*{count}':
            return f"in hand: {r['held']}"
    return check


def at_box(r):
    if r['box'] != 1:
        return f"{r['box']} tiles from it, at {r['end']}"


def ends_in(place):
    return lambda r: None if r['endPlace'] == place else f"the farmer is in {r['endPlace']}"


def used(*want):
    def check(r):
        if r['used'] != list(want):
            return f"it used {r['used']}"
    return check


def spent(gold):
    return lambda r: None if r['spent'] == gold else f"{r['spent']}g spent"


def asked(text):
    return lambda r: None if text in r['asked'] and (text or not r['asked']) else f"it asked: {r['asked']!r}"


not_asked = lambda r: None if not r['asked'] else f"it asked: {r['asked']!r}"


def lists(*parts):
    """The sources it lists, in order, each by a bit of its line; nothing else."""
    def check(r):
        if len(r['sources']) != len(parts) or any(part not in line for part, line in zip(parts, r['sources'])):
            return f"it lists {r['sources']}"
    return check


def first_listed(part):
    return lambda r: None if r['sources'] and part in r['sources'][0] else f"it lists {r['sources']}"


def hint(text):
    return lambda r: None if text in r['hint'] else f"it says: {r['hint']!r}"


def asks_for(*parts):
    def check(r):
        lines = [n[len('asked for: '):] for n in r['notes'] if n.startswith('asked for: ')]
        for part in parts:
            if not any(part in line for line in lines):
                return f"nothing with {part!r} in {lines}"
    return check


ALWAYS = [('the farmer can move afterwards, and nothing else was started', lambda r: None if (r['canMove'] or r['open'] == 'BobberBar') and not r['mining'] and not r['farming'] else f"can move {r['canMove']}, mining {r['mining']}, farming {r['farming']}")]

# ---------------------------------------------------------------- the cases
FARM = dict(From='Farm')

# --- Chests
case('Chests', 'a looked-up item out of a chest', **FARM, Set=['chest Farm+5,4 (O)24*8'], Want='(O)24*3', checks=[
    ('it is done', done), ('3 of the 8 are in the backpack', has('(O)24', 3)), ('and 5 are left', left_in('Farm+5,4', '(O)24', 5)), ('from the one place', used('Chest Farm 3')), ('nothing was asked', not_asked),
])
case('Chests', 'a whole stack is taken in one click', **FARM, Set=['chest Farm+5,4 (O)24*8'], Want='(O)24*8', checks=[
    ('it is done', done), ('all 8', has('(O)24', 8)), ('in one click', lambda r: None if r['clicks'] == 1 else f"{r['clicks']} clicks"),
])
case('Chests', 'more are added to what is held', **FARM, Set=['give (O)24*2', 'chest Farm+5,4 (O)24*8'], Want='(O)24*3', checks=[('it is done', done), ('5 now', has('(O)24', 5))])
case('Chests', 'two chests, neither with enough', **FARM, Set=['chest Farm+5,4 (O)24*4', 'chest Farm+-6,6 (O)24*3'], Want='(O)24*6', checks=[
    ('it is done', done), ('6', has('(O)24', 6)), ('4 from the near one and 2 from the other', used('Chest Farm 4', 'Chest Farm 2')),
])
case('Chests', 'the chest with enough before a nearer one without', **FARM, Set=['chest Farm+3,2 (O)24*2', 'chest Farm+-8,8 (O)24*9'], Want='(O)24*6', checks=[
    ('it is done', done), ('all from the one', used('Chest Farm 6')), ('the near one untouched', left_in('Farm+3,2', '(O)24', 2)),
])
case('Chests', 'not enough anywhere', **FARM, Set=['chest Farm+5,4 (O)259*4'], Want='(O)259*10', checks=[
    ('it says how many it got', ended('Short', 'Got 4 of 10')), ('and has them', has('(O)259', 4)),
])
case('Chests', 'the farmhouse, from the farm', **FARM, Set=['chest FarmHouse+3,-3 (O)24*8'], Want='(O)24*3', checks=[('it is done', done), ('3', has('(O)24', 3)), ('in the house', ends_in('FarmHouse'))])
case('Chests', 'the fridge', **FARM, Set=['fridge (O)174*4'], Want='(O)174*2', checks=[
    ('it is done', done), ('2', has('(O)174', 2)), ('2 left', left_in('fridge', '(O)174', 2)), ('it is called the fridge', first_listed('in the fridge')),
])
case('Chests', 'a big chest, a Junimo chest and a mini-fridge', **FARM, Set=['chest Farm+5,4 big (O)24*2', 'chest Farm+7,4 junimo (O)24*2', 'chest Farm+9,4 mini (O)24*2'], Want='(O)24*6', checks=[
    ('it is done', done), ('6', has('(O)24', 6)), ('from three places', lambda r: None if len(r['used']) == 3 else r['used']),
])
case('Chests', 'a chest in town, brought home to nobody', **FARM, Set=['chest Town<BusStop+3,2 (O)24*5'], Want='(O)24*5', checks=[('it is done', done), ('5', has('(O)24', 5)), ('it walked to town', ends_in('Town'))])
case('Chests', 'the least valuable quality is taken first', **FARM, Set=['chest Farm+5,4 (O)24*5@2 (O)24*5'], Want='(O)24*3', checks=[
    ('it is done', done), ('3 plain ones', has('(O)24', 3)), ('the gold ones untouched', has('(O)24@2', 0)),
])
case('Chests', 'a fenced-in chest is not offered', **FARM, Set=['chest Farm+6,8 (O)259*5', 'wall Farm+6,8 2'], Want='(O)259*1', checks=[
    ('there is no source', lists()), ('it says so and stays put', refused('no Fiddlehead Fern to be had')),
])
case('Chests', 'a full backpack', **FARM, Set=['chest Farm+5,4 (O)24*5', 'full'], Want='(O)24*3', checks=[('it stops and says why', ended('Short', 'no room in the backpack')), ('nothing was taken', left_in('Farm+5,4', '(O)24', 5))])
case('Chests', 'a full backpack with a stack of it already', **FARM, Set=['give (O)24*2', 'chest Farm+5,4 (O)24*5', 'full'], Want='(O)24*3', checks=[('it is done', done), ('5', has('(O)24', 5))])
case('Chests', 'someone empties the chest on the way', **FARM, Set=['chest Farm+12,12 (O)259*5'], Want='(O)259*3', Act='take@20', checks=[('it says there is nowhere left', ended('Short', "Couldn't get Fiddlehead Fern"))])
case('Chests', 'something to plant in hand', **FARM, Set=['give (O)472*5', 'chest Farm+5,4 (O)24*5'], Want='(O)24*3', Pack='', checks=[('it is done', done), ('3', has('(O)24', 3)), ('the seeds are still there', has('(O)472', 5))])
case('Chests', 'the picked chest and no other', **FARM, Set=['chest Farm+5,4 (O)24*4', 'chest FarmHouse+3,-3 (O)24*3'], Want='(O)24*6', Pick='farmhouse', checks=[
    ('it stops at that', ended('Short', 'Got 3 of 6')), ('the other is untouched', left_in('Farm+5,4', '(O)24', 4)),
])
case('Chests', 'with a controller', **FARM, Pad=True, Set=['chest Farm+5,4 (O)24*8'], Want='(O)24*3', checks=[('it is done', done), ('3', has('(O)24', 3)), ('5 left', left_in('Farm+5,4', '(O)24', 5))])
case('Chests', 'an auto-grabber', **FARM, Set=['grabber Farm+5,4 (O)184*6'], Want='(O)184*2', checks=[('it is done', done), ('2', has('(O)184', 2)), ('4 left', left_in('Farm+5,4', '(O)184', 4))])

# --- Lying about, ripe, finished
case('Picking', 'forage in the forest', **FARM, Set=['lie Forest<Farm+3,4 (O)18', 'lie Forest<Farm+1,6 (O)18'], Want='(O)18*2', checks=[
    ('it is done', done), ('2', has('(O)18', 2)), ('one stop', used('Lying Forest 2')), ('listed as one', first_listed('2 lying about')),
])
case('Picking', 'only as many as are wanted', **FARM, Set=['lie Farm+3,4 (O)18', 'lie Farm+6,6 (O)18', 'lie Farm+9,6 (O)18'], Want='(O)18*2', checks=[('it is done', done), ('2', lambda r: None if 2 <= sum(v for k, v in r['pack'].items() if k.startswith('(O)18')) <= 4 and r['walks'] == 2 else f"{r['pack']}, {r['walks']} walks")])
case('Picking', 'a ripe crop', **FARM, Set=['crop Farm+3,4 472 3,1'], Want='(O)24*2', checks=[('it is done', done), ('2 or more', lambda r: None if sum(v for k, v in r['pack'].items() if k.startswith('(O)24')) >= 2 else r['pack']), ('from the crop', lambda r: None if r['used'] and r['used'][0].startswith('Crop Farm') else r['used'])])
case('Picking', 'wheat, with the scythe', **FARM, StartTime=1000, Set=['date summer 5', 'crop Farm+3,4 483 3,2'], Want='(O)262*3', checks=[('it is done', done), ('3 or more', lambda r: None if r['pack'].get('(O)262', 0) >= 3 else r['pack'])])
case('Picking', 'wheat, with no scythe', **FARM, Set=['date summer 5', 'crop Farm+3,4 483 3,2'], Want='(O)262*3', Pack='(T)Axe', checks=[('it says what is missing', refused('needs a scythe'))])
case('Picking', 'cherries off the tree', **FARM, Set=['tree Farm+4,6 628 3 (O)638'], Want='(O)638*3', checks=[('it is done', done), ('3', has('(O)638', 3)), ('from the tree', used('Tree Farm 3'))])
case('Picking', 'berries off a bush', **FARM, Set=['date spring 16', 'bush Forest<Farm+3,5 1'], Want='(O)296*1', checks=[('it is done', done), ('at least 1', lambda r: None if r['pack'].get('(O)296', 0) >= 1 else r['pack'])])
case('Picking', 'a finished keg', **FARM, Set=['machine Farm+4,4 (BC)12 (O)346'], Want='(O)346*1', checks=[('it is done', done), ('1', has('(O)346', 1)), ('from the keg', first_listed('ready in a Keg'))])
case('Picking', 'someone else picks it first', **FARM, Set=['lie Farm+10,12 (O)18'], Want='(O)18*1', Act='clean@20', checks=[('it says there is nowhere left', ended('Short', "Couldn't get Daffodil"))])
case('Picking', 'the chest first, then the ground', **FARM, Set=['chest Farm+5,4 (O)18*2', 'lie Farm+3,2 (O)18'], Want='(O)18*3', checks=[('it is done', done), ('in that order', used('Chest Farm 2', 'Lying Farm 1'))])

# --- Quests
case('Quests', "Robin's lost axe", **FARM, Set=['quest 100', 'npc Robin ScienceHouse:8,18'], Want='quest', checks=[
    ('it is done', done), ('the axe', has('(O)788', 1)), ('from the ground in the forest', used('Lost Forest 1')), ('beside Robin', beside_person), ('asked for by name', asks_for("Robin's Lost Axe")),
])
case('Quests', "Lewis's shorts, in Marnie's house", StartTime=1000, From='Town<BusStop', Set=['quest 102', 'npc Lewis Town<BusStop+6,3'], Want='quest', Ticks=16000, checks=[
    ('it is done or says why not', lambda r: None if r['how'] in ('Done', 'Short') and r['note'] is None else f"{r['how']}: {r['ended']} {r['note']}"),
])
case('Quests', 'something to bring, out of a chest', **FARM, Set=['deliver Jodi (O)190*1', 'npc Jodi Town<BusStop+6,3', 'chest Farm+5,4 (O)190*4'], Want='quest', checks=[
    ('it is done', done), ('1 taken', left_in('Farm+5,4', '(O)190', 3)), ('beside Jodi', beside_person), ('with it in hand', in_hand('(O)190', 1)), ('the quest is still open: handing over is the player\'s', lambda r: None if r['quests'] == 1 else r['quests']),
])
case('Quests', 'a stack to bring, from a far row of the backpack', **FARM, Set=['deliver Robin (O)709*10', 'npc Robin Town<BusStop+6,3', 'give (O)709*12'], Want='quest', Pack='(T)Axe,(T)Hoe,(T)Pickaxe,(T)WateringCan,(W)47,(T)CopperAxe,(T)CopperHoe,(T)SteelAxe,(T)SteelHoe,(T)GoldAxe,(T)GoldHoe,(T)IridiumAxe,(T)IridiumHoe,(T)SteelPickaxe', checks=[
    ('it is done', done), ('beside Robin', beside_person), ('the 12 in hand', in_hand('(O)709', 12)), ('it went to no chest', used()),
])
case('Quests', 'the bar at the top keeps off the toolbar, setting out from the south end of town', From='Town<Beach', Set=['give (O)190*1', 'deliver Jodi (O)190*1', 'npc Jodi Town<BusStop+6,3'], Want='quest', Zoom=0.75, Drawn=True, checks=[
    ('it is done', done), ('the bar is never over the toolbar', bar_clear('ErrandPilot'))])
case('Quests', 'the bar at the top keeps off the toolbar, bringing it there', From='Town<BusStop', Set=['give (O)190*1', 'deliver Jodi (O)190*1', 'npc Jodi Town<Beach'], Want='quest', Zoom=0.75, Drawn=True, Act='shot@700:bar-item', checks=[
    ('it is done', done), ('the bar is never over the toolbar', bar_clear('ErrandPilot'))])
case('Quests', 'ore to collect does not come out of a chest', **FARM, Set=['collect Clint (O)378*5', 'chest Farm+5,4 (O)378*50', 'npc Clint Town<BusStop+6,3'], Want='quest', checks=[
    ('the chest is not offered', lambda r: None if not any('chest' in s for s in r['sources']) else r['sources']),
])
case('Quests', 'everything collected: just the talking', **FARM, Set=['collect Clint (O)378*0', 'npc Clint Town<BusStop+6,3', 'give (O)378*5'], Want='quest', checks=[
    ('it is done', done), ('beside Clint', beside_person), ('and not holding a present out', lambda r: None if not r['held'].startswith('(O)') else r['held']),
])
case('Quests', 'a harvest counts from the soil and not the chest', **FARM, Set=['harvest (O)24*2', 'chest Farm+5,4 (O)24*9', 'crop Farm+3,6 472 3,1'], Want='quest', checks=[
    ('it is done', done), ('the chest is untouched', left_in('Farm+5,4', '(O)24', 9)),
])
case('Quests', 'the quest is given up on the way', **FARM, Set=['deliver Jodi (O)190*1', 'npc Jodi Town<BusStop+6,3', 'chest Farm+12,12 (O)190*4'], Want='quest', Act='done@30', checks=[('it says it is not needed any more', ended('Done', "isn't needed any more"))])
case('Quests', 'who it is for cannot be got to', **FARM, StartTime=700, Set=['deliver Pierre (O)190*1', 'npc Pierre SeedShop:4,17', 'chest Farm+5,4 (O)190*4'], Want='quest', Ticks=12000, checks=[
    ('it has it and says why not', ended('NotDelivered', "couldn't get to Pierre")), ('it has it', has('(O)190', 1)),
])

# --- Orders
case('Orders', 'into the drop box', **FARM, Set=['order Evelyn', 'chest Farm+5,4 (O)20*30'], Want='order', checks=[
    ('found first: the chest does not count for that', lambda r: None if not any('chest' in s for s in r['sources']) else r['sources']),
    ('asked for', asks_for('Leek')),
])

case('Orders', 'everything there: to the box', **FARM, Set=['order Willy found', 'give (O)684*200'], Want='order', checks=[
    ('asked for', asks_for('Bug Meat')), ('it is done', done), ('in front of the box', at_box),
])

# --- Bundles
case('Bundles', 'the notes, read', **FARM, Set=['bundles', 'chest Farm+5,4 (O)16*2'], Want='bundle:Wild Horseradish', checks=[
    ('it is done', done), ('1 taken', has('(O)16', 1)), ('in the Community Center', ends_in('CommunityCenter')), ('in front of the note', at_box),
])
case('Bundles', 'a quality that is not good enough is left', **FARM, Set=['bundles 13 14', 'chest Farm+5,4 (O)24*9 (O)24*5@2'], Want='bundle:Parsnip Quality', checks=[
    ('5 gold ones', has('(O)24@2', 5)), ('no plain ones', has('(O)24', 0)),
])

# --- Shops
PIERRE = ['npc Pierre SeedShop:4,17']
TOWN = dict(From='Town<BusStop')
case('Shops', 'seeds from Pierre, after a yes', **TOWN, Set=PIERRE + ['money 500'], Want='(O)472*5', checks=[
    ('it asks first: what, how many, where and for how much', asked("Buy 5 x Parsnip Seeds at Pierre's General Store for 100g?")), ('it is done', done), ('5', has('(O)472', 5)), ('100g paid, and no more', spent(100)), ('from the shop', used('Shop SeedShop 5')),
    ('the line has the price and the hours', first_listed("Pierre's General Store, 20g, open until ")),
])
case('Shops', 'no means no', **TOWN, Set=PIERRE + ['money 500'], Want='(O)472*5', Buy='no', checks=[('it does not set off', lambda r: None if r['end'] == r['from'] and r['how'] == 'ByPlayer' else f"{r['how']} at {r['end']}"), ('nothing paid', spent(0)), ('nothing bought', has('(O)472', 0))])
case('Shops', 'Esc means no', **TOWN, Set=PIERRE + ['money 500'], Want='(O)472*5', Buy='esc', checks=[('it does not set off', lambda r: None if r['end'] == r['from'] and r['how'] == 'ByPlayer' else f"{r['how']} at {r['end']}"), ('nothing paid', spent(0))])
case('Shops', 'no to buying, but yes to the chest', From='Farm', Set=PIERRE + ['money 500', 'chest Farm+5,4 (O)472*3'], Want='(O)472*5', Buy='no', checks=[('it asks about the other 2', asked('Buy 2 x Parsnip Seeds')), ('it gets the 3', ended('Short', 'Got 3 of 5')), ('nothing paid', spent(0)), ('3', has('(O)472', 3))])
case('Shops', 'the chest first, then the shop for the rest', From='Farm', Set=PIERRE + ['money 500', 'chest Farm+5,4 (O)472*3'], Want='(O)472*5', checks=[('it is done', done), ('in that order', used('Chest Farm 3', 'Shop SeedShop 2')), ('40g paid', spent(40)), ('5', has('(O)472', 5))])
case('Shops', 'money for some of them', **TOWN, Set=PIERRE + ['money 70'], Want='(O)472*5', checks=[('it says how many, and how many are needed', asked("Buy 3 x Parsnip Seeds at Pierre's General Store for 60g? (5 x Parsnip Seeds needed)")), ('it gets 3', ended('Short', 'Got 3 of 5')), ('60g', spent(60))])
case('Shops', 'no money', **TOWN, Set=PIERRE + ['money 10'], Want='(O)472*5', checks=[('it says so and stays put', refused("Parsnip Seeds costs 20g at Pierre's General Store, and you don't have that")), ('it does not ask', not_asked)])
case('Shops', 'the money is gone by the time it is there', **TOWN, Set=PIERRE + ['money 500'], Want='(O)472*5', Act='money@200:30', checks=[('it buys what it can', ended('Short', 'Got 1 of 5'))])
case('Shops', 'before opening time', **TOWN, StartTime=700, Set=PIERRE + ['money 500'], Want='(O)472*5', checks=[('it says when it opens', refused('shut until 9am')), ('it does not ask', not_asked)])
case('Shops', 'on a Wednesday', **TOWN, Set=PIERRE + ['date spring 3', 'money 500'], Want='(O)472*5', checks=[('it asks about JojaMart instead', asked('at JojaMart for 125g')), ('it is done', done), ('5', has('(O)472', 5))])
case('Shops', "on a Wednesday, picked all the same", **TOWN, Set=PIERRE + ['date spring 3', 'money 500'], Want='(O)472*5', Pick="Pierre's", checks=[('it says so', refused('shut on Wednesdays'))])
case('Shops', 'it shuts before the farmer could be there', **TOWN, StartTime=2050, Set=PIERRE + ['money 500'], Want='(O)472*5', checks=[('it says so, or gets there', lambda r: None if 'shuts at 9pm' in r['hud'] or r['how'] == 'Done' else r['hud'] + r['ended'])])
case('Shops', 'it shuts on the way', **TOWN, StartTime=1200, Set=PIERRE + ['money 500'], Want='(O)472*5', Act='time@200:2110', checks=[('it says why', ended('Short', 'Open 9:00am')), ('nothing paid', spent(0))])
case('Shops', 'the keeper leaves the counter on the way', **TOWN, Set=PIERRE + ['money 500'], Want='(O)472*5', Pick="Pierre's", Act='set@200:npc Pierre SeedShop:8,22', Ticks=4000, checks=[('it waits a while, or is told, and says so', lambda r: None if r['how'] == 'Short' and r['spent'] == 0 else f"{r['how']}: {r['ended']}")])
case('Shops', "after five Pierre has left the counter", **TOWN, StartTime=1730, Set=['npc Pierre SeedShop:10,20', 'money 500', 'seen 191393'], Want='(O)472*5', checks=[('it says so and stays put', refused("Pierre isn't at the counter")), ('JojaMart, which has closed down, is not in the list', lambda r: None if not any('Joja' in s for s in r['sources']) else r['sources'])])
case('Shops', 'JojaMart, while it is there', **TOWN, StartTime=1730, Set=['npc Pierre SeedShop:10,20', 'money 500'], Want='(O)472*5', checks=[('it asks with that price', asked('at JojaMart for 125g')), ('it is done', done), ('5', has('(O)472', 5)), ('125g', spent(125))])
case('Shops', 'the keeper is away', **TOWN, Set=['npc Robin Beach:20,20', 'money 500'], Want='(O)388*5', checks=[('it says so and stays put', refused("Robin isn't at the counter"))])
case('Shops', 'wood from Robin, who asks what it is to be', From='Mountain<Town', StartTime=1000, Set=['npc Robin ScienceHouse:8,18', 'money 500'], Want='(O)388*20', checks=[('it is done', done), ('20', has('(O)388', 20)), ('paid what was asked', lambda r: None if r['spent'] > 0 and f"for {r['spent']}g" in r['asked'] else f"{r['spent']} {r['asked']}")])
case('Shops', 'ore from Clint, who asks too', **TOWN, Set=['npc Clint Blacksmith:3,13', 'money 5000'], Want='(O)378*7', checks=[('it is done', done), ('7', has('(O)378', 7))])
case('Shops', 'hay from Marnie, who asks too', From='Forest<Farm', Set=['npc Marnie AnimalShop:12,14', 'money 5000'], Want='(O)178*12', checks=[('it is done', done), ('12', has('(O)178', 12))])
case('Shops', 'beer from Gus', **TOWN, StartTime=1400, Set=['npc Gus Saloon:10,18', 'money 5000'], Want='(O)346*2', checks=[('it is done', done), ('2', has('(O)346', 2))])
case('Shops', 'bait from Willy', From='Beach<Town', Set=['npc Willy FishShop:5,4', 'money 5000'], Want='(O)685*150', Config={}, checks=[('it is done, or says he has none yet', lambda r: None if r['how'] == 'Done' or 'no Bait to be had' in r['hud'] else f"{r['how']} {r['ended']}")])
case('Shops', 'medicine from the clinic', **TOWN, Set=['npc Harvey Hospital:5,15', 'money 5000'], Want='(O)349*2', checks=[('it is done', done), ('2', has('(O)349', 2))])
case('Shops', 'a hundred and fifty of one thing', **TOWN, Set=PIERRE + ['money 50000'], Want='(O)472*150', checks=[('it is done', done), ('150', has('(O)472', 150)), ('3,000g', spent(3000)), ('asked with the total', asked('for 3,000g'))])
case('Shops', 'something far down the list', **TOWN, Set=PIERRE + ['money 50000'], Want='(O)628*2', checks=[('it is done', done), ('2', has('(O)628', 2))])
case('Shops', 'an ice cream in summer', **TOWN, StartTime=1300, Set=['date summer 9', 'npc Alex Town:88,90', 'money 5000'], Want='(O)233*1', checks=[('it is done', done), ('1', has('(O)233', 1))])
case('Shops', 'the travelling cart on a Friday', From='Forest<Farm', StartTime=1000, Set=['date spring 5', 'cart', 'money 500000'], Want='cart', checks=[('it is done', done), ('from the cart', lambda r: None if r['used'] == ['Shop Forest 1'] else r['used']), ('paid what was asked', lambda r: None if r['spent'] > 0 and f"for {r['spent']:,}g" in r['asked'] else f"{r['spent']} {r['asked']}")])
case('Shops', 'something lying in front of the travelling cart', From='Forest<Farm', StartTime=1000, Set=['date spring 5', 'cart', 'cartfront (O)18', 'money 500000'], Want='cart', checks=[('it says so and does not set off', refused('something is in the way')), ('nothing paid', spent(0))])
case('Shops', 'a full backpack', **TOWN, Set=PIERRE + ['money 500', 'full'], Want='(O)472*5', checks=[('it says there is no room', ended('Short', 'no room in the backpack')), ('nothing paid', spent(0))])
case('Shops', 'with a controller', **TOWN, Pad=True, Set=PIERRE + ['money 500'], Want='(O)472*5', checks=[('it is done', done), ('5', has('(O)472', 5)), ('100g', spent(100))])
case('Shops', 'the shop closed by the player', **TOWN, Set=PIERRE + ['money 50000'], Want='(O)472*150', Act='close@shop', checks=[('it stops', ended('ByPlayer', 'Errand stopped')), ('only what was bought is paid for', lambda r: None if r['spent'] <= 3000 else r['spent'])])

# --- Fishing (the test save has the fish bite fast; one case below waits like a real game)
def at_least(item, count):
    """That many, of any quality."""
    def check(r):
        got = sum(n for name, n in r['pack'].items() if name.split('@')[0] == item)
        if got < count:
            return f"{got} of {item} in the backpack: {r['pack']}"
    return check


rod_away = ('the line is in, and the fishing help is as it was', lambda r: None if not r['errandFishing'] and not r['lineOut'] else f"still on: {r['errandFishing']}, line out: {r['lineOut']}")
RODS = '(T)Axe,(T)Pickaxe,(W)47,(T)IridiumRod'
SEA = dict(From='Beach<Town', Pack=RODS)
RIVER = dict(From='Town<BusStop', Pack=RODS)
case('Fishing', 'sardines, from town to the sea', **RIVER, Ticks=30000, Want='(O)131*2', checks=[('it is done', done), ('2', at_least('(O)131', 2)), ('at the beach', ends_in('Beach')), ('listed with the hours', first_listed('Bites at Pelican Beach, until 7pm')), rod_away])
case('Fishing', 'as a beginner', **SEA, Ticks=40000, Set=['level fishing 0'], Want='(O)131*1', checks=[('it is done', done), ('1', at_least('(O)131', 1)), rod_away])
case('Fishing', 'with the wait for a bite of a real game', **SEA, Ticks=60000, Config={'Test.FastBites': 'false'}, Want='(O)131*1', checks=[('it is done', done), ('1', at_least('(O)131', 1)), rod_away])
case('Fishing', "with the Fishing tab's help switched off", **SEA, Ticks=30000, Config={'AutoFishing': 'false'}, Want='(O)131*1', checks=[('it is done', done), ('1', at_least('(O)131', 1)), rod_away])
case('Fishing', 'sunfish in the river', **RIVER, Ticks=30000, Want='(O)145*2', checks=[('it is done', done), ('2', at_least('(O)145', 2)), rod_away])
case('Fishing', 'a fish of the forest river, not of its lake', From='Forest<Farm', Pack=RODS, Ticks=30000, Want='(O)145*1', checks=[('it is done', done), ('1', at_least('(O)145', 1)), ('in the forest', ends_in('Forest'))])
case('Fishing', 'largemouth bass in the mountain lake', From='Mountain<Town', Pack=RODS, Ticks=40000, Want='(O)136*1', checks=[('it is done', done), ('1', at_least('(O)136', 1)), ('in the mountains', ends_in('Mountain'))])
case('Fishing', 'catfish in the rain', **RIVER, Ticks=40000, Set=['rain'], Want='(O)143*1', checks=[('it is done', done), ('1', at_least('(O)143', 1)), rod_away])
case('Fishing', 'seaweed, which is no fish', **SEA, Ticks=40000, Want='(O)152*2', checks=[('it is done', done), ('2', at_least('(O)152', 2)), rod_away])
case('Fishing', 'with a controller', **SEA, Pad=True, Ticks=30000, Want='(O)131*1', checks=[('it is done', done), ('1', at_least('(O)131', 1)), rod_away])
case('Fishing', 'catfish on a dry day', **RIVER, Want='(O)143*1', checks=[('no water is offered', lists()), ('it says when', refused('in the rain'))])
case('Fishing', 'tuna in spring', **RIVER, Want='(O)130*1', checks=[('no water is offered', lists()), ('it says when', refused('in summer and winter'))])
case('Fishing', 'bream in the morning', **RIVER, Want='(O)132*1', checks=[('it says from when', refused('not until 6pm'))])
case('Fishing', 'a legend, which is the player\'s to catch', **SEA, Set=['date summer 5', 'level fishing 10'], Want='(O)159*1', checks=[('no water is offered', lists()), ('and it stays put', refused('no Crimsonfish to be had'))])
case('Fishing', 'no rod', From='Town<BusStop', Want='(O)131*1', checks=[('it says so', refused('you need a fishing rod'))])
case('Fishing', 'a training rod and a hard fish', From='Town<BusStop', Pack='(T)TrainingRod', Set=['rain'], Want='(O)143*1', checks=[('it says so', refused('too hard for a training rod'))])
case('Fishing', 'it stops biting', **SEA, Ticks=30000, Want='(O)131*50', Act='time@fishing:1910', checks=[('it says so', lambda r: None if r['how'] == 'Short' and 'stopped biting' in r['ended'] else f"{r['how']}: {r['ended']}"), rod_away])
case('Fishing', 'too tired', **SEA, Ticks=30000, Set=['energy 24'], Want='(O)131*50', checks=[('it says so', lambda r: None if r['how'] == 'Short' and 'too tired to fish' in r['ended'] else f"{r['how']}: {r['ended']}"), ('and has not worn the farmer out', lambda r: None if r['energy'] > 0 else r['energy']), rod_away])
SALAD = 'give (O)196*5'
case('Fishing', 'tired, with something to eat', **SEA, Ticks=60000, Set=['energy 35', SALAD], Want='(O)131*5', checks=[('it is done', done), ('5', at_least('(O)131', 5)), ('it has eaten', lambda r: None if r['pack'].get('(O)196', 0) < 5 else r['pack']), rod_away])
case('Fishing', 'too tired for even one cast, with something to eat', **SEA, Ticks=40000, Set=['energy 4', SALAD], Want='(O)131*2', checks=[('it is done', done), ('2', at_least('(O)131', 2)), ('it has eaten', lambda r: None if r['pack'].get('(O)196', 0) < 5 else r['pack']), rod_away])
case('Fishing', 'Esc in the middle of a meal', **SEA, Ticks=30000, Set=['energy 24', SALAD], Want='(O)131*50', Act='esc@eating', checks=[('it stops', ended('ByPlayer', 'Errand stopped')), rod_away])
case('Fishing', 'the way-home key in the middle of a meal', **SEA, Ticks=30000, Set=['energy 24', SALAD], Want='(O)131*50', Act='key@eating:F3', checks=[('it stops for that', ended('ByPlayer', "it's time to go home"))])
case('Fishing', 'the backpack fills up', **SEA, Ticks=60000, Set=['give (O)131*997', 'full'], Want='(O)131*1100', checks=[('it says so', ended('Short', 'no room in the backpack')), rod_away])
case('Fishing', 'Esc with the line out', **SEA, Ticks=30000, Want='(O)131*50', Act='esc@fishing', checks=[('it stops', ended('ByPlayer', 'Errand stopped')), rod_away])
case('Fishing', 'the real Esc key in the middle of it', **SEA, Ticks=30000, Want='(O)131*50', Act='shot@380:items-fishing;key@420:Escape', checks=[('it stops', ended('ByPlayer', 'Errand stopped')), ('and does not cast again', lambda r: None if not r['errandFishing'] and r['ticks'] < 700 else r['ticks'])])
case('Fishing', 'being hurt with the line out', **SEA, Ticks=30000, Want='(O)131*50', Act='hurt@fishing', checks=[('it stops', ended('Interrupted', 'you were hurt')), rod_away])
case('Fishing', "the player's movement keys", **SEA, Ticks=30000, Want='(O)131*2', Act='steer@200:120', checks=[('afterwards it carries on and gets it', done), ('2', at_least('(O)131', 2)), rod_away])
case('Fishing', 'the way-home key with the line out', **SEA, Ticks=30000, Want='(O)131*50', Act='key@fishing:F3', checks=[('it stops for that', ended('ByPlayer', "it's time to go home"))])
case('Fishing', 'a quest for fish, and then to who wants it', **SEA, Ticks=40000, Set=['fish Willy (O)131*2', 'npc Willy Beach<Town+4,6', 'chest Farm+5,4 (O)131*9'], Want='quest', checks=[('it is done', done), ('the chest does not count', lambda r: None if not any('chest' in s for s in r['sources']) else r['sources']), ('beside Willy', beside_person), rod_away])
case('Fishing', 'the chest before the water', From='Farm', Pack=RODS, Set=['chest Farm+5,4 (O)131*3'], Want='(O)131*3', checks=[('it is done', done), ('out of the chest', used('Chest Farm 3'))])

# --- The mines
MOUNT = dict(From='Mountain<Town', Pack='(T)Axe,(T)Hoe,(T)SteelPickaxe,(W)47,(W)4', PackSlots=36)
FOOD = 'give (O)196*20'
case('Mines', 'copper, from the top down', **MOUNT, Ticks=60000, Set=[FOOD, 'elevator 0'], Want='(O)378*10', checks=[('it is done', done), ('10 or more', at_least('(O)378', 10)), ('and the farmer is out again', ends_in('Mine')), ('listed with the floors', first_listed('floors 2 to 39: copper nodes'))])
case('Mines', 'iron, by the elevator', **MOUNT, Ticks=60000, Set=[FOOD, 'elevator 60'], Want='(O)380*10', checks=[('it is done', done), ('10 or more', at_least('(O)380', 10)), ('out again', ends_in('Mine')), ('it took the elevator', lambda r: None if 'MineElevatorMenu' in r['menus'] else r['menus'])])
case('Mines', 'gold', **MOUNT, Ticks=90000, Set=[FOOD, 'elevator 100'], Want='(O)384*8', checks=[('it is done', done), ('8 or more', at_least('(O)384', 8)), ('out again', ends_in('Mine'))])
case('Mines', 'stone', **MOUNT, Ticks=60000, Set=[FOOD, 'elevator 0'], Want='(O)390*60', checks=[('it is done', done), ('60 or more', at_least('(O)390', 60))])
case('Mines', 'coal', **MOUNT, Ticks=90000, Set=[FOOD, 'elevator 60'], Want='(O)382*6', checks=[('it is done', done), ('6 or more', at_least('(O)382', 6))])
case('Mines', 'slime, off the slimes', **MOUNT, Ticks=60000, Set=[FOOD, 'elevator 0'], Want='(O)766*8', checks=[('it is done', done), ('8 or more', at_least('(O)766', 8))])
case('Mines', 'bat wings', **MOUNT, Ticks=90000, Set=[FOOD, 'elevator 60'], Want='(O)767*3', checks=[('it is done', done), ('3 or more', at_least('(O)767', 3))])
case('Mines', 'void essence', **MOUNT, Ticks=90000, Set=[FOOD, 'elevator 100'], Want='(O)769*3', checks=[('it is done', done), ('3 or more', at_least('(O)769', 3))])
case('Mines', 'quartz off the ground', **MOUNT, Ticks=60000, Set=[FOOD, 'elevator 0'], Want='(O)80*3', checks=[('it is done', done), ('3 or more', at_least('(O)80', 3))])
case('Mines', 'an amethyst', **MOUNT, Ticks=90000, Set=[FOOD, 'elevator 0'], Want='(O)66*1', checks=[('it is done', done), ('1 or more', at_least('(O)66', 1))])
case('Mines', 'geodes', **MOUNT, Ticks=90000, Set=[FOOD, 'elevator 0'], Want='(O)535*2', checks=[('it is done', done), ('2 or more', at_least('(O)535', 2))])
case('Mines', 'diamonds, too far down', **MOUNT, Set=['elevator 42'], Want='(O)72*8', checks=[('it says so', refused('the elevator only goes to floor 40 so far'))])
case('Mines', 'no pickaxe', From='Mountain<Town', Pack='(T)Axe,(W)47,(W)4', Want='(O)80*8', checks=[('it says so', refused('you need a pickaxe'))])
case('Mines', 'copper, with no weapon', From='Mountain<Town', Pack='(T)Pickaxe', Ticks=30000, Set=['elevator 0', FOOD], Want='(O)378*3', checks=[('the line says so', first_listed('you have no weapon')), ('it gets it, or comes out alive and says why', lambda r: None if r['how'] in ('Done', 'Short') and r['note'] is None and r['health'] > 0 else f"{r['how']}: {r['ended']} {r['note']}")])
case('Mines', 'monsters, with no weapon', From='Mountain<Town', Pack='(T)Pickaxe', Want='(O)766*8', checks=[('it says so', refused('you need a weapon'))])
case('Mines', 'at one in the morning', **MOUNT, StartTime=2500, Want='(O)80*8', checks=[('it says so', refused('too late in the day for the mines'))])
case('Mines', 'worn out down there', **MOUNT, Ticks=60000, Set=['elevator 0', 'energy 40'], Want='(O)378*400', checks=[('it comes out and says why', ended('Short', 'energy')), ('out again', ends_in('Mine'))])
case('Mines', 'the backpack fills up', **MOUNT, Ticks=90000, Set=['elevator 0', 'full 1', 'give (O)378*985'], Want='(O)378*2000', checks=[('it comes out and says why', ended('Short', 'no room in the backpack')), ('out again', ends_in('Mine'))])
case('Mines', 'from a floor that has it', From='mine:45', Pack=MOUNT['Pack'], Ticks=60000, Set=[FOOD, 'elevator 60'], Want='(O)380*6', checks=[('it is done', done), ('6 or more', at_least('(O)380', 6)), ('it walked nowhere, and stays where the player was', lambda r: None if r['walks'] == 0 and r['endPlace'].startswith('UndergroundMine') else f"{r['walks']} walks, {r['endPlace']}")])
case('Mines', 'from another floor: out, and down again', From='mine:85', Pack=MOUNT['Pack'], Ticks=60000, Set=[FOOD, 'elevator 100'], Want='(O)380*6', checks=[('it is done', done), ('6 or more', at_least('(O)380', 6))])
case('Mines', 'from down there to a chest on the farm', From='mine:12', Pack=MOUNT['Pack'], Ticks=30000, Set=[FOOD, 'elevator 60', 'chest Farm+5,4 (O)24*5'], Want='(O)24*5', checks=[('it is done', done), ('5', has('(O)24', 5)), ('on the farm', ends_in('Farm'))])
case('Mines', "Clint's ore, and then to Clint", **MOUNT, Ticks=60000, Set=[FOOD, 'elevator 0', 'collect Clint (O)378*8', 'npc Clint Town<BusStop+6,3'], Want='quest', checks=[('it is done', done), ('8 or more', at_least('(O)378', 8)), ('beside Clint', beside_person)])
case('Mines', 'Esc down there', **MOUNT, Ticks=60000, Set=['elevator 0'], Want='(O)378*400', Act='esc@mine', checks=[('it stops', ended('ByPlayer', 'Errand stopped')), ('where it was', lambda r: None if r['endPlace'].startswith('UndergroundMine') else r['endPlace'])])
case('Mines', 'the real Esc key in the middle of it', **MOUNT, Ticks=60000, Set=['elevator 0'], Want='(O)378*400', Act='shot@1400:items-mine;key@1500:Escape', checks=[('it stops', ended('ByPlayer', 'Errand stopped', by=1700)), ('where it was', lambda r: None if r['endPlace'].startswith('UndergroundMine') else r['endPlace'])])
case('Mines', 'F5 down there', **MOUNT, Ticks=60000, Set=['elevator 0'], Want='(O)378*400', Act='key@mine:F5', checks=[('it stops, and starts nothing', ended('ByPlayer', 'Errand stopped'))])
case('Mines', 'the way-home key down there', **MOUNT, Ticks=60000, Set=['elevator 0'], Want='(O)378*400', Act='key@mine:F3', checks=[('it stops for that', ended('ByPlayer', "it's time to go home"))])
case('Mines', 'with a controller', **MOUNT, Pad=True, Ticks=60000, Set=[FOOD, 'elevator 60'], Want='(O)380*5', checks=[('it is done', done), ('5 or more', at_least('(O)380', 5))])
case('Mines', "the farm's far side: in by the road, not over the rubble by the backwoods", From='mine:12', Pack=MOUNT['Pack'], Ticks=30000, Set=['chest Farm+5,4 (O)259*5'], Want='(O)259*5', checks=[('it is done', done), ('on the farm', ends_in('Farm'))])

# --- Stopping
FAR = dict(From='Farm', Set=['chest Town<BusStop+3,2 (O)24*5'], Want='(O)24*5')
for what, act, how, text in [('Esc', 'esc', 'ByPlayer', 'Errand stopped'), ('a menu opening', 'menu', 'Interrupted', 'Errand stopped: a menu opened'),
                             ('a cutscene starting', 'event', 'Interrupted', 'Errand stopped: something is happening'), ('being hurt', 'hurt', 'Interrupted', 'Errand stopped: you were hurt')]:
    case('Stopping', f'{what} stops it on the way', Act=f'{act}@100', **FAR, checks=[('it stops at once, and says why', ended(how, text, by=106))])
for key, what in [('F5', 'the mine descent key'), ('F10', 'the farm chores key')]:
    case('Stopping', f'{what} stops it, and starts nothing', Act=f'key@100:{key}', **FAR, checks=[('it stops', ended('ByPlayer', 'Errand stopped', by=160))])
case('Stopping', 'the way-home key takes over', Act='key@100:F3', **FAR, checks=[('it stops for that', ended('ByPlayer', "it's time to go home", by=160))])
case('Stopping', 'the chest closed by the player', **FARM, Set=['chest Farm+5,4 (O)24*200'], Want='(O)24*150', Act='close@chest', checks=[('it stops', ended('ByPlayer', 'Errand stopped')), ('it had not taken all', lambda r: None if r['pack'].get('(O)24', 0) < 150 else r['pack'])])
case('Stopping', "the player's movement keys take over", Act='steer@100:120', **FAR, checks=[('afterwards it carries on and gets it', done), ('5', has('(O)24', 5))])

# --- The tab itself (pictures of it are in lab/shots)
MENU = dict(From='Farm', Want='menu', Set=['deliver Jodi (O)190*1', 'npc Jodi Town<BusStop+6,3', 'collect Clint (O)378*20', 'quest 100', 'order Willy', 'bundles', 'chest Farm+5,4 (O)190*4 (O)16*2', 'lie Forest<Farm+3,4 (O)18', 'money 500', 'npc Pierre SeedShop:4,17'])
case('The tab', 'what bundles need', **MENU, Act='shot:items-0;note;scroll:6;shot:items-1;scroll:30;shot:items-2;leave', checks=[])
case('The tab', 'looking something up', **MENU, Act='type:cauli;wait;wait;shot:items-3;note;open:Cauliflower;wait;shot:items-4;note;leave;wait;shot:items-5;note;leave', checks=[])

# --- The real thing
case('The real thing', 'typed, clicked and fetched', **FARM, ClickGo=True, Type='parsnip', Config={'ItemsKey': 'F4'}, Set=['chest Farm+5,4 (O)24*8'], Want='(O)24*1', checks=[('it is done', done), ('1', has('(O)24', 1))])
case('The real thing', 'a bundle, clicked', **FARM, ClickGo=True, Config={'ItemsKey': 'F4'}, Set=['bundles', 'chest Farm+5,4 (O)16*2'], Want='bundle:Wild Horseradish', checks=[('it is done', done), ('1', has('(O)16', 1)), ('in the Community Center', ends_in('CommunityCenter'))])


# --- On a save that has just been loaded, from the farm: nobody has been to any of those places yet, and the game has them as they were made
LOADED = dict(Loaded=True, From='Farm', Mail=['landslideDone'])
SPRING2 = 'date spring 10 2'
case('Loaded', 'copper, from the farm', **LOADED, Pack=MOUNT['Pack'], PackSlots=36, Ticks=60000, Set=[SPRING2, FOOD, 'elevator 0'], Want='(O)378*3', checks=[('it is done', done), ('3 or more', at_least('(O)378', 3)), ('out again', ends_in('Mine'))])
case('Loaded', 'iron, from the farm', **LOADED, Pack=MOUNT['Pack'], PackSlots=36, Ticks=60000, Set=[SPRING2, FOOD, 'elevator 60'], Want='(O)380*3', checks=[('it is done', done), ('3 or more', at_least('(O)380', 3)), ('out again', ends_in('Mine'))])
case('Loaded', 'largemouth bass in the mountain lake, from the farm', **LOADED, Pack=RODS, Ticks=40000, Set=[SPRING2], Want='(O)136*1', checks=[('it is done', done), ('1', at_least('(O)136', 1)), ('in the mountains', ends_in('Mountain')), rod_away])
case('Loaded', 'sardines in the sea, from the farm', **LOADED, Pack=RODS, Ticks=40000, Set=[SPRING2], Want='(O)131*1', checks=[('it is done', done), ('1', at_least('(O)131', 1)), ('at the beach', ends_in('Beach')), rod_away])
case('Loaded', 'sunfish in the river, from the farm', **LOADED, Pack=RODS, Ticks=40000, Set=[SPRING2, 'dry'], Want='(O)145*1', checks=[('it is done', done), ('1', at_least('(O)145', 1)), rod_away])
case('Loaded', 'sunfish, from bed', Loaded=True, From='FarmHouse', Pack=RODS, Ticks=40000, Set=[SPRING2, 'dry'], Want='(O)145*1', checks=[('it is done', done), ('1', at_least('(O)145', 1)), rod_away])
case('Loaded', 'bream in the evening, from town', Loaded=True, From='Town<BusStop', Pack=RODS, Ticks=40000, StartTime=1830, Set=[SPRING2], Want='(O)132*1', checks=[('it is done', done), ('1', at_least('(O)132', 1)), rod_away])
case('Loaded', 'something across the bridge to the quarry, from the farm', Loaded=True, From='Farm', Mail=['landslideDone', 'ccCraftsRoom'], Ticks=20000, Set=[SPRING2, 'lie Mountain@112,20 (O)797'], Want='(O)797*1', checks=[('it is done', done), ('1', has('(O)797', 1)), ('in the mountains', ends_in('Mountain'))])
case('Loaded', 'something across the bridge that is still down', Loaded=True, From='Farm', Mail=['landslideDone'], Ticks=20000, Set=[SPRING2, 'lie Mountain@112,20 (O)797'], Want='(O)797*1', checks=[('it says so, and stays put', refused(''))])

# The minecarts, where they're quicker.
CARTS = ['mail ccBoilerRoom', 'mail landslideDone', 'mail ccCraftsRoom']
case('Minecarts', 'copper, from the farm', From='Farm', Pack=MOUNT['Pack'], PackSlots=36, Ticks=60000, Set=[FOOD, 'elevator 0', *CARTS], Want='(O)378*3', Pick='The mines', checks=[('it is done', done), ('3 or more', at_least('(O)378', 3)), ('by minecart', went('Farm', 'BusStop', 'Mine')), ('out again', ends_in('Mine'))])
case('Minecarts', 'ore from Clint, from the mines', From='Mine@18,10', Pack=MOUNT['Pack'], PackSlots=36, Set=['npc Clint Blacksmith:3,13', 'money 5000', *CARTS], Want='(O)378*7', Pick='Blacksmith', checks=[('it asks', asked('Buy 7 x Copper Ore')), ('it is done', done), ('7', has('(O)378', 7)), ('by minecart', went('Mine', 'Town', 'Blacksmith'))])
case('Minecarts', 'a trout in the mountain lake, from the farm', From='Farm', Pack=RODS, Ticks=40000, Set=['date summer 10', 'dry', *CARTS], Want='(O)142*1', Pick='Mountains', checks=[('it is done', done), ('1', at_least('(O)142', 1)), ('in the mountains', ends_in('Mountain')), rod_away])

# Whether a way is found at all, for every place fish bite, from where a day starts, for a beginner and for a master: how far
# the farmer can cast decides where they stand, and that has to be on the side of the water the road comes to.
sets_off = ('it finds a way there', lambda r: None if (r['note'] or '').startswith('sets off') else f"{r['note']}: {r['how']} {r['ended']} {r['hud']}")
for start in ('FarmHouse', 'Farm', 'BusStop<Farm', 'Town<BusStop', 'Beach@38,10', 'Forest@60,20', 'Mine@18,10', 'Saloon@14,20', 'Mountain@15,35'):
    for place, day, fish in (('Mountains', 'summer 10', '(O)142'), ('Pelican Town', 'summer 10', '(O)145'), ('Cindersap Forest', 'summer 10', '(O)145'), ('Pelican Beach', 'spring 10', '(O)131')):
        where = re.split('[<@]', start)[0]
        if where not in place:
            for level in (0, 3, 6, 10):
                case('Routes', f"from {where}: {fish} at {place}, fishing level {level}", Loaded=True, RouteOnly=True, From=start, Mail=['landslideDone'], Pack=RODS, Ticks=3000, Set=[f'date {day} 2', 'dry', f'level fishing {level}'], Want=f'{fish}*1', Pick=place, checks=[sets_off])

for start in ('FarmHouse', 'Farm', 'Town<BusStop', 'Mine@18,10'):
    for place, day, fish in (('Mountains', 'summer 10', '(O)142'), ('Cindersap Forest', 'summer 10', '(O)145'), ('Pelican Beach', 'spring 10', '(O)131')):
        where = re.split('[<@]', start)[0]
        case('Built', f"from {where}, with sheds all over the farm: {fish} at {place}", Loaded=True, RouteOnly=True, From=start, Mail=['landslideDone'], Pack=RODS, Ticks=3000, Set=[f'date {day} 2', 'dry', 'sheds 14'], Want=f'{fish}*1', Pick=place, checks=[sets_off])

# --- As a farmhand, in a game somebody else hosts (they have no mods, it's 10am on spring 5, and fish take as long as they do)
FARMHAND = dict(farmhand=True)
case('Farmhand', 'out of a chest on the farm', **FARM, **FARMHAND, Set=['chest Farm+5,4 (O)24*8'], Want='(O)24*3', checks=[('it is done', done), ('3', has('(O)24', 3)), ('5 left', left_in('Farm+5,4', '(O)24', 5))])
case('Farmhand', 'out of a chest in their own cabin', **FARM, **FARMHAND, Set=['chest FarmHouse+0,-3 (O)24*8'], Want='(O)24*8', checks=[('it is done', done), ('8', has('(O)24', 8))])
case('Farmhand', 'seeds from Pierre, who is where his schedule says', **TOWN, **FARMHAND, Set=['money 500'], Want='(O)472*5', checks=[('it asks', asked("Buy 5 x Parsnip Seeds at Pierre's General Store for 100g?")), ('it is done', done), ('5', has('(O)472', 5)), ('100g', spent(100))])
case('Farmhand', 'something to bring to Pierre', **TOWN, **FARMHAND, Set=['give (O)190*1', 'deliver Pierre (O)190*1'], Want='quest', checks=[('it is done', done), ('beside him, or across his counter', lambda r: None if 1 <= r['person'] <= 2 else f"{r['person']} tiles from him"), ('with it in hand', in_hand('(O)190', 1))])
case('Farmhand', 'copper out of the mines', **MOUNT, **FARMHAND, Ticks=60000, Set=[FOOD], Want='(O)378*5', Pick='The mines', checks=[('it is done', done), ('5 or more', at_least('(O)378', 5)), ('and out again', ends_in('Mine'))])
case('Farmhand', 'tired, with something to eat', **SEA, **FARMHAND, Ticks=60000, Set=['energy 24', SALAD], Want='(O)131*2', checks=[('it is done', done), ('2', at_least('(O)131', 2)), ('it has eaten', lambda r: None if r['pack'].get('(O)196', 0) < 5 else r['pack']), rod_away])
case('Farmhand', 'a sardine', **SEA, **FARMHAND, Ticks=60000, Want='(O)131*1', checks=[('it is done', done), ('1', at_least('(O)131', 1)), rod_away])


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
            sc = dict(Name=label(c), Kind='item', Ticks=9000, StartTime=1000, Pack='(T)Axe,(T)Hoe,(T)Pickaxe,(T)WateringCan,(W)47', Verbose=name.startswith('v'))
            sc.update(c['options'])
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
                if r.get('kind') == 'item':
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
        print(f"  {c['name']}  ({r['ticks'] / 60:.0f}s of game time, {r['walked']:.0f} tiles walked, {', '.join(r['used']) or 'nothing used'})")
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
        if wrongs or os.environ.get('ITEM_VERBOSE'):
            print(f"          {r['how']}: {r['ended']!r}  hud: {r['hud']!r}  note: {r['note']}\n          from {r['from']} to {r['end']}; sources {r['sources']}; hint {r['hint']!r}\n          used {r['used']}, pack {r['pack']}, menus {r['menus']}, notes {r['notes']}")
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
