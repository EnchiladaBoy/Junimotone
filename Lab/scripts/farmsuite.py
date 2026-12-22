#!/usr/bin/env python3
"""The in-game farming suite: every farm chore, run in the real game, and checked against the ground itself.

    farmsuite.py plan  [--speed N] [--only text] [--part i/n] [--join] <name>   write the lab plan, print its path
                                                          (--join: for a farmhand's game, with a plan for the host's)
    farmsuite.py check [--only text] [--part i/n] <name>               read the lab's results; pass or fail per check; exit 1 if any fail
    farmsuite.py list                                     the cases and what each one checks

farm-suite.sh runs the lot. Each case builds a patch of ground from a little map (the letters are listed in
Lab/Farming.cs), hands over tools and seeds, marks fields, and presses the farming key. The checks read what
the lab wrote down afterwards: the ground as it is, the backpack, and how often each tool was really used.
They don't take the mod's word for anything except what it said to the player.
"""
import json, os, sys

S = os.environ.get('JUNIMOTONE_LAB', os.path.expanduser('~/junimotone-lab'))
PARSNIP, BEAN, MELON, CAULI, FERT, SNACK = '(O)472', '(O)473', '(O)479', '(O)474', '(O)368', '(O)403'
ID = dict(parsnip=PARSNIP, bean=BEAN, melon=MELON, cauli=CAULI, fert=FERT, tree_fert='(O)805', can='(T)WateringCan', hoe='(T)Hoe', axe='(T)Axe',
          copper_axe='(T)CopperAxe', pickaxe='(T)Pickaxe', scythe='(W)47')
DEBRIS = 'xstgpYyMLB'      # weeds, stone, twig, grass, sapling, tree, tree stump, large stump, log, boulder
KEPT = 'CfPKAUZ'           # chest, fence, path, sprinkler, scarecrow, fruit tree, tapped tree

CASES = []
PART = (0, 1)      # --part 2/4: the second of every four cases
PAD = False        # --pad: as someone on a controller (without the cases that are about a mouse)


def case(group, name, plot, checks, fields=(), **options):
    CASES.append(dict(group=group, name=name, plot=list(plot), fields=list(fields), checks=checks, options=options))


# ---------------------------------------------------------------- reading a result
def cells(grid, letters):
    return {(x, y) for y, row in enumerate(grid) for x, c in enumerate(row) if c in letters}


def rect(field):
    x, y, w, h = (int(n) for n in field.split(','))
    return {(i, j) for i in range(x, x + w) for j in range(y, y + h)}


def changed(r):
    return {(x, y) for y, (a, b) in enumerate(zip(r['before'], r['after'])) for x, (c, d) in enumerate(zip(a, b)) if c != d}


def tilled(r):
    """Tiles that were bare or had debris on them and are soil now."""
    return (cells(r['after'], 'ecRDT')) - cells(r['before'], 'ecRDTO')


def planted(r):
    return cells(r['after'], 'cT') - cells(r['before'], 'cT')


def dry(r):
    return cells(r['wet'], '0')


def note(r, text):
    return any(text in n for n in r['notes'])


def show(tiles):
    return ' '.join(f'{x},{y}' for x, y in sorted(tiles, key=lambda t: (t[1], t[0]))[:12]) + (' ...' if len(tiles) > 12 else '')


# ---------------------------------------------------------------- checks (each returns None, or what's wrong)
def done(r):
    if r['note'] is not None:
        return f"the lab had to end it ({r['note']})"
    if not r['ended'].startswith('Farming done'):
        return f"it said: {r['ended']}"


def stopped(text):
    def check(r):
        if r['note'] is not None:
            return f"the lab had to end it ({r['note']})"
        if not r['ended'].startswith(text):
            return f"it said: {r['ended']}"
    return check


def unchanged(r):
    if r['before'] != r['after']:
        return f"changed: {show(changed(r))}"


def unchanged_outside(*fields):
    def check(r):
        inside = set().union(*(rect(f) for f in fields)) if fields else set()
        out = changed(r) - inside
        if out:
            return f"changed outside the fields: {show(out)}"
    return check


def unchanged_in(*fields):
    def check(r):
        hit = changed(r) & set().union(*(rect(f) for f in fields))
        if hit:
            return f"changed: {show(hit)}"
    return check


def none_left(letters, *fields):
    def check(r):
        left = cells(r['after'], letters)
        if fields:
            left &= set().union(*(rect(f) for f in fields))
        if left:
            return f"still there: {show(left)}"
    return check


def still_there(letters):
    def check(r):
        gone = cells(r['before'], letters) - cells(r['after'], letters)
        if gone:
            return f"gone or changed: {show(gone)}"
        moved = {t for t in cells(r['before'], letters) if r['before'][t[1]][t[0]] != r['after'][t[1]][t[0]]}
        if moved:
            return f"changed: {show(moved)}"
    return check


def count_is(what, fn, want):
    def check(r):
        got = fn(r)
        if callable(want):
            if not want(got):
                return f"{what}: {got}"
        elif got != want:
            return f"{what}: {got}, expected {want}"
    return check


def tilled_is(tiles):
    def check(r):
        got = tilled(r)
        if got != set(tiles):
            return f"dug {show(got)}; expected {show(set(tiles))}"
    return check


def tilled_count(n):
    return count_is('tiles dug', lambda r: len(tilled(r)), n)


def planted_count(n):
    return count_is('tiles planted', lambda r: len(planted(r)), n)


def all_wet(r):
    if dry(r):
        return f"dry: {show(dry(r))}"


def all_planted(*fields):
    def check(r):
        empty = set().union(*(rect(f) for f in fields)) - cells(r['after'], 'cT')
        if empty:
            return f"not planted: {show(empty)}"
    return check


def pack(item, want):
    return count_is(f'{item} in the backpack changed by', lambda r: r['pack'].get(item, 0), want)


def pack_same(r):
    if r['pack']:
        return f"the backpack changed: {r['pack']}"


def said(text):
    def check(r):
        if not note(r, text):
            return f"it didn't say '{text}'; it said: {r['notes']}"
    return check


def no_tool_use(*kinds):
    def check(r):
        used = {k: r[k] for k in kinds if r[k]}
        if used:
            return f"used: {used}"
    return check


def nothing_dropped(r):
    if r['onTheGround']:
        return f"{r['onTheGround']} things lying on the ground"


def toolbar_back(r):
    if not r['rowsRestored']:
        return "the toolbar wasn't turned back to the row it started on"


def no_waste(r):
    if r['wasted']:
        return f"{r['wasted']} waterings on a tile that didn't need one"


def marks_read_back(r):
    want = sorted(r['_fields'])
    if sorted(r['marksRead']) != want:
        return f"read back {r['marksRead']}, marked {want}"
    if not r['marksSaved'].startswith(r['place'] + '='):
        return f"saved as: {r['marksSaved']!r}"


def trellis_reachable(r):
    """Every trellis crop (which can't be walked through) has open ground next to it that can be walked to from outside the plot."""
    after = r['after']
    h, w = len(after), len(after[0])
    blocked = cells(after, 'T' + DEBRIS + KEPT + 'O?')
    seen, todo = set(), [(-1, -1)]
    while todo:
        x, y = todo.pop()
        if (x, y) in seen or (x, y) in blocked or not (-1 <= x <= w and -1 <= y <= h):
            continue
        seen.add((x, y))
        todo += [(x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1)]
    shut = {(x, y) for (x, y) in cells(after, 'T') if not any((x + dx, y + dy) in seen for dx in (-1, 0, 1) for dy in (-1, 0, 1))}
    if shut:
        return f"can't be got to: {show(shut)}"


def kinds_together(r):
    """Along each row, each kind of seed is in one run of tiles (not mixed in with another)."""
    for y in range(len(r['after'])):
        row = [r['crops'].get(f'{x},{y}') for x in range(len(r['after'][0]))]
        row = [k for k in row if k]
        runs = [k for i, k in enumerate(row) if i == 0 or row[i - 1] != k]
        if len(runs) != len(set(runs)):
            return f"row {y}: {row}"


def one_trip_beats_tile_by_tile(r):
    """Walking, against the plain way: one pass per job, standing at every tile in turn, back and forth along the rows."""
    def serpentine(tiles):
        if not tiles:
            return 0
        order = []
        for y in sorted({t[1] for t in tiles}):
            xs = sorted(t[0] for t in tiles if t[1] == y)
            order += [(x, y) for x in (xs if len(order) % 2 == 0 or not order or order[-1][0] <= xs[0] else reversed(xs))]
        at, total = (-1, -1), 0
        for t in order:
            total += max(abs(t[0] - at[0]), abs(t[1] - at[1]))
            at = t
        return total
    before, after = r['before'], r['after']
    jobs = [cells(before, 'RD'), cells(before, DEBRIS), tilled(r), planted(r), cells(after, 'cTRO') - cells(before, 'cTRO') | (cells(before, 'cTO') & cells(r['wet'], '1'))]
    plain = sum(serpentine(j) for j in jobs)
    r['_plain'] = plain
    if r['walked'] >= plain:
        return f"walked {r['walked']} tiles; tile by tile would be {plain}"


def marks_are(*fields):
    """The fields as the mod had them when marking ended (read back from the save data)."""
    def check(r):
        if sorted(r['marksRead']) != sorted(fields):
            return f"fields: {r['marksRead']}, expected {sorted(fields)}"
    return check


def marks_after(*fields):
    """The fields as the mod has them when everything is over."""
    def check(r):
        if sorted(r['marksAfter']) != sorted(fields):
            return f"fields afterwards: {r['marksAfter']}, expected {sorted(fields)}"
    return check


def started_itself(r):
    """Marking started the work (a button on the bar, the key, an area to clear): the lab didn't have to."""
    if not r['startedByMouse']:
        return f"marking didn't start it; the steps: {r['mouse'] or r['bar']}"


def not_started(r):
    if r['startedByMouse'] or r['ticks'] > 5:
        return f"it started working ({r['ticks']} ticks): {r['ended']}"


def marking_over(r):
    if r['stillMarking']:
        return 'marking mode was still on'


def marking_on(r):
    if not r['stillMarking']:
        return 'marking mode had ended'


def bar_had(*seen):
    """What the lab wrote down about the bar's buttons, in order."""
    def check(r):
        if r['bar'] != list(seen):
            return f"the bar: {r['bar']}"
    return check


def asked_times(n):
    """How often the question about the chests came up (the lab writes it down again after each tick it clicks)."""
    return count_is('the question came up', lambda r: r['questions'], n)


def suggested(**rows):
    """What the question had ticked when it came up, and how many of each it would take: every line that would take something, and no other."""
    def check(r):
        if not r['asked']:
            return 'it never asked'
        got = {k: v['take'] for k, v in r['asked'][0].items() if v['take']}
        want = {ID[k]: n for k, n in rows.items()}
        if got != want:
            return f"suggested {got}, expected {want}"
    return check


def offered(name, **want):
    """A line on the question, as it was when it came up."""
    def check(r):
        line = r['asked'][0].get(ID[name]) if r['asked'] else None
        if line is None:
            return f"no line for {name}: {r['asked']}"
        wrong = {k: line[k] for k in want if line[k] != want[k]}
        if wrong:
            return f"{name}: {wrong}, expected {want}"
    return check


def chest_has(at, **items):
    """What a chest has in it afterwards, all of it."""
    def check(r):
        want = {ID[k]: n for k, n in items.items() if n}
        if r['chests'].get(at) != want:
            return f"the chest at {at} has {r['chests'].get(at)}, expected {want}"
    return check


def opened(n):
    return count_is('chests opened', lambda r: r['chestsOpened'], n)


def has_tool(name):
    return pack(ID[name], 1)


# ---------------------------------------------------------------- the cases
BASIC = 'can,hoe,scythe,pickaxe,axe'

# --- Fields: clearing and digging only ever happen inside a marked field
WILD = ['xs.tg..x.s',
        '.x.s.x.t.g',
        't.g.x.s.x.',
        '..........']
case('Fields', 'only inside the field', WILD, fields=['0,0,5,3'], Give=f'{PARSNIP}*15', checks=[
    ('it finishes', done),
    ('nothing outside the field is touched (debris and bare ground right beside it)', unchanged_outside('0,0,5,3')),
    ('the debris inside the field is gone', none_left(DEBRIS, '0,0,5,3')),
    ('the whole field is planted', all_planted('0,0,5,3')),
    ('15 seeds used', pack(PARSNIP, -15)),
    ('the marks read back from the save data as they were made', marks_read_back),
])
case('Fields', 'no field marked', WILD, Give=f'{PARSNIP}*15', checks=[
    ('it finishes', done),
    ('nothing is cleared or dug anywhere', unchanged),
    ('the hoe, axe and pickaxe are never used', no_tool_use('hoeUses', 'axeUses', 'pickUses')),
    ('no seed is used', pack_same),
    ('it says marking a field is how to get new ground', said('mark a field')),
])
case('Fields', 'two fields', WILD, fields=['0,0,3,2', '6,1,4,2'], Give=f'{PARSNIP}*40', checks=[
    ('it finishes', done),
    ('nothing outside the two fields is touched', unchanged_outside('0,0,3,2', '6,1,4,2')),
    ('both fields are planted', all_planted('0,0,3,2', '6,1,4,2')),
    ('14 seeds used, 26 kept', pack(PARSNIP, -14)),
    ('it says seeds are left over', said('seeds left over')),
    ('both marks read back from the save data', marks_read_back),
])

case('Fields', 'marked the way the player marks them', WILD, Give=f'{PARSNIP}*40',
     Mark=['drag:4,2,0,0', 'drag:6,1,9,2', 'drag:1,1,2,1', 'drag:7,3,9,3', 'remove:8,3'], checks=[
    ('marking mode starts', lambda r: None if r['markingBegan'] else 'it did not start'),
    ('a drag from the bottom right to the top left is the same field; one inside a field adds nothing; the action button removes one',
     lambda r: None if sorted(r['marksRead']) == ['0,0,5,3', '6,1,4,2'] else f"fields: {r['marksRead']}"),
    ('it finishes', done),
    ('nothing outside the two fields is touched', unchanged_outside('0,0,5,3', '6,1,4,2')),
    ('both fields are planted', all_planted('0,0,5,3', '6,1,4,2')),
])

# --- Clear: everything in a field that the tools can break; all of a field or none of it
case('Clear', 'weeds, stones, twigs, grass, saplings', ['xstgp', 'gxstp', '.....'], fields=['0,0,5,3'], checks=[
    ('it finishes', done),
    ('all of it is gone', none_left(DEBRIS)),
    ('the fibre, stone and wood it made are picked up', nothing_dropped),
    ('with no seeds, nothing is dug', tilled_count(0)),
    ('the hoe is never used', no_tool_use('hoeUses')),
])
case('Clear', 'trees, a large stump, a log and a boulder (steel tools)', ['Y..M..L..B..Y', '.............', '.............'], fields=['0,0,13,3'],
     Tools='can,hoe,scythe,pickaxe2,axe2', Ticks=20000, Margin=7, checks=[
    ('it finishes', done),
    ('all of it is gone, the trees\' stumps too', none_left(DEBRIS)),
    ('the wood and stone are picked up', nothing_dropped),
])
case('Clear', 'things the player placed are never touched', ['xCxfx', 'xPxKx', 'xAxUx', 'x.Z.x'], fields=['0,0,5,4'], checks=[
    ('it finishes', done),
    ('the chest, fence, path, sprinkler, scarecrow, fruit tree and tapped tree are as they were', still_there(KEPT)),
    ('the weeds around them are gone', none_left('x')),
    ('it says what it left alone', said('left alone in the fields')),
])
case('Clear', 'a boulder and a plain pickaxe: that field is not started', ['xsx.B.....xsx', 'x.x.......x.x'], fields=['0,0,6,2', '9,0,4,2'], Give=f'{PARSNIP}*8', checks=[
    ('it finishes', done),
    ('the field with the boulder is exactly as it was: not one weed cut', unchanged_in('0,0,6,2')),
    ('the other field is cleared and planted', all_planted('9,0,4,2')),
    ('it says the boulder needs a steel pickaxe', said('boulder in it, and it needs a steel pickaxe')),
])
case('Clear', 'stones and no pickaxe: the field is not started', ['xsx', 'x.x'], fields=['0,0,3,2'], Tools='can,hoe,scythe,axe', Give=f'{PARSNIP}*6', checks=[
    ('it finishes', done),
    ('nothing in the field is touched', unchanged),
    ('no seed is used', pack_same),
    ('it says there is no pickaxe', said("stone in it, and there's no pickaxe")),
])
case('Clear', 'a large stump and a plain axe: the field is not started', ['x.M..x', 'x....x'], fields=['0,0,6,2'], checks=[
    ('it finishes', done),
    ('nothing in the field is touched', unchanged),
    ('it says the stump needs a copper axe', said('stump in it, and it needs a copper axe')),
])
case('Clear', 'a large stump and a copper axe', ['x.M..x', 'x....x'], fields=['0,0,6,2'], Tools='can,hoe,scythe,pickaxe,axe1', Ticks=12000, checks=[
    ('it finishes', done),
    ('the stump and the weeds are gone', none_left(DEBRIS)),
])

# --- Till: only as many tiles as the leftover seeds need
case('Till', 'as many tiles as seeds', ['......'] * 4, fields=['0,0,6,4'], Give=f'{PARSNIP}*7', checks=[
    ('it finishes', done),
    ('7 tiles dug: the row nearest the farmer, then the first of the next', tilled_is([(x, 0) for x in range(6)] + [(0, 1)])),
    ('7 hoe swings: one a tile, none wasted', count_is('hoe swings', lambda r: r['hoeUses'], 7)),
    ('all 7 planted and watered', planted_count(7)),
    ('watered', all_wet),
    ('7 seeds used', pack(PARSNIP, -7)),
])
case('Till', 'where the sprinkler reaches first', ['.......', '.......', '...K...', '.......', '.......'], fields=['0,0,7,5'], Give=f'{PARSNIP}*4', checks=[
    ('it finishes', done),
    ('the four tiles the sprinkler waters are the ones dug', tilled_is([(3, 1), (2, 2), (4, 2), (3, 3)])),
    ('the sprinkler is untouched', still_there('K')),
])
case('Till', 'grows the soil that is there', ['......', '......', '..ww..', '......', '......'], fields=['0,0,6,5'], Give=f'{PARSNIP}*5', checks=[
    ('it finishes', done),
    ('5 tiles dug', tilled_count(5)),
    ('every one touches the old soil, the row above it first',
     lambda r: None if {(1, 1), (2, 1), (3, 1), (4, 1)} <= tilled(r) and all(1 <= x <= 4 and 1 <= y <= 3 for x, y in tilled(r)) else f"dug {show(tilled(r))}"),
])
case('Till', 'empty soil is filled before any is dug', ['eeee..', '......'], fields=['0,0,6,2'], Give=f'{PARSNIP}*6', checks=[
    ('it finishes', done),
    ('only 2 tiles dug for 6 seeds, with 4 tiles of soil empty', tilled_count(2)),
    ('all 6 planted', planted_count(6)),
])
case('Till', 'ground that cannot be dug (the town square)', ['...', '...'], fields=['0,0,3,2'], Give=f'{PARSNIP}*6', Undiggable=True, Place='Town', checks=[
    ('it finishes', done),
    ('nothing changes', unchanged),
    ('the hoe is never used', no_tool_use('hoeUses')),
    ('it says the seeds are left over', said('seeds left over')),
])
case('Till', 'around what the player placed', ['.C.f.', '.P.K.', '.A.U.'], fields=['0,0,5,3'], Give=f'{PARSNIP}*15', checks=[
    ('it finishes', done),
    ('the nine free tiles are dug and planted', all_planted('0,0,1,3', '2,0,1,3', '4,0,1,3')),
    ('what was placed is as it was', still_there(KEPT)),
    ('9 seeds used', pack(PARSNIP, -9)),
])
case('Till', 'digging switched off', ['....', '....'], fields=['0,0,4,2'], Give=f'{PARSNIP}*4', Config={'Farming.Till': 'false'}, checks=[
    ('it finishes', done),
    ('nothing changes', unchanged),
    ('the hoe is never used', no_tool_use('hoeUses')),
])

# --- Plant
case('Plant', 'fills empty soil, never more than the seeds held', ['eeee', 'eeee'], Give=f'{PARSNIP}*5', checks=[
    ('it finishes', done),
    ('5 planted, 3 left empty', planted_count(5)),
    ('5 seeds used', pack(PARSNIP, -5)),
    ('with no field marked, nothing is dug', no_tool_use('hoeUses')),
    ('what was planted is watered', lambda r: None if not (planted(r) & dry(r)) else f"dry: {show(planted(r) & dry(r))}"),
])
case('Plant', 'fertilizer goes down first', ['eeeeee'], Give=f'{PARSNIP}*6,{FERT}*6', checks=[
    ('it finishes', done),
    ('all 6 planted', planted_count(6)),
    ('all 6 fertilized', count_is('tiles with fertilizer', lambda r: r['fertilized'], 6)),
    ('6 seeds and 6 fertilizer used', lambda r: None if r['pack'] == {PARSNIP: -6, FERT: -6} else f"backpack: {r['pack']}"),
])
case('Plant', 'seeds out of season are left alone', ['eeee'], Give=f'{MELON}*4', checks=[
    ('it finishes', done),
    ('nothing planted', planted_count(0)),
    ('the seeds are still in the backpack', pack_same),
])
case('Plant', 'trellis crops stay reachable', ['eeeee'] * 5, Give=f'{BEAN}*25', checks=[
    ('it finishes', done),
    ('every other row is planted, the rows between left to walk in',
     lambda r: None if cells(r['after'], 'T') == {(x, y) for x in range(5) for y in (0, 2, 4)} else f"planted {show(cells(r['after'], 'T'))}"),
    ('every trellis crop can be walked up to', trellis_reachable),
    ('all of them are watered', lambda r: None if not (cells(r['after'], 'T') & dry(r)) else f"dry: {show(cells(r['after'], 'T') & dry(r))}"),
])
case('Plant', 'kinds of seed kept together', ['eeeeeeee', 'eeeeeeee'], Give=f'{PARSNIP}*6,{CAULI}*6', checks=[
    ('it finishes', done),
    ('12 planted', planted_count(12)),
    ('each kind is in one run along a row, not mixed', kinds_together),
])
case('Plant', 'planting switched off', ['eeee'], Give=f'{PARSNIP}*4', Config={'Farming.Plant': 'false'}, checks=[
    ('it finishes', done),
    ('nothing planted', planted_count(0)),
    ('the seeds are still in the backpack', pack_same),
])

# --- Water
THIRSTY = ['uuuuuu', 'uuwwuu', 'uuuuuu', '......', 'uu..uu']
case('Water', 'every crop, none twice', THIRSTY, checks=[
    ('it finishes', done),
    ('every crop is wet', all_wet),
    ('20 waterings for 20 dry crops', count_is('waterings', lambda r: r['waterings'], 20)),
    ('none on a tile that was already wet', no_waste),
    ('the can is 20 down', count_is('water left', lambda r: r['canLeft'], 20)),
])
case('Water', 'fills the can when it runs dry', ['uuuuuu', 'uuuuuu'], CanWater=3, Ticks=20000, checks=[
    ('it finishes', done),
    ('every crop is wet', all_wet),
    ('the can was filled', count_is('refills', lambda r: r['refills'], lambda n: n >= 1)),
    ('12 waterings, none wasted', lambda r: None if r['waterings'] == 12 and not r['wasted'] else f"{r['waterings']} waterings, {r['wasted']} wasted"),
])
case('Water', 'no water in reach', ['uuuu', 'uuuu'], CanWater=3, Fence=True, checks=[
    ('it finishes rather than waiting for water', done),
    ('the 3 waterings in the can are used, and no more', count_is('wet crops', lambda r: len(cells(r['wet'], '1')), 3)),
    ('it says there is no water in reach', said('no water in reach')),
])
case('Water', 'what is already wet is skipped', ['wwwww', 'wwKww', 'wwwww'], checks=[
    ('it finishes', done),
    ('the can is never used', count_is('waterings', lambda r: r['waterings'], 0)),
    ('it says nothing needed doing', lambda r: None if 'nothing needed doing' in r['ended'] else r['ended']),
])
case('Water', 'garden pots', ['OuO', 'u.u', 'OuO'], checks=[
    ('it finishes', done),
    ('every pot and crop is wet', all_wet),
    ('8 waterings, none wasted', lambda r: None if r['waterings'] == 8 and not r['wasted'] else f"{r['waterings']} waterings, {r['wasted']} wasted"),
])
case('Water', 'crops outside any field are still watered', ['uuu....', 'uuu....'], fields=['4,0,3,2'], checks=[
    ('it finishes', done),
    ('the crops outside the field are wet', all_wet),
    ('the field itself, with no seeds to put in it, is left bare', unchanged_in('4,0,3,2')),
])
case('Water', 'watering switched off', ['uuuu'], Config={'Farming.Water': 'false'}, checks=[
    ('it finishes', done),
    ('the can is never used', count_is('waterings', lambda r: r['waterings'], 0)),
])

# --- Harvest
case('Harvest', 'every ripe crop, into the backpack', ['RRRR', 'RRRR'], checks=[
    ('it finishes', done),
    ('all 8 are picked', none_left('R')),
    ('8 parsnips in the backpack', pack('(O)24', 8)),
    ('nothing is left lying on the ground', nothing_dropped),
])
case('Harvest', 'crops that grow back are left standing', ['GGG'], checks=[
    ('it finishes', done),
    ('all 3 are picked', none_left('R')),
    ('the plants are still there', count_is('plants', lambda r: len(cells(r['after'], 'c')), 3)),
    ('blueberries in the backpack', pack('(O)258', lambda n: n >= 9)),
    ('nothing is left lying on the ground', nothing_dropped),
])
case('Harvest', 'crops that need the scythe', ['SSSS', 'SSSS'], checks=[
    ('it finishes', done),
    ('all 8 are cut', none_left('R')),
    ('wheat in the backpack', pack('(O)262', lambda n: n >= 8)),
    ('nothing is left lying on the ground (a scythed crop falls there first)', nothing_dropped),
])
case('Harvest', 'scythe crops with no scythe', ['SSRR'], Tools='can,hoe,pickaxe,axe', checks=[
    ('it finishes', done),
    ('the wheat is left standing', count_is('ripe crops left', lambda r: cells(r['after'], 'R'), {(0, 0), (1, 0)})),
    ('the parsnips are picked', pack('(O)24', 2)),
    ('it says the crops need a scythe', said('they need a scythe')),
])
case('Harvest', 'a full backpack', ['RRRR'], FullPack=True, checks=[
    ('it finishes', done),
    ('the crops are left where they are', unchanged),
    ('nothing is dropped on the ground', nothing_dropped),
    ('it says the backpack is full', said('backpack is full')),
])
case('Harvest', 'flowers left for the bees', ['FFRR'], Config={'Farming.LeaveFlowers': 'true'}, checks=[
    ('it finishes', done),
    ('the tulips are still standing', count_is('ripe crops left', lambda r: cells(r['after'], 'R'), {(0, 0), (1, 0)})),
    ('the parsnips are picked', pack('(O)24', 2)),
])
case('Harvest', 'flowers picked when not asked to leave them', ['FFRR'], checks=[
    ('it finishes', done),
    ('everything is picked', none_left('R')),
])
case('Harvest', 'dead crops are cleared away', ['DDDD'], checks=[
    ('it finishes', done),
    ('the soil is empty', lambda r: None if r['after'] == ['eeee'] else r['after']),
])
case('Harvest', 'picked and planted again in one go', ['RRRRRR'], Give=f'{PARSNIP}*6', checks=[
    ('it finishes', done),
    ('6 parsnips in, 6 seeds out', lambda r: None if r['pack'] == {'(O)24': 6, PARSNIP: -6} else f"backpack: {r['pack']}"),
    ('all 6 tiles have a young crop', lambda r: None if r['after'] == ['cccccc'] else r['after']),
])
case('Harvest', 'harvest switched off', ['RRRR'], Config={'Farming.Harvest': 'false'}, checks=[
    ('it finishes', done),
    ('nothing is picked', unchanged),
])

# --- Everything at once
OVERGROWN = ['xs.tgx.s',
             '.xgs.tx.',
             'tx.Yx.sg',
             'sg.x.tpx',
             'x.tsg.xt']
case('Everything', 'an overgrown field: cleared, dug, planted and watered in one go', OVERGROWN, fields=['0,0,8,5'], Give=f'{PARSNIP}*40,{SNACK}*20', Ticks=30000, checks=[
    ('it finishes', done),
    ('nothing wild is left', none_left(DEBRIS)),
    ('all 40 tiles are planted', all_planted('0,0,8,5')),
    ('all 40 are watered', all_wet),
    ('40 seeds used', pack(PARSNIP, -40)),
    ('one hoe swing a tile', count_is('hoe swings', lambda r: r['hoeUses'], 40)),
    ('no watering wasted', no_waste),
    ('less walking than doing it tile by tile, one job at a time', one_trip_beats_tile_by_tile),
])
case('Everything', 'a ripe field: picked, fertilized, planted again', ['RRRRRR'] * 4, Give=f'{PARSNIP}*24,{FERT}*24', Ticks=20000, checks=[
    ('it finishes', done),
    ('24 parsnips picked', pack('(O)24', 24)),
    ('all 24 tiles have a young crop', lambda r: None if r['after'] == ['cccccc'] * 4 else r['after']),
    ('all 24 fertilized', count_is('tiles with fertilizer', lambda r: r['fertilized'], 24)),
    ('all 24 are wet', all_wet),
    ('less walking than doing it tile by tile, one job at a time', one_trip_beats_tile_by_tile),
])

# --- Safety
BIG = ['uuuuuu'] * 5
case('Safety', 'eats when energy is low', ['uuuuuu', 'uuuuuu'], Energy=32, Give=f'{SNACK}*5', checks=[
    ('it finishes', done),
    ('it ate', pack(SNACK, lambda n: n < 0)),
    ('every crop is wet', all_wet),
])
case('Safety', 'stops when energy is low and there is nothing to eat', BIG, Energy=24, checks=[
    ('it stops, and says why', stopped('Farming stopped: energy is low')),
    ('energy never goes under the limit by more than one swing', count_is('energy at the end', lambda r: r['endEnergy'], lambda e: e >= 12)),
    ('some crops are left dry', count_is('dry crops', lambda r: len(dry(r)), lambda n: n > 0)),
])
case('Safety', 'eating switched off', BIG, Energy=24, Give=f'{SNACK}*5', Config={'Farming.EatFood': 'false'}, checks=[
    ('it stops, and says why', stopped('Farming stopped: energy is low')),
    ('the food is untouched', pack_same),
])
case('Safety', 'stops by the set time', BIG, StartTime=2400, checks=[
    ('it stops, and says why', stopped("Farming stopped: it's getting late")),
    ('nothing is watered', count_is('waterings', lambda r: r['waterings'], 0)),
])
case('Safety', "the player's movement keys take over", BIG, Act='steer@100:200', checks=[
    ('while the keys are held it does not walk', count_is('pixels walked', lambda r: r['steerMoved'], lambda d: d <= 8)),
    ('and uses no tool (but for a swing already begun)', count_is('tool uses', lambda r: r['steerUses'], lambda n: n <= 1)),
    ('afterwards it carries on and finishes', done),
    ('every crop is wet', all_wet),
])
for what, act, text in [('the farming key', 'stop', 'Farming stopped'), ('Esc', 'esc', 'Farming stopped'), ('a menu opening', 'menu', 'Farming stopped: a menu opened'),
                        ('being hurt', 'hurt', 'Farming stopped: you were hurt')]:
    case('Safety', f'{what} stops it', BIG, Act=f'{act}@150', checks=[
        ('it stops, and says why', stopped(text)),
        ('within a tenth of a second', count_is('ticks', lambda r: r['ticks'], lambda t: t <= 156)),
        ('some crops are left dry', count_is('dry crops', lambda r: len(dry(r)), lambda n: n > 0)),
    ])

case('Safety', "one of the game's message boxes is clicked away", BIG, Act='message@150', checks=[
    ('it carries on and finishes (a first geode or a lost book brings one up)', done),
    ('every crop is wet', all_wet),
])
case('Safety', 'a question from the game stops it', BIG, Act='question@150', checks=[
    ('it stops, and says why', stopped('Farming stopped: the game is asking you something')),
    ('some crops are left dry', count_is('dry crops', lambda r: len(dry(r)), lambda n: n > 0)),
])

# --- Layouts
case('Layouts', 'tools, seeds and food on three rows of the backpack', ['xs.t', '.x.s', 't..x'], fields=['0,0,4,3'], Give=f'{PARSNIP}*12,{FERT}*12,{SNACK}*5', Spread=True, Ticks=30000, checks=[
    ('it finishes', done),
    ('the field is cleared and planted', all_planted('0,0,4,3')),
    ('fertilized', count_is('tiles with fertilizer', lambda r: r['fertilized'], 12)),
    ('watered', all_wet),
    ('the toolbar is back on the row it started on', toolbar_back),
])
case('Layouts', 'crops walled off', ['fffff..uu', 'fuuuf..uu', 'fffff....'], checks=[
    ('it finishes', done),
    ('the crops that can be got to are wet', lambda r: None if not (dry(r) - {(1, 1), (2, 1), (3, 1)}) else f"dry: {show(dry(r))}"),
    ('the walled-off ones are left, and the fence with them', lambda r: None if dry(r) == {(1, 1), (2, 1), (3, 1)} and r['before'] == r['after'] else f"dry: {show(dry(r))}"),
    ('it says 3 tiles could not be reached', said("3 tiles couldn't be reached")),
])
case('Layouts', 'two patches apart', ['uu..........uu', 'uu..........uu'], checks=[
    ('it finishes', done),
    ('every crop is wet', all_wet),
    ('8 waterings, none wasted', lambda r: None if r['waterings'] == 8 and not r['wasted'] else f"{r['waterings']} waterings, {r['wasted']} wasted"),
])
case('Layouts', 'the greenhouse', ['uue', 'uue'], Place='Greenhouse', Give=f'{MELON}*2', checks=[
    ('it finishes', done),
    ('it is the greenhouse', lambda r: None if r['place'] == 'Greenhouse' else r['place']),
    ('seeds out of season outdoors are planted here', planted_count(2)),
    ('everything is wet', all_wet),
])

case('Layouts', 'an upgraded hoe and can still work one tile at a time', ['....', '....', 'uuuu'], fields=['0,0,4,2'], Give=f'{PARSNIP}*5',
     Tools='can3,hoe3,scythe,pickaxe,axe', checks=[
    ('it finishes (a gold hoe or can waits to be let go of: it must not stand there charging)', done),
    ('5 tiles dug for 5 seeds, not a row at a swing', tilled_count(5)),
    ('5 hoe swings', count_is('hoe swings', lambda r: r['hoeUses'], 5)),
    ('everything planted is watered, and the crops that were dry', all_wet),
    ('9 waterings: one a tile, none wasted', lambda r: None if r['waterings'] == 9 and not r['wasted'] else f"{r['waterings']} waterings, {r['wasted']} wasted"),
])


# --- Clear an area: once, straight away, and nothing else
cleared = stopped('Clearing done')
PATCH = ['xs.tg..xs',
         '.xuuR.e.t',
         'tg.Yx..g.',
         'sx.......']
case('Clear an area', 'debris goes, crops and soil stay', PATCH, Clear='0,0,6,4', Give=f'{PARSNIP}*10,{SNACK}*5', Margin=7, Ticks=20000, checks=[
    ('it finishes, and calls it clearing', cleared),
    ('the weeds, stones, twigs, grass and the tree in the area are gone', none_left(DEBRIS, '0,0,6,4')),
    ('nothing outside the area is touched, debris right beside it included', unchanged_outside('0,0,6,4')),
    ('the crops in the area are still there, the ripe one unpicked', still_there('cR')),
    ('no crop is watered', count_is('waterings', lambda r: r['waterings'], 0)),
    ('nothing is dug', tilled_count(0)),
    ('nothing is planted, with seeds in the backpack and empty soil beside the area', planted_count(0)),
    ('the hoe is never used', no_tool_use('hoeUses')),
    ('no seed is used', pack(PARSNIP, 0)),
    ('what it broke is picked up', nothing_dropped),
    ('the area is not kept as a field', marks_after()),
])
case('Clear an area', "what the tools can't break is left and listed", ['xsx.B..x', 'x.x....x', 'M..t....', '........'], Clear='0,0,8,4', checks=[
    ('it finishes', cleared),
    ('the weeds, stones and twig are gone', none_left('xst')),
    ('the boulder and the large stump are still there', still_there('BM')),
    ('it says the boulder needs a steel pickaxe', said('1 boulder (needs a steel pickaxe)')),
    ('it says the stump needs a copper axe', said('1 large stump (needs a copper axe)')),
])
case('Clear an area', 'things the player placed are never touched', ['xCxfx', 'xPxKx', 'xAxUx', 'x.Z.x'], Clear='0,0,5,4', checks=[
    ('it finishes', cleared),
    ('the chest, fence, path, sprinkler, scarecrow, fruit tree and tapped tree are as they were', still_there(KEPT)),
    ('the weeds around them are gone', none_left('x')),
    ('it says what it left alone', said('left alone in the area')),
])
case('Clear an area', 'a field marked elsewhere is not farmed', ['xsx...uu', 'x.x...uu'], fields=['3,0,2,2'], Clear='0,0,3,2', Give=f'{PARSNIP}*6', checks=[
    ('it finishes', cleared),
    ('the area is cleared', none_left(DEBRIS, '0,0,3,2')),
    ('the field is not dug or planted, with seeds in the backpack', unchanged_in('3,0,2,2')),
    ('the crops outside are not watered', count_is('waterings', lambda r: r['waterings'], 0)),
    ('the field is still marked, and the area is not', marks_after('3,0,2,2')),
])
for what, act in [('the farming key', 'stop'), ('Esc', 'esc')]:
    case('Clear an area', f'{what} stops it', ['Y.Y.Y.Y.Y', '.........'], Clear='0,0,9,2', Act=f'{act}@150', checks=[
        ('it stops, and calls it clearing', stopped('Clearing stopped')),
        ('within a tenth of a second', count_is('ticks', lambda r: r['ticks'], lambda t: t <= 156)),
        ('trees are left standing', count_is('trees left', lambda r: len(cells(r['after'], 'Yy')), lambda n: n > 0)),
    ])
case('Clear an area', 'from the Farming tab: marking the area starts it', ['xsxt....', 'x.xs....', 'tsx.....'], fields=['5,0,3,3'], ClearMode=True, Mark=['drag:3,2,0,0'], checks=[
    ('marking the area started the clearing', started_itself),
    ('it finishes', cleared),
    ('the area is cleared', none_left(DEBRIS)),
    ('the area is not kept: only the field that was there is marked', marks_after('5,0,3,3')),
])
case('Clear an area', 'Clear it now, on a field chosen on the bar', ['xsxt....', 'x.xs....', 'tsx.....'], Give=f'{PARSNIP}*12', Mark=['drag:0,0,3,2', 'bar:Clear it now'], checks=[
    ('the button started the clearing', started_itself),
    ('it finishes', cleared),
    ('the field is cleared', none_left(DEBRIS)),
    ('but not dug or planted, with seeds in the backpack', tilled_count(0)),
    ('and it is still a field', marks_after('0,0,4,3')),
])

# A patch with no way in: everything has to be cleared from where the farmer stands, working inwards,
# not by walking round the outside again and again.
CROWDED = ['xsxtxsxgxsxt',
           'sxtsxxgsxtsx',
           'txsxpxsxtxsx',
           'xsgxsxtxsxgx',
           'sxtxsxsxpxts',
           'xgxsxtxsxsxg',
           'txsxsxgxtxsx']
case('Clear an area', 'a crowded patch is worked through, not walked round', CROWDED, Clear='0,0,12,7', Give=f'{SNACK}*10', Ticks=40000, checks=[
    ('it finishes', cleared),
    ('the whole patch is cleared', none_left(DEBRIS)),
    ('what it broke is picked up', nothing_dropped),
    ('no more walking than once over the patch and back', count_is('tiles walked', lambda r: round(r['walked']), lambda n: n <= 60)),
])
case('Clear an area', 'stopping for energy picks up what was dropped first', CROWDED, Clear='0,0,12,7', Energy=45, Ticks=40000, checks=[
    ('it stops, and says why', stopped('Clearing stopped: energy is low')),
    ('some of the patch is cleared', count_is('things cleared', lambda r: len(cells(r['before'], DEBRIS) - cells(r['after'], DEBRIS)), lambda n: n > 5)),
    ('nothing it broke is left lying', nothing_dropped),
])
# A fence most of the way across the area, with a gap at the bottom: the halves are done one after the
# other, not a row of each in turn with a walk round the fence between them.
FENCED = ['xsxtfxsxt',
          'sxtsfxtsx',
          'txsxftxsx',
          'xsgxfxsgx',
          'sxtxfxtxs',
          'xgxsfsxgx',
          'txsx.txsx']
case('Clear an area', 'a fence across the area is walked round once, not once a row', FENCED, Clear='0,0,9,7', Give=f'{SNACK}*10', Ticks=40000, checks=[
    ('it finishes', cleared),
    ('everything but the fence is cleared', none_left(DEBRIS)),
    ('the fence is still there', still_there('f')),
    ('what it broke is picked up', nothing_dropped),
    ('no walking round the fence again and again', count_is('tiles walked', lambda r: round(r['walked']), lambda n: n <= 55)),
])
# Two clumps with a wall of stones between them: from one side to the other is through the wall.
WALLED = ['xx..s..xx',
          'xx..s..xx',
          '....s....',
          'xx..s..xx',
          'xx..s..xx']
case('Clear an area', 'a wall of stones is broken through, not walked round', WALLED, Clear='0,0,9,5', Margin=6, Ticks=20000, checks=[
    ('it finishes', cleared),
    ('the whole area is cleared', none_left(DEBRIS)),
    ('what it broke is picked up', nothing_dropped),
    ('no long way round', count_is('tiles walked', lambda r: round(r['walked']), lambda n: n <= 30)),
])

# --- Marking: what each thing a player does comes to (the mod's own steps; the real mouse comes after)
BARE = ['........'] * 4
case('Marking', 'two clicks mark a field', BARE, Mark=['click:0,0', 'click:4,2'], NoStart=True, checks=[
    ('the field is the rectangle between the two clicks', marks_are('0,0,5,3')),
    ('nothing starts by itself', not_started),
])
case('Marking', 'one click marks nothing', BARE, Mark=['click:3,1'], NoStart=True, checks=[
    ('no field (1.11.0 made a field of one tile out of every click)', marks_are()),
    ('marking mode is still on, waiting for the other corner', marking_on),
])
case('Marking', 'with one corner set, the bar offers only to take it back', BARE, NoStart=True,
     Mark=['drag:5,0,7,1', 'click:0,0', 'buttons:Take the corner back|Start farming|Done|Clear it now|Remove', 'bar:Take the corner back', 'buttons:Take the corner back|Start farming|Done'], checks=[
    ('one button while the corner waits; the usual ones once it is taken back',
     bar_had('Take the corner back: yes', 'Start farming: no', 'Done: no', 'Clear it now: no', 'Remove: no', 'Take the corner back: no', 'Start farming: yes', 'Done: yes')),
    ('the field marked before is untouched, and the corner made none', marks_are('5,0,3,2')),
    ('marking mode is still on', marking_on),
])
case('Marking', 'Esc takes a corner back', BARE, Mark=['click:0,0', 'cancel', 'click:4,2', 'click:6,3'], NoStart=True, checks=[
    ('the field is from the two clicks after it', marks_are('4,2,3,2')),
    ('marking mode is still on: the first Esc only took the corner back', marking_on),
])
case('Marking', "the bar's buttons follow what is chosen", BARE, NoStart=True,
     Mark=['buttons:Start farming|Done|Clear it now|Remove', 'drag:0,0,4,2', 'buttons:Clear it now|Remove', 'drag:6,0,7,1', 'click:1,1', 'bar:Remove', 'buttons:Clear it now|Remove'], checks=[
    ('Start farming and Done are always there; Clear it now and Remove only with a field chosen',
     bar_had('Start farming: yes', 'Done: yes', 'Clear it now: no', 'Remove: no', 'Clear it now: yes', 'Remove: yes', 'Clear it now: no', 'Remove: no')),
    ('Remove took out the field that was clicked on, and left the other', marks_are('6,0,2,2')),
])
case('Marking', 'Done ends marking and starts nothing', BARE, Mark=['drag:0,0,4,2', 'bar:Done'], NoStart=True, Give=f'{PARSNIP}*15', checks=[
    ('marking mode is over', marking_over),
    ('the field is kept', marks_are('0,0,5,3')),
    ('nothing starts', not_started),
])
case('Marking', 'Start farming on the bar starts the chores', BARE, Mark=['drag:0,0,4,2', 'bar:Start farming'], Give=f'{PARSNIP}*15', checks=[
    ('the button started the chores', started_itself),
    ('it finishes', done),
    ('the field is planted', all_planted('0,0,5,3')),
])
case('Marking', 'the farming key while marking starts the chores', BARE, Mark=['drag:0,0,4,2', 'key'], Give=f'{PARSNIP}*15', checks=[
    ('the key started the chores (in 1.11.0 it only ended marking)', started_itself),
    ('it finishes', done),
    ('the field is planted', all_planted('0,0,5,3')),
])

# --- Mouse: a real pointer and real keys, on the lab's display
case('Mouse', 'a real drag marks the whole rectangle', BARE, Mouse=['drag:0,0,4,2'], NoStart=True, checks=[
    ('the field is the rectangle dragged over (1.11.0: one tile, where the button went down)', marks_are('0,0,5,3')),
    ('nothing starts by itself', not_started),
])
case('Mouse', 'a real drag, from the bottom right to the top left', BARE, Mouse=['drag:6,3,2,1'], NoStart=True, checks=[
    ('the same rectangle whichever way it is dragged', marks_are('2,1,5,3')),
])
case('Mouse', 'two real clicks mark a field', BARE, Mouse=['click:0,0', 'click:4,2'], NoStart=True, checks=[
    ('the field is the rectangle between the two clicks', marks_are('0,0,5,3')),
])
case('Mouse', 'Control held while the pointer slides, nothing clicked', BARE, Mouse=['ctrl:1,0,5,3'], NoStart=True, checks=[
    ('the field is the rectangle slid over', marks_are('1,0,5,4')),
])
case('Mouse', 'a real right-click removes a field', BARE, fields=['0,0,3,2', '5,1,2,2'], Mouse=['rclick:1,1'], NoStart=True, checks=[
    ('the field that was clicked is gone, the other is left', marks_are('5,1,2,2')),
])
case('Mouse', 'a real click on a field, then on Remove', BARE, fields=['0,0,3,2', '5,1,2,2'], Mouse=['click:6,2', 'button:Remove'], NoStart=True, checks=[
    ('the field that was chosen is gone, the other is left', marks_are('0,0,3,2')),
    ('the click on the button marked nothing on the ground behind the bar', marking_on),
])
case('Mouse', 'a real click on Start farming', BARE, Mouse=['drag:0,0,4,2', 'button:Start farming'], Give=f'{PARSNIP}*15', checks=[
    ('the click started the chores', started_itself),
    ('it finishes', done),
    ('the field that was dragged out is planted', all_planted('0,0,5,3')),
    ('and only that field', unchanged_outside('0,0,5,3')),
])
case('Mouse', 'a real drag and a real click on Start farming, with Zoom at 75% and UI Scale at 125%', BARE, Zoom=0.75, UiScale=1.25,
     Mouse=['drag:0,0,4,2', 'button:Start farming'], Give=f'{PARSNIP}*15', checks=[
    ('the click started the chores', started_itself),
    ('it finishes', done),
    ('the field that was dragged out is planted', all_planted('0,0,5,3')),
    ('and only that field', unchanged_outside('0,0,5,3')),
])
case('Mouse', 'a real click on a field, then on Remove, with Zoom at 125% and UI Scale at 80%', BARE, Zoom=1.25, UiScale=0.8,
     fields=['0,0,3,2', '5,1,2,2'], Mouse=['click:6,2', 'button:Remove'], NoStart=True, checks=[
    ('the field that was chosen is gone, the other is left', marks_are('0,0,3,2')),
    ('the click on the button marked nothing on the ground behind the bar', marking_on),
])
case('Mouse', 'a real click on Done', BARE, Mouse=['drag:0,0,4,2', 'button:Done'], NoStart=True, checks=[
    ('marking mode is over', marking_over),
    ('the field is kept', marks_are('0,0,5,3')),
    ('nothing starts', not_started),
])
case('Mouse', 'the real farming key while marking', BARE, Mouse=['drag:0,0,4,2', 'key:F10'], Give=f'{PARSNIP}*15', checks=[
    ('the key started the chores', started_itself),
    ('it finishes', done),
    ('the field is planted', all_planted('0,0,5,3')),
])
case('Mouse', 'the real Esc key', BARE, Mouse=['click:0,0', 'key:Escape', 'drag:2,1,4,2', 'key:Escape'], NoStart=True, checks=[
    ('the first Esc took the corner back, the second ended marking', marking_over),
    ('the field is the one dragged out afterwards', marks_are('2,1,3,2')),
])
case('Mouse', 'Clear an area with a real drag', ['xsxt....', 'x.xs....', 'tsx.....'], ClearMode=True, Mouse=['drag:0,0,3,2'], checks=[
    ('letting go started the clearing', started_itself),
    ('it finishes', cleared),
    ('the area is cleared', none_left(DEBRIS)),
    ('nothing is kept as a field', marks_after()),
])

# --- Chests: what the work is short of, fetched from the player's own chests, but only after a yes
SOIL = ['eeee...', 'eeee...', '.......']
case('Chests', 'asks, then fetches as many seeds as there is soil for', SOIL, Chests=[f'6,0:{PARSNIP}*20'], Answer=['take'], checks=[
    ('it asks once', asked_times(1)),
    ('it suggests 8, for 8 tiles of empty soil', suggested(parsnip=8)),
    ('it finishes', done),
    ('all 8 tiles are planted and watered', planted_count(8)),
    ('12 are left in the chest', chest_has('6,0', parsnip=12)),
    ('none are left over in the backpack', pack_same),
    ('the chest was opened once', opened(1)),
    ('it says what it took', said('8 x Parsnip Seeds')),
])
case('Chests', 'told to start without', ['eeee...', 'uuuu...'], Chests=[f'6,0:{PARSNIP}*20'], Answer=['without'], checks=[
    ('it asks once', asked_times(1)),
    ('it finishes', done),
    ('nothing leaves the chest', chest_has('6,0', parsnip=20)),
    ('no chest is opened', opened(0)),
    ('nothing is planted', planted_count(0)),
    ('the rest of the work is done all the same: the crops are watered', count_is('dry crops', lambda r: len(cells(r['after'], 'c') & dry(r)), 0)),
])
case('Chests', 'the question closed with Esc', ['eeee...', 'uuuu...'], Chests=[f'6,0:{PARSNIP}*20'], Answer=['esc'], checks=[
    ('nothing starts', stopped('Farming stopped')),
    ('nothing on the ground is changed', unchanged),
    ('nothing leaves the chest', chest_has('6,0', parsnip=20)),
    ('no crop is watered', no_tool_use('waterings')),
])
case('Chests', 'the player picks another kind of seed', SOIL, Chests=[f'6,0:{PARSNIP}*20,{CAULI}*5'], Answer=['tick:Cauliflower Seeds', 'untick:Parsnip Seeds', 'enter'], checks=[
    ('it suggests the kind there is enough of', suggested(parsnip=8)),
    ('it finishes', done),
    ('only what was ticked is taken: 5 cauliflowers', chest_has('6,0', parsnip=20)),
    ('5 tiles are planted', planted_count(5)),
])
case('Chests', 'two kinds share the soil', SOIL, Chests=[f'6,0:{PARSNIP}*20,{CAULI}*20'], Answer=['tick:Parsnip Seeds', 'take'], checks=[
    ('it finishes', done),
    ('4 of each are taken', chest_has('6,0', parsnip=16, cauli=16)),
    ('all 8 tiles are planted', planted_count(8)),
])
case('Chests', 'seeds in the backpack count first', SOIL, Give=f'{PARSNIP}*5', Chests=[f'6,0:{PARSNIP}*20'], Answer=['take'], checks=[
    ('it suggests the 3 that are missing', suggested(parsnip=3)),
    ('it finishes', done),
    ('all 8 tiles are planted', planted_count(8)),
    ('17 are left in the chest', chest_has('6,0', parsnip=17)),
    ('the backpack has none left', pack(PARSNIP, -5)),
])
case('Chests', 'nothing is needed, so nothing is asked', SOIL, Give=f'{PARSNIP}*8', Chests=[f'6,0:{PARSNIP}*20,{CAULI}*9,(T)WateringCan,(T)Hoe'], checks=[
    ('it never asks', asked_times(0)),
    ('it finishes', done),
    ('all 8 tiles are planted', planted_count(8)),
    ('nothing leaves the chest', chest_has('6,0', parsnip=20, cauli=9, can=1, hoe=1)),
])
case('Chests', 'nothing in the chest that grows now', SOIL, Chests=[f'6,0:{MELON}*20,(O)388*50'], checks=[
    ('it never asks', asked_times(0)),
    ('it finishes', done),
    ('no chest is opened', opened(0)),
])
case('Chests', 'seeds that may not ripen before the season ends', SOIL, FarmDay=20, Chests=[f'6,0:{CAULI}*30,{PARSNIP}*4'], Answer=['take'], checks=[
    ('it suggests only the parsnips (4 days), not the cauliflowers (12 days, on the 20th)', suggested(parsnip=4)),
    ('the cauliflowers are listed, with the reason', offered('cauli', late=True, ticked=False)),
    ('it finishes', done),
    ('the cauliflowers stay in the chest', chest_has('6,0', cauli=30)),
])
case('Chests', 'only seeds that may not ripen', SOIL, FarmDay=20, Chests=[f'6,0:{CAULI}*30'], checks=[
    ('it never asks', asked_times(0)),
    ('it finishes', done),
])
case('Chests', 'late in the season, in the greenhouse', ['eee...'], Place='Greenhouse', FarmDay=25, Chests=[f'5,0:{CAULI}*30'], Answer=['take'], checks=[
    ('the season is no matter there: it suggests them', suggested(cauli=3)),
    ('it finishes', done),
    ('all 3 are planted', planted_count(3)),
])
case('Chests', 'the watering can', ['uuuu...', 'uuuu...'], Tools='hoe,scythe', Chests=['6,0:(T)WateringCan,(T)Hoe,(T)Axe'], Answer=['take'], checks=[
    ('it suggests the can and nothing else', suggested(can=1)),
    ('it finishes', done),
    ('every crop is watered', all_wet),
    ('the other tools stay in the chest', chest_has('6,0', hoe=1, axe=1)),
    ('the can is in the backpack', has_tool('can')),
    ('it says so', said('Watering Can')),
])
case('Chests', 'the tools to clear a field with', ['xst....', 'gsx....', '.......'], fields=['0,0,3,2'], Tools='can', Chests=['6,0:(T)Axe,(T)Pickaxe', '6,2:(W)47'], Answer=['take'], checks=[
    ('it suggests all three', suggested(axe=1, pickaxe=1, scythe=1)),
    ('it finishes', done),
    ('the field is cleared', none_left(DEBRIS)),
    ('both chests were opened', opened(2)),
    ('and nothing outside the field is touched', unchanged_outside('0,0,3,2')),
])
case('Chests', 'a better axe than the one carried', ['M...x...', '....x...', '........'], fields=['0,0,5,2'], Chests=['7,0:(T)CopperAxe,(T)Axe'], Answer=['take'], checks=[
    ('it suggests the copper axe', suggested(copper_axe=1)),
    ('it finishes', done),
    ('the large stump and the rest are cleared', none_left(DEBRIS)),
    ('the plain axe stays in the chest', chest_has('7,0', axe=1)),
])
case('Chests', 'no tool in the chest is good enough', ['B...x...', '....x...', '........'], fields=['0,0,5,2'], Tools='can,hoe,scythe,axe', Chests=['7,0:(T)Pickaxe'], checks=[
    ('it does not ask for a pickaxe that cannot break a boulder', asked_times(0)),
    ('the field is not started on', unchanged),
])
case('Chests', 'a hoe and seeds, to dig a new field', BARE, fields=['0,0,3,2'], Tools='can', Chests=[f'6,3:{PARSNIP}*50,(T)Hoe'], Answer=['take'], checks=[
    ('it suggests the hoe, and 6 seeds for the 6 tiles of the field', suggested(hoe=1, parsnip=6)),
    ('it finishes', done),
    ('the field is planted', all_planted('0,0,3,2')),
    ('44 seeds are left in the chest', chest_has('6,3', parsnip=44)),
])
case('Chests', 'fertilizer for the seeds that are carried', SOIL, Give=f'{PARSNIP}*6', Chests=[f'6,0:{FERT}*10'], Answer=['take'], checks=[
    ('it suggests 6, for 6 seeds', suggested(fert=6)),
    ('it finishes', done),
    ('6 tiles are fertilized', count_is('fertilized', lambda r: r['fertilized'], 6)),
    ('4 are left in the chest', chest_has('6,0', fert=4)),
])
case('Chests', 'seeds and the fertilizer to go with them', SOIL, Chests=[f'6,0:{FERT}*50', f'6,2:{PARSNIP}*50'], Answer=['take'], checks=[
    ('it suggests 8 of each', suggested(parsnip=8, fert=8)),
    ('it finishes', done),
    ('all 8 tiles are planted', planted_count(8)),
    ('all 8 are fertilized', count_is('fertilized', lambda r: r['fertilized'], 8)),
    ('42 of each are left', chest_has('6,0', fert=42)),
])
case('Chests', 'Tree Fertilizer is not for soil', SOIL, Give=f'(O)805*10,{FERT}*8,{PARSNIP}*8', Chests=['6,0:(O)805*20'], checks=[
    ('it never asks', asked_times(0)),
    ('it finishes', done),
    ('the real fertilizer behind it in the backpack is used', count_is('fertilized', lambda r: r['fertilized'], 8)),
    ('the Tree Fertilizer is not', pack('(O)805', 0)),
])
case('Chests', 'from two chests', SOIL, Chests=[f'6,0:{PARSNIP}*5', f'6,2:{PARSNIP}*4'], Answer=['take'], checks=[
    ('it finishes', done),
    ('both are opened', opened(2)),
    ('all 8 tiles are planted', planted_count(8)),
])
case('Chests', 'one chest that has it all, not two that have some', SOIL, Chests=[f'5,0:{PARSNIP}*5', f'6,2:{PARSNIP}*40'], Answer=['take'], checks=[
    ('it finishes', done),
    ('one is opened', opened(1)),
    ('the nearer one, with too few, is left alone', chest_has('5,0', parsnip=5)),
])
case('Chests', 'fifty out of a stack of three hundred', ['eeeeeeeeee...'] * 5, Chests=[f'12,0:{PARSNIP}*300'], Answer=['take'], Ticks=20000, checks=[
    ('it finishes', done),
    ('all 50 tiles are planted', planted_count(50)),
    ('250 are left', chest_has('12,0', parsnip=250)),
])
case('Chests', 'a big chest', SOIL, Chests=[f'6,0,big:{PARSNIP}*20'], Answer=['take'], checks=[
    ('it finishes', done),
    ('all 8 tiles are planted', planted_count(8)),
    ('12 are left', chest_has('6,0', parsnip=12)),
])
case('Chests', 'two Junimo chests, which share what is in them', SOIL, Chests=[f'6,0,junimo:{PARSNIP}*20', '6,2,junimo:'], Answer=['take'], checks=[
    ('it counts them once: 20 on offer', offered('parsnip', available=20)),
    ('it finishes', done),
    ('all 8 tiles are planted', planted_count(8)),
    ('12 are left', chest_has('6,0', parsnip=12)),
    ('one was opened', opened(1)),
])
case('Chests', 'a chest that cannot be walked up to', ['eeee.fff', 'eeee.f.f', '.....fff'], Chests=[f'6,1:{PARSNIP}*20'], checks=[
    ('it never asks', asked_times(0)),
    ('it finishes', done),
    ('nothing leaves the chest', chest_has('6,1', parsnip=20)),
])
case('Chests', 'someone else has the chest open', ['eeee...', 'uuuu...'], Chests=[f'6,0:{PARSNIP}*20'], Answer=['take'], ChestTrouble='lock', checks=[
    ('it gives up on it and finishes the rest', done),
    ('it says what it did not get', said("couldn't be got from the chests: 4 x Parsnip Seeds")),
    ('the crops are watered', count_is('dry crops', lambda r: len(cells(r['after'], 'c') & dry(r)), 0)),
    ('nothing leaves the chest', chest_has('6,0', parsnip=20)),
])
case('Chests', 'the chest is emptied while it is on its way', SOIL, Chests=[f'6,0:{PARSNIP}*20'], Answer=['take'], ChestTrouble='empty', checks=[
    ('it finishes', done),
    ('it says what it did not get', said("couldn't be got from the chests: 8 x Parsnip Seeds")),
    ('nothing is planted', planted_count(0)),
])
case('Chests', 'the player shuts the chest', SOIL, Chests=[f'6,0:{PARSNIP}*20'], Answer=['take'], ChestTrouble='shut', checks=[
    ('that stops it', stopped('Farming stopped')),
    ('nothing is planted', planted_count(0)),
    ('some were out by then, and not one has got lost', count_is('seeds in the backpack and the chest', lambda r: (0 < r['pack'].get(PARSNIP, 0) < 8, r['pack'].get(PARSNIP, 0) + r['chests']['6,0'].get(PARSNIP, 0)), (True, 20))),
    ('it says how many it had taken', lambda r: said(f"{r['pack'].get(PARSNIP, 0)} x Parsnip Seeds")(r)),
])
case('Chests', 'the player walks off on the way to the chest', SOIL, Chests=[f'6,0:{PARSNIP}*20'], Answer=['take'], Act='steer@40:60', checks=[
    ('it finishes', done),
    ('all 8 tiles are planted', planted_count(8)),
])
case('Chests', 'no room in the backpack', SOIL, FullPack=True, Chests=[f'6,0:{PARSNIP}*20'], checks=[
    ('it never asks', asked_times(0)),
    ('it finishes', done),
    ('nothing leaves the chest', chest_has('6,0', parsnip=20)),
])
case('Chests', 'a full backpack with some of the same seeds in it', SOIL, FullPack=True, Give=f'{PARSNIP}*2', Chests=[f'6,0:{PARSNIP}*20,{FERT}*20'], Answer=['take'], checks=[
    ('it suggests the seeds, which go on the pile, and not the fertilizer', suggested(parsnip=6)),
    ('it finishes', done),
    ('all 8 tiles are planted', planted_count(8)),
])
case('Chests', 'something to put down in hand', SOIL, Tools='', Give=f'{PARSNIP}*2,{FERT}*8', Chests=[f'6,0:{PARSNIP}*20,(T)WateringCan'], Answer=['take'], checks=[
    ('it finishes', done),
    ('all 8 tiles are planted', planted_count(8)),
    ('the can came along', has_tool('can')),
    ('the chest is still there, with the rest in it', chest_has('6,0', parsnip=14)),
])
case('Chests', 'trellis seeds', ['eeeee..'] * 4 + ['.......'], Chests=[f'6,0:{BEAN}*50'], Answer=['take'], checks=[
    ('it suggests 10: every other row', suggested(bean=10)),
    ('it finishes', done),
    ('all 10 are planted', planted_count(10)),
    ('every one can be got to', trellis_reachable),
    ('none are left over in the backpack', pack_same),
])
case('Chests', 'asked again the same day', SOIL, Chests=[f'6,0:{PARSNIP}*20'], Answer=['without'], Again=True, checks=[
    ('the chores ran twice', count_is('runs', lambda r: r['runs'], 2)),
    ('it asked the first time only', asked_times(1)),
    ('nothing leaves the chest', chest_has('6,0', parsnip=20)),
])
case('Chests', 'closed with Esc, then the key again', SOIL, Chests=[f'6,0:{PARSNIP}*20'], Answer=['esc'], Again=True, AnswerAgain=['take'], checks=[
    ('Esc is not a no: it asks again', asked_times(2)),
    ('it finishes', done),
    ('all 8 tiles are planted', planted_count(8)),
])
case('Chests', 'switched off', SOIL, Chests=[f'6,0:{PARSNIP}*20'], Config={'Farming.UseChests': 'false'}, checks=[
    ('it never asks', asked_times(0)),
    ('it finishes', done),
    ('nothing leaves the chest', chest_has('6,0', parsnip=20)),
])
case('Chests', 'clearing an area: tools only', ['sxs....', 'xee....', '.......'], Clear='0,0,3,2', Tools='can', Chests=[f'6,0:{PARSNIP}*20,(T)Pickaxe,(W)47,(T)Hoe'], Answer=['take'], checks=[
    ('it suggests the pickaxe and the scythe, no seeds and no hoe', suggested(pickaxe=1, scythe=1)),
    ('it finishes', cleared),
    ('the area is cleared', none_left(DEBRIS)),
    ('the rest stays in the chest', chest_has('6,0', parsnip=20, hoe=1)),
])
case('Chests', 'answered with a real pointer', BARE, fields=['0,0,4,2'], Chests=[f'6,3:{PARSNIP}*30,{CAULI}*20'],
     Mouse=['button:Start farming', 'wait:20', 'ask:Cauliflower Seeds', 'ask:Parsnip Seeds', 'ask:Fetch and start'], checks=[
    ('it finishes', done),
    ('8 cauliflowers are taken, and no parsnips: one tick on, one off', chest_has('6,3', parsnip=30, cauli=12)),
    ('the field is planted', all_planted('0,0,4,2')),
])
case('Chests', 'answered with the real Enter key, with UI Scale at 125%', BARE, fields=['0,0,4,2'], UiScale=1.25, Chests=[f'6,3:{PARSNIP}*30'],
     Mouse=['key:F10', 'wait:20', 'key:Return'], checks=[
    ('it finishes', done),
    ('8 are taken', chest_has('6,3', parsnip=22)),
])
case('Chests', 'the real Esc key on the question', BARE, fields=['0,0,4,2'], Chests=[f'6,3:{PARSNIP}*30'],
     Mouse=['key:F10', 'wait:20', 'key:Escape', 'wait:20'], NoStart=True, checks=[
    ('it asks once', asked_times(1)),
    ('it stops there', stopped('Farming stopped')),
    ('nothing on the ground is changed', unchanged),
    ('nothing leaves the chest', chest_has('6,3', parsnip=30)),
])
case('Chests', 'answered with a controller', SOIL, Chests=[f'6,0:{PARSNIP}*30,{CAULI}*20'], Answer=['pad:up', 'pad:A', 'pad:up', 'pad:A', 'pad:down', 'pad:down', 'pad:A'], checks=[
    ('it finishes', done),
    ('up to the last line and A ticks it, up to the first and A unticks it, down to the button and A starts: 8 cauliflowers', chest_has('6,0', parsnip=30, cauli=12)),
    ('all 8 tiles are planted', planted_count(8)),
])
MANY = [CAULI, PARSNIP, '(O)475', '(O)427', '(O)429', '(O)477', FERT, '(O)369', '(O)465', '(O)370']      # more lines than fit on the question
case('Chests', 'more lines than fit, with a controller', SOIL, Chests=['6,0:' + ','.join(f'{seed}*{30 - i}' for i, seed in enumerate(MANY))],
     Answer=['pad:up', 'pad:end', 'pad:A', 'pad:down', 'pad:A'], checks=[
    ('it goes down past the last line that fits to the last of all, ticks it, and starts', count_is('kinds taken', lambda r: sum(1 for i, seed in enumerate(MANY) if r['chests']['6,0'].get(seed) != 30 - i), 3)),
    ('it finishes', done),
    ('all 8 tiles are planted', planted_count(8)),
])

# ---------------------------------------------------------------- plan, check, list
def label(c):
    return f"{c['group']}: {c['name']}"


def chosen(only):
    """The cases whose name has the text in it (several texts can be given, with | between them)."""
    wanted = [text.strip().lower() for text in only.split('|') if text.strip()]
    cases = [c for c in CASES if not wanted or any(text in label(c).lower() for text in wanted)]
    return [c for c in cases if not (PAD and 'Mouse' in c['options'])][PART[0]::PART[1]]


def plan(name, speed, only, join=False):
    scenarios = []
    for c in chosen(only):
        sc = dict(Name=label(c), Kind='farming', Ticks=8000, Plot=c['plot'], Fields=c['fields'], Tools=BASIC, Verbose=name.startswith('v'))
        sc.update(c['options'])
        if PAD:
            sc['Pad'] = True
        scenarios.append(sc)
    path = f'{S}/lab/plans/{name}.json'
    json.dump(dict(Out=f'{S}/lab/out/{name}.jsonl', Trace=f'{S}/lab/out/{name}.trace', Speed=speed, DrawEvery=30, Join='127.0.0.1' if join else '', Scenarios=scenarios),
              open(path, 'w'), indent=1)
    if join:
        # The host's copy of the game (which has no Junimotone): it holds the clock in the morning.
        host = dict(Out=f'{S}/lab/out/{name}-host.jsonl', Ready=f'{S}/lab/out/{name}.ready', Speed=speed, DrawEvery=30, Season='spring', Day=5, ClockStop=700)
        json.dump(host, open(f'{S}/lab/plans/{name}-host.json', 'w'), indent=1)
    print(path)


def check(name, only):
    results = {}
    path = f'{S}/lab/out/{name}.jsonl'
    if os.path.exists(path):
        for line in open(path):
            r = json.loads(line)
            if r.get('kind') == 'farming':
                results[r['name']] = r
    passed = failed = 0
    group = None
    for c in chosen(only):
        if c['group'] != group:
            group = c['group']
            print(f'\n{group}')
        r = results.get(label(c))
        if r is None:
            print(f"  FAIL  {c['name']}: the game gave no result for it")
            failed += len(c['checks'])
            continue
        r['_fields'] = c['fields']
        said_by_mod = r['said']
        lying = f", {r['onTheGround']} things left lying" if r['onTheGround'] else ''
        print(f"  {c['name']}  ({r['ticks'] / 60:.0f}s of game time, {r['walked']:.0f} tiles walked, {r['energyUsed']:.0f} energy{lying})")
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
        if '_plain' in r:
            print(f"          (walked {r['walked']:.0f} tiles; tile by tile, one job at a time: {r['_plain']})")
        if wrongs or os.environ.get('FARM_VERBOSE'):
            print(f"          ended: {r['ended']} {r['notes']}\n          mod's own count: {said_by_mod}")
            for a, b, w in zip(r['before'], r['after'], r['wet']):
                print(f'          {a}  ->  {b}   {w}')
    print(f"\n{passed} checks passed, {failed} failed, in {len(chosen(only))} cases.")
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
        elif opt == '--pad':
            PAD = True
        elif opt == '--part':
            i, n = args.pop(0).split('/')
            PART = (int(i) - 1, int(n))
    if verb == 'list':
        listing()
    elif verb == 'plan':
        plan(args[0], speed, only, join)
    else:
        sys.exit(check(args[0], only))
