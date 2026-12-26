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
          copper_axe='(T)CopperAxe', pickaxe='(T)Pickaxe', scythe='(W)47',
          quality_fert='(O)369', speed='(O)465', faster='(O)466', retaining='(O)370', sprinkler='(O)599', quality='(O)621', iridium='(O)645', scarecrow='(BC)8')
DEBRIS = 'xstgpYyMLB'      # weeds, stone, twig, grass, sapling, tree, tree stump, large stump, log, boulder
KEPT = 'CfPKAUZ'           # chest, fence, path, sprinkler, scarecrow, fruit tree, tapped tree

CASES = []
PART = (0, 1)      # --part 2/4: the second of every four cases
JOIN = False       # --join: as a farmhand (without the cases a farmhand's game can't set up)
TIMES = 1          # --times 20: each case that many times over, in one game (for what goes wrong now and then: animals go where they like)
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
    if not cells(r['wet'], '01'):
        return f"there's nothing here to water: {r['after']}"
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


REACH = {'(O)599': [(0, -1), (1, 0), (0, 1), (-1, 0)],
         '(O)621': [(x, y) for x in (-1, 0, 1) for y in (-1, 0, 1) if x or y],
         '(O)645': [(x, y) for x in range(-2, 3) for y in range(-2, 3) if x or y]}
GUARD = {'(BC)8': 9, '(BC)167': 17}


def put_down(r, *ids):
    """The sprinklers or scarecrows standing now that weren't there before, by tile."""
    return {tuple(int(n) for n in at.split(',')): thing for at, thing in r['placed'].items()
            if (not ids or thing in ids) and r['before'][int(at.split(',')[1])][int(at.split(',')[0])] not in 'KQA'}


def places(n, *ids):
    return count_is('put down', lambda r: len(put_down(r, *ids)), n)


def places_at(*tiles):
    def check(r):
        if set(put_down(r)) != set(tiles):
            return f"put down at {show(put_down(r))}; expected {show(tiles)}"
    return check


def watered_by_sprinklers(r):
    return {(int(at.split(',')[0]) + dx, int(at.split(',')[1]) + dy) for at, thing in r['placed'].items() for dx, dy in REACH.get(thing, [])}


def field_covered(field, dry=0):
    """Every tile of a field is in reach of a sprinkler, or has one (or a scarecrow) standing on it, but for so many."""
    def check(r):
        out = rect(field) - watered_by_sprinklers(r) - {tuple(int(n) for n in at.split(',')) for at in r['placed']}
        if len(out) > dry:
            return f"out of reach: {show(out)}"
    return check


def crops_sprinkled(r):
    """Whatever it planted is where a sprinkler reaches."""
    out = planted(r) - watered_by_sprinklers(r)
    if out:
        return f"planted out of a sprinkler's reach: {show(out)}"


def all_guarded(field):
    def check(r):
        guards = [(tuple(int(n) for n in at.split(',')), GUARD[thing]) for at, thing in r['placed'].items() if thing in GUARD]
        out = {t for t in rect(field) if not any((t[0] - x) ** 2 + (t[1] - y) ** 2 < reach ** 2 for (x, y), reach in guards)}
        if out:
            return f"not guarded: {show(out)}"
    return check


def fed_with(**kinds):
    """How many tiles of soil have each fertilizer in them now."""
    def check(r):
        got = {}
        for thing in r['fertilizers'].values():
            got[thing] = got.get(thing, 0) + 1
        want = {ID[k]: n for k, n in kinds.items() if n}
        if got != want:
            return f"fertilizer in the soil: {got}, expected {want}"
    return check


def fed_at(kind, *tiles):
    def check(r):
        got = {at for at, thing in r['fertilizers'].items() if thing == ID[kind]}
        if got != set(tiles):
            return f"{kind} at {sorted(got)}, expected {sorted(tiles)}"
    return check


def grows_in(days):
    return count_is('days to grow', lambda r: sorted({r['growDays'][f'{x},{y}'] for x, y in planted(r)}), [days])


def animals(petted=None, carrying=None):
    def check(r):
        if petted is not None and sum(a['petted'] for a in r['animals'].values()) != petted:
            return f"animals: {r['animals']}"
        if carrying is not None and sum(bool(a['carries']) for a in r['animals'].values()) != carrying:
            return f"animals: {r['animals']}"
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
case('Water', 'fills the can when it runs dry', ['uuuuuu', 'uuuuuu'], CanWater=3, Open=True, Ticks=20000, checks=[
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
case('Mouse', 'the bar keeps off the toolbar by the south edge, and its button works there', BARE, Mouse=['south', 'hover:Done', 'wait:30', 'shot:bar-field', 'button:Done'], NoStart=True, checks=[
    ('the bar is never over the toolbar', bar_clear('FieldMarker')), ('Done was clicked', marking_over), ('nothing starts by itself', not_started)])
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

def open_ground(width, height):
    return ['.' * width] * height


QUALITY, IRIDIUM, SPRINKLER, SCARECROW, DELUXE = '(O)621', '(O)645', '(O)599', '(BC)8', '(BC)167'
SPEED, FASTER, QFERT, RETAIN = '(O)465', '(O)466', '(O)369', '(O)370'

case('Sprinklers', 'nine for a nine by nine field, then planted', open_ground(9, 9), fields=['0,0,9,9'], Give=f'{QUALITY}*9,{PARSNIP}*72,{SNACK}*20', Ticks=16000, checks=[
    ('it finishes', done),
    ('all nine are put down', places(9)),
    ('every tile is in reach of one', field_covered('0,0,9,9')),
    ('every other tile is planted', planted_count(72)),
    ('nothing outside the field is touched', unchanged_outside('0,0,9,9')),
])
case('Sprinklers', 'more than it takes: the rest stay in the backpack', open_ground(6, 6), fields=['0,0,6,6'], Give=f'{QUALITY}*9', checks=[
    ('it finishes', done),
    ('four are put down', places(4)),
    ('they reach all of the field', field_covered('0,0,6,6')),
    ('five stay in the backpack', pack(QUALITY, -4)),
])
case('Sprinklers', 'iridium ones', open_ground(10, 5), fields=['0,0,10,5'], Give=f'{IRIDIUM}*3,{PARSNIP}*20', checks=[
    ('it finishes', done),
    ('two are put down', places_at((2, 2), (7, 2))),
    ('the seeds go where they reach', crops_sprinkled),
    ('all 20 are planted', planted_count(20)),
])
case('Sprinklers', 'basic ones', open_ground(6, 6), fields=['0,0,6,6'], Give=f'{SPRINKLER}*7', checks=[
    ('it finishes', done),
    ('all seven are put down', places(7)),
    ('they leave few tiles dry', field_covered('0,0,6,6', dry=8)),
])
case('Sprinklers', 'the best first, smaller ones fill in', open_ground(8, 5), fields=['0,0,8,5'], Give=f'{QUALITY}*6,{IRIDIUM}*1', checks=[
    ('it finishes', done),
    ('the iridium one is put down', places(1, IRIDIUM)),
    ('with quality ones beside it', count_is('quality sprinklers', lambda r: len(put_down(r, QUALITY)), lambda n: 1 <= n <= 3)),
    ('at most six tiles stay dry', field_covered('0,0,8,5', dry=6)),
])
case('Sprinklers', 'fewer than it takes: together, and the seeds round them', open_ground(12, 8), fields=['0,0,12,8'], Give=f'{QUALITY}*2,{PARSNIP}*16', checks=[
    ('it finishes', done),
    ('both are put down', places(2)),
    ('the seeds go where they reach', crops_sprinkled),
    ('all 16 are planted', planted_count(16)),
])
case('Sprinklers', 'in the gap a growing crop leaves', ['uuu......', 'u.u......', 'uuu......'], fields=['0,0,9,3'], Give=f'{QUALITY}*1', checks=[
    ('it finishes', done),
    ('it goes in the middle of the crops', places_at((1, 1))),
])
case('Sprinklers', 'on soil that is dug but empty', ['eee', 'eee', 'eee'], fields=['0,0,3,3'], Give=f'{QUALITY}*1,{PARSNIP}*20', checks=[
    ('it finishes', done),
    ('it goes in the middle', places_at((1, 1))),
    ('the eight round it are planted', planted_count(8)),
    ('it gives up on nothing', count_is('given up on', lambda r: r['said']['GaveUp'], 0)),
])
case('Sprinklers', 'weeds and stones on the spot are cleared first', ['xsx', 'xsx', 'xtx'], fields=['0,0,3,3'], Give=f'{QUALITY}*1,{PARSNIP}*8', checks=[
    ('it finishes', done),
    ('it goes in the middle', places_at((1, 1))),
    ('the eight round it are planted', planted_count(8)),
])
case('Sprinklers', 'where one stands already', ['......', '.Q....', '......'], fields=['0,0,6,3'], Give=f'{QUALITY}*2', checks=[
    ('it finishes', done),
    ('the old one stays, one new one goes beside its reach', places_at((4, 1))),
    ('the old one is untouched', still_there('Q')),
    ('the other stays in the backpack', pack(QUALITY, -1)),
])
case('Sprinklers', 'a second go puts down nothing more', open_ground(6, 6), fields=['0,0,6,6'], Give=f'{QUALITY}*9,{SCARECROW}*4', Again=True, checks=[
    ('it finishes', done),
    ('it did run twice', count_is('runs', lambda r: r['runs'], 2)),
    ('four sprinklers', places(4, QUALITY)),
    ('one scarecrow', places(1, SCARECROW)),
])
case('Sprinklers', 'nowhere to stand: a field full of crops', ['uuu', 'uuu', 'uuu'], fields=['0,0,3,3'], Give=f'{QUALITY}*1', checks=[
    ('it finishes', done),
    ('it stays in the backpack', pack(QUALITY, 0)),
    ('the crops are watered', all_wet),
])
case('Sprinklers', 'no field marked', SOIL, Give=f'{QUALITY}*2', checks=[
    ('it finishes', done),
    ('nothing is put down', places(0)),
    ('it says to mark a field', said('mark a field')),
])
case('Sprinklers', 'switched off', open_ground(6, 6), fields=['0,0,6,6'], Give=f'{QUALITY}*4', Config={'Farming.PlaceSprinklers': 'false'}, checks=[
    ('it finishes', done),
    ('nothing is changed', unchanged),
    ('they stay in the backpack', pack_same),
])
case('Sprinklers', 'in the greenhouse', open_ground(6, 3), fields=['0,0,6,3'], Place='Greenhouse', Margin=1, Give=f'{QUALITY}*4,{PARSNIP}*16', checks=[
    ('it finishes', done),
    ('two are put down', places_at((1, 1), (4, 1))),
    ('the rest is planted', planted_count(16)),
])
case('Sprinklers', 'a field with a boulder the pickaxe can not break', ['BB....', 'BB....', '......'], fields=['0,0,6,3'], Give=f'{QUALITY}*2', checks=[
    ('it finishes', done),
    ('nothing is put down in it', unchanged),
    ('it says why', said('boulder')),
])
case('Sprinklers', 'never outside the field', ['...uuu', '...u.u', '...uuu'], fields=['0,0,3,3'], Give=f'{QUALITY}*5', checks=[
    ('it finishes', done),
    ('whatever is put down is in the field', lambda r: None if put_down(r) and set(put_down(r)) <= rect('0,0,3,3') else f"put down at {show(put_down(r))}"),
    ('at most two of the five', count_is('put down', lambda r: len(put_down(r)), lambda n: n <= 2)),
])

case('Scarecrows', 'one for a small field', ['uuuuuu', 'uuuuuu', 'uuu.uu', 'uuuuuu', 'uuuuuu'], fields=['0,0,6,5'], Give=f'{SCARECROW}*3', checks=[
    ('it finishes', done),
    ('one is put down, where there is room', places_at((3, 2))),
    ('every crop is guarded', all_guarded('0,0,6,5')),
    ('two stay in the backpack', pack(SCARECROW, -2 + 1)),
])
case('Scarecrows', 'a big field', open_ground(24, 14), fields=['0,0,24,14'], Give=f'{SCARECROW}*9', Ticks=12000, checks=[
    ('it finishes', done),
    ('two to four of the nine are put down', count_is('put down', lambda r: len(put_down(r)), lambda n: 2 <= n <= 4)),
    ('all of it is guarded but for a few corner tiles', lambda r: (lambda wrong: wrong if wrong and wrong.count(',') > 8 else None)(all_guarded('0,0,24,14')(r))),
])
case('Scarecrows', 'a deluxe one does the work of several', open_ground(20, 12), fields=['0,0,20,12'], Give=f'{SCARECROW}*5,{DELUXE}*1', checks=[
    ('it finishes', done),
    ('only the deluxe one is put down', count_is('put down', lambda r: list(put_down(r).values()), [DELUXE])),
    ('all of the field is guarded', all_guarded('0,0,20,12')),
])
case('Scarecrows', 'guarded already', ['uuuuuu', 'uuuAuu', 'uu.uuu', 'uuuuuu'], fields=['0,0,6,4'], Give=f'{SCARECROW}*2', checks=[
    ('it finishes', done),
    ('none is put down', pack(SCARECROW, 0)),
])
case('Scarecrows', 'too few crops for a crow to come', ['uuuu', 'u..u', 'uuuu'], fields=['0,0,4,3'], Give=f'{SCARECROW}*2', checks=[
    ('it finishes', done),
    ('none is put down', pack(SCARECROW, 0)),
])
case('Scarecrows', 'not in the greenhouse', open_ground(8, 4), fields=['0,0,8,4'], Place='Greenhouse', Margin=1, Give=f'{SCARECROW}*2', checks=[
    ('it finishes', done),
    ('none is put down', pack(SCARECROW, 0)),
])
case('Scarecrows', 'with sprinklers, then planted', open_ground(6, 6), fields=['0,0,6,6'], Give=f'{QUALITY}*4,{SCARECROW}*1,{PARSNIP}*40,{SNACK}*10', Ticks=12000, checks=[
    ('it finishes', done),
    ('four sprinklers and a scarecrow', places(5)),
    ('everything else is planted', planted_count(31)),
    ('every crop is guarded', all_guarded('0,0,6,6')),
    ('it says what it put down', lambda r: None if '4 sprinklers placed' in r['ended'] and '1 scarecrow placed' in r['ended'] else r['ended']),
    ('and does not list them as left alone', lambda r: None if not note(r, 'left alone') else f"notes: {r['notes']}"),
])
case('Scarecrows', 'switched off', open_ground(6, 6), fields=['0,0,6,6'], Give=f'{SCARECROW}*1', Config={'Farming.PlaceScarecrows': 'false'}, checks=[
    ('it finishes', done),
    ('nothing is changed', unchanged),
])

case('Which fertilizer', 'time enough: the best quality', ['eeee'], FarmDay=5, Give=f'{CAULI}*4,{SPEED}*4,{FERT}*4,{QFERT}*4', checks=[
    ('it finishes', done),
    ('Quality Fertilizer under all four', fed_with(quality_fert=4)),
    ('nothing else is used up', pack(SPEED, 0)),
])
case('Which fertilizer', 'it would not ripen in time: Speed-Gro', ['eeee'], FarmDay=18, Give=f'{CAULI}*4,{QFERT}*4,{SPEED}*4', checks=[
    ('it finishes', done),
    ('Speed-Gro under all four', fed_with(speed=4)),
    ('the game now grows them in the 10 days that are left', grows_in(10)),
])
case('Which fertilizer', 'one more picking: Deluxe Speed-Gro', ['eeee'], FarmDay=2, Give=f'{BEAN}*4,{QFERT}*4,{FASTER}*4', checks=[
    ('it finishes', done),
    ('Deluxe Speed-Gro under the beans', fed_with(faster=4)),
    ('they are ripe after 7 days, not 10', grows_in(7)),
])
case('Which fertilizer', 'an agriculturist counts their own speed', ['eeee'], FarmDay=18, Agriculturist=True, Give=f'{CAULI}*4,{QFERT}*4,{SPEED}*4', checks=[
    ('it finishes', done),
    ('they ripen in time anyway, so quality it is', fed_with(quality_fert=4)),
    ('10 days', grows_in(10)),
])
case('Which fertilizer', 'the setting decides', ['eeee'], FarmDay=5, Give=f'{CAULI}*4,{QFERT}*4,{SPEED}*4', Config={'Farming.FertilizerFirst': 'Speed'}, checks=[
    ('it finishes', done),
    ('Speed-Gro first', fed_with(speed=4)),
])
case('Which fertilizer', 'one kind runs out: the next best', ['eeeeee'], FarmDay=5, Give=f'{CAULI}*6,{QFERT}*2,{FERT}*4', checks=[
    ('it finishes', done),
    ('two with Quality, four with Basic', fed_with(quality_fert=2, fert=4)),
])
case('Which fertilizer', 'Retaining Soil only out of a sprinkler\'s reach', ['eeeee', 'eQeee', 'eeeee'], FarmDay=5, Give=f'{PARSNIP}*20,{RETAIN}*20', checks=[
    ('it finishes', done),
    ('under the six the sprinkler does not reach', fed_at('retaining', '3,0', '4,0', '3,1', '4,1', '3,2', '4,2')),
    ('everything is planted', planted_count(14)),
])
case('Which fertilizer', 'growing crops get what is left', ['eeeuu', 'vv...'], FarmDay=5, Give=f'{CAULI}*3,{FERT}*20', checks=[
    ('it finishes', done),
    ('under the new ones and those not sprouted yet, not the sprouted ones', fed_at('fert', '0,0', '1,0', '2,0', '3,0', '4,0')),
])
case('Which fertilizer', 'planting comes first', ['eee.uuu'], FarmDay=5, Give=f'{CAULI}*3,{FERT}*4', checks=[
    ('it finishes', done),
    ('three for planting, one left for a growing crop', fed_at('fert', '0,0', '1,0', '2,0', '4,0')),
])
case('Which fertilizer', 'Speed-Gro on sprouted crops', ['vvv'], FarmDay=5, Give=f'{SPEED}*5', checks=[
    ('it finishes', done),
    ('under all three', fed_with(speed=3)),
    ('two stay in the backpack', pack(SPEED, -3)),
])
case('Which fertilizer', 'growing crops left alone when switched off', ['uuu'], Give=f'{FERT}*5', Config={'Farming.FertilizeGrowing': 'false'}, checks=[
    ('it finishes', done),
    ('none is used', pack(FERT, 0)),
])

EVERYTHING_OFF = {'Farming.Machines': 'false', 'Farming.FruitTrees': 'false', 'Farming.Gather': 'false', 'Farming.Animals': 'false'}
case('Collecting', 'finished machines', ['a..a..m', '.......', 'a.%....'], checks=[
    ('it finishes', done),
    ('the finished kegs and the crab pot are emptied, the working one is not', none_left('a%')),
    ('three wines and a crab in the backpack', lambda r: None if r['pack'] == {'(O)348': 3, '(O)717': 1} else f"backpack: {r['pack']}"),
    ('it says so', lambda r: None if '4 machines emptied' in r['ended'] else r['ended']),
])
case('Collecting', 'never puts anything in a machine', ['a.a'], Tools='', Give='(O)398*9', checks=[
    ('it finishes', done),
    ('both are emptied', none_left('a')),
    ('all nine grapes are still there', pack('(O)398', 0)),
])
case('Collecting', 'a full tapper', ['.....', '..z..', '.....'], Margin=4, checks=[
    ('it finishes', done),
    ('the maple syrup is in the backpack', count_is('syrup', lambda r: r['pack'].get('(O)725', 0) + r['pack'].get('(O)724', 0), 1)),
    ('the tree and its tapper still stand', lambda r: None if r['after'][1][2] == 'Z' else r['after']),
])
case('Collecting', 'fruit trees, a tea bush and one in a pot', ['.........', '..E...E..', '.........', '.........', '....b...&'], Margin=4, FarmDay=24, checks=[
    ('it finishes', done),
    ('six apricots', pack('(O)634', 6)),
    ('two tea leaves', pack('(O)815', 2)),
    ('the trees still stand', lambda r: None if r['after'][1].count('U') == 2 else r['after']),
    ('nothing is left lying', nothing_dropped),
])
case('Collecting', 'forage and buried spots', ['o..o..d', '.......', '...o...'], checks=[
    ('it finishes', done),
    ('three horseradishes', pack('(O)16', 3)),
    ('the spot is dug up', none_left('od')),
])
case('Collecting', 'the hole a buried thing leaves is not planted', ['ee...', '.....', '....d'], Give=f'{PARSNIP}*9', checks=[
    ('it finishes', done),
    ('the spot is dug up', none_left('d')),
    ('the two tiles of soil are planted, the hole is not', count_is('planted', lambda r: sorted(planted(r)), [(0, 0), (1, 0)])),
    ('seven seeds stay in the backpack', pack(PARSNIP, -2)),
])
case('Collecting', 'the hole is planted if it is in a field', ['.d.'], fields=['0,0,3,1'], Give=f'{PARSNIP}*9', checks=[
    ('it finishes', done),
    ('all three are planted', planted_count(3)),
])
case('Collecting', 'no hoe: the buried spot is left', ['o.d'], Tools='can', checks=[
    ('it finishes', done),
    ('the forage is picked up', none_left('o')),
    ('the spot is still there', still_there('d')),
])
case('Collecting', 'forage in a field, then planted there', ['.o.', 'o..'], fields=['0,0,3,2'], Give=f'{PARSNIP}*6', checks=[
    ('it finishes', done),
    ('both picked up', pack('(O)16', 2)),
    ('all six tiles are planted', planted_count(6)),
])
case('Collecting', 'a full backpack', ['o.a'], FullPack=True, checks=[
    ('it finishes', done),
    ('nothing is changed', unchanged),
    ('it says why', said('the backpack is full')),
])
case('Collecting', 'everything switched off', ['o.a.d..', '.......', '..E..b.', '.......'], Margin=4, Config=EVERYTHING_OFF, checks=[
    ('it finishes', done),
    ('nothing is changed', unchanged),
    ('nothing in the backpack', pack_same),
])
case('Collecting', 'clearing an area leaves them all', ['xo.ax', 'x.d.x'], Clear='0,0,5,2', checks=[
    ('it finishes', cleared),
    ('the weeds are gone', none_left('x')),
    ('the forage, the keg and the spot are left', still_there('oad')),
])
case('Collecting', 'only on your own ground', ['o..o'], Place='Forest', checks=[
    ('it finishes', done),
    ('nothing is picked up', unchanged),
])
case('Collecting', 'with the rest of the work', ['RRuu.o', 'eexx.a', 'uuuu..'], fields=['0,0,4,3'], Give=f'{PARSNIP}*10', checks=[
    ('it finishes', done),
    ('all of it is collected', none_left('Roa')),
    ('everything is planted and watered', all_wet),
    ('the field is full of crops', all_planted('0,0,4,3')),
])


def barn(name, animals_, checks, **options):
    case('Animals', name, ['.'], Animals=animals_, checks=checks, **dict(dict(House='Big Barn', Hay=0, Ticks=9000), **options))


barn('petted and milked', ['White Cow@2,1:ready', 'White Cow@6,2:ready:petted', 'Goat@4,4', 'White Cow@8,1:baby'], Tools='pail', checks=[
    ('it finishes', done),
    ('all four are petted', animals(petted=4)),
    ('both are milked', animals(carrying=0)),
    ('two milk', count_is('milk', lambda r: r['pack'].get('(O)184', 0) + r['pack'].get('(O)186', 0), 2)),
    ('it says so', lambda r: None if '3 petted' in r['ended'] and '2 milked or shorn' in r['ended'] else r['ended']),
])
barn('standing right where the farmer is', ['White Cow@2,1:ready:petted:here', 'White Cow@6,2'], Tools='pail', checks=[
    ('it finishes', done),
    ('it is milked, though the game swings a tile past what is aimed at there', animals(carrying=0)),
    ('one milk', count_is('milk', lambda r: r['pack'].get('(O)184', 0) + r['pack'].get('(O)186', 0), 1)),
])
barn('shorn', ['Sheep@2,1:ready', 'Sheep@6,2:ready'], Tools='shears,pail', checks=[
    ('it finishes', done),
    ('both are petted and shorn', animals(petted=2, carrying=0)),
    ('two wool', pack('(O)440', 2)),
])
barn('no pail', ['White Cow@2,1:ready'], Tools='can', checks=[
    ('it finishes', done),
    ('it is petted', animals(petted=1)),
    ('the milk stays', animals(carrying=1)),
])
barn('hay from the silo', ['White Cow@2,1', 'White Cow@5,2', 'Goat@4,4'], Tools='', Hay=50, checks=[
    ('it finishes', done),
    ('three hay in the trough', count_is('hay', lambda r: r['hayOut'], 3)),
    ('out of the silo', count_is('silo', lambda r: r['silo'], 47)),
    ('none left in the backpack', pack('(O)178', 0)),
])
barn('hay from the backpack', ['White Cow@2,1', 'White Cow@5,2'], Tools='', Give='(O)178*5', checks=[
    ('it finishes', done),
    ('two hay in the trough', count_is('hay', lambda r: r['hayOut'], 2)),
    ('three stay in the backpack', pack('(O)178', -2)),
])
barn('no hay anywhere', ['White Cow@2,1'], Tools='', checks=[
    ('it finishes', done),
    ('it is petted all the same', animals(petted=1)),
    ('no hay appears', count_is('hay', lambda r: r['hayOut'], 0)),
])
barn('in the evening they are not woken', ['White Cow@2,1:ready', 'White Cow@6,2'], Tools='pail', StartTime=2000, checks=[
    ('it finishes', done),
    ('neither is petted', animals(petted=0)),
    ('the milk is taken', animals(carrying=0)),
])
barn('a full barn', [f'White Cow@{2 + i * 2},{1 + i % 3}:ready' for i in range(8)], Tools='pail', Hay=100, Ticks=14000, checks=[
    ('it finishes', done),
    ('all eight are petted and milked', animals(petted=8, carrying=0)),
    ('eight hay in the trough', count_is('hay', lambda r: r['hayOut'], 8)),
])
barn('eggs in a coop', ['White Chicken@2,1', 'White Chicken@4,2'], House='Big Coop', HouseTile='3,5', Tools='can', checks=[
    ('it finishes', done),
    ('both are petted', animals(petted=2)),
    ('no egg is left', count_is('lying', lambda r: r['lying'], 0)),
    ('three eggs in the backpack', pack('(O)176', 3)),
])
CASES[-1]['plot'] = ['W.W', '...', '.W.']
barn('a golden cracker in hand is not fed to them', ['White Cow@2,1'], Tools='', Give='(O)GoldenAnimalCracker', checks=[
    ('it finishes', done),
    ('it is petted', animals(petted=1)),
    ('the cracker stays', pack_same),
])
barn('switched off', ['White Cow@2,1:ready'], Tools='pail', Hay=10, Config={'Farming.Animals': 'false'}, checks=[
    ('it finishes', done),
    ('nothing is done', animals(petted=0, carrying=1)),
    ('no hay is put out', count_is('hay', lambda r: r['hayOut'], 0)),
])
case('Animals', 'out on the farm, and the cat', open_ground(8, 5), Animals=['White Cow@3,2:ready', 'White Chicken@6,1', 'Cat@1,3'], Tools='pail', Fence=True, checks=[
    ('it finishes', done),
    ('all three are petted', animals(petted=3)),
    ('the cow is milked', animals(carrying=0)),
])

case('Chests', 'sprinklers and scarecrows there is a place for', open_ground(7, 6), fields=['0,0,6,6'], Chests=[f'6,0:{QUALITY}*10,{SCARECROW}*5'], Answer=['take'], checks=[
    ('it suggests four sprinklers and a scarecrow', suggested(quality=4, scarecrow=1)),
    ('it finishes', done),
    ('all five are put down', places(5)),
    ('the rest stays in the chest', chest_has('6,0', quality=6, scarecrow=4)),
])
case('Chests', 'some sprinklers in the backpack already', open_ground(7, 6), fields=['0,0,6,6'], Give=f'{QUALITY}*3', Chests=[f'6,0:{QUALITY}*10'], Answer=['take'], checks=[
    ('it suggests the one that is missing', suggested(quality=1)),
    ('it finishes', done),
    ('all four are put down', places(4)),
])
case('Chests', 'a field that has its sprinklers: it does not ask', ['.......', '.Q.....', '.......'], fields=['0,0,3,3'], Chests=[f'6,0:{QUALITY}*10,{SCARECROW}*5'], checks=[
    ('it never asks', asked_times(0)),
    ('it finishes', done),
])
case('Chests', 'sprinklers, and seeds for the ground that is left', open_ground(5, 3), fields=['0,0,3,3'], Chests=[f'4,0:{QUALITY}*2,{PARSNIP}*30'], Answer=['take'], checks=[
    ('one sprinkler and eight seeds', suggested(quality=1, parsnip=8)),
    ('it finishes', done),
    ('eight planted round it', planted_count(8)),
])

# --- The whole farm from one press: other buildings, and gates on the way
def there(name, check):
    """A check on one of the other places, as if it were the scenario's own."""
    def look(r):
        if name not in r['elsewhere']:
            return f"the lab has nothing about {name}: {list(r['elsewhere'])}"
        inside = {k: v for k, v in r['animals'].items() if k.startswith(name + '/')}
        return check({**r, **r['elsewhere'][name], 'animals': inside})
    return look


def went(*places):
    """The farmer was in just these places (in any order)."""
    def check(r):
        if set(r['went']) != set(places):
            return f"it was in {r['went']}; expected {sorted(places)}"
    return check


def went_once(r):
    inside = [p for p in r['went'] if p != 'Farm']
    if len(inside) != len(set(inside)):
        return f"it went into the same building twice: {r['went']}"


def not_said(text):
    def check(r):
        if note(r, text):
            return f"it said: {r['notes']}"
    return check


def has(letters, n):
    return count_is(f"'{letters}' afterwards", lambda r: len(cells(r['after'], letters)), n)


def place(name, plot, tile='', **options):
    where = dict(House=name) if name.split()[0] in ('Big', 'Deluxe', 'Shed', 'Barn', 'Coop') else dict(Place=name)
    return dict(where, Plot=plot, Tile=tile, **options)


def shed(plot, **options):
    return place('Shed', plot, '3,5', **options)


COWS = place('Big Barn', ['.'], '5,7', Animals=['White Cow@2,1:ready', 'White Cow@6,2'])
CHICKENS = place('Big Coop', ['W.W', '...', '.W.'], '3,5', Animals=['White Chicken@2,1', 'White Chicken@4,2'])
MELON_BED = place('Greenhouse', ['eeee', 'eeee'])


def tour(name, plot, others, checks, **options):
    case('Whole farm', name, plot, Elsewhere=others, checks=checks, **dict(dict(Ticks=20000, Hay=20), **options))


tour('everything from one press', ['uuuRR', 'uuuRR'], [COWS, CHICKENS, shed(['a.O', 'a.O']), place('Greenhouse', ['uuRR', 'uuRR']), place('FarmCave', ['o.o'])], Tools='can,hoe,scythe,pail', Alone=True, checks=[
    ('it finishes', done),
    ('the farm: watered and picked', lambda r: all_wet(r) or none_left('R')(r)),
    ('the barn: both petted, one milked, hay out', there('Big Barn', lambda r: animals(petted=2, carrying=0)(r) or count_is('hay', lambda r: r['hayOut'], 2)(r))),
    ('the coop: both petted, no egg left', there('Big Coop', lambda r: animals(petted=2)(r) or count_is('lying', lambda r: r['lying'], 0)(r))),
    ('the shed: both kegs emptied, both pots watered', there('Shed', lambda r: all_wet(r) or none_left('a')(r))),
    ('the greenhouse: watered and picked', there('Greenhouse', lambda r: all_wet(r) or none_left('R')(r))),
    ('the cave: both picked up', there('FarmCave', count_is('lying', lambda r: r['lying'], 0))),
    ('it was in all six, and in each building once', lambda r: went('Farm', 'Big Barn', 'Big Coop', 'Shed', 'Greenhouse', 'FarmCave')(r) or went_once(r)),
])
tour('barn, coop, shed and greenhouse', ['uuRR'], [COWS, CHICKENS, shed(['a.O']), place('Greenhouse', ['uuRR'])], Tools='can,hoe,scythe,pail', checks=[
    ('it finishes', done),
    ('the farm: watered and picked', lambda r: all_wet(r) or none_left('R')(r)),
    ('the barn: both petted, one milked, hay out', there('Big Barn', lambda r: animals(petted=2, carrying=0)(r) or count_is('hay', lambda r: r['hayOut'], 2)(r))),
    ('the coop: both petted, no egg left', there('Big Coop', lambda r: animals(petted=2)(r) or count_is('lying', lambda r: r['lying'], 0)(r))),
    ('the shed: the keg emptied, the pot watered', there('Shed', lambda r: all_wet(r) or none_left('a')(r))),
    ('the greenhouse: watered and picked', there('Greenhouse', lambda r: all_wet(r) or none_left('R')(r))),
    ('in each building once', went_once),
])
tour('a place with nothing to do is not gone to', ['uu'], [place('Big Barn', ['.'], '5,7', Animals=['White Cow@2,1:petted']), shed(['m.C']), place('Greenhouse', ['ww'])], Hay=0, checks=[
    ('it finishes', done),
    ('the plot is watered', all_wet),
    ('it never leaves the farm', went('Farm')),
])
tour('started in the barn', ['uuR'], [COWS, place('Greenhouse', ['uR'])], Tools='can,scythe,pail', StartIn='Big Barn', checks=[
    ('it finishes', done),
    ('the barn is seen to', there('Big Barn', animals(petted=2, carrying=0))),
    ('and the farm', lambda r: all_wet(r) or none_left('R')(r)),
    ('and the greenhouse', there('Greenhouse', lambda r: all_wet(r) or none_left('R')(r))),
])
tour('started in bed', ['uuR'], [place('FarmHouse', ['a.O'], '5,7')], StartIn='bed', checks=[
    ('it finishes (it is never asked about going to sleep)', done),
    ('the house: the keg emptied, the pot watered', there('FarmHouse', lambda r: all_wet(r) or none_left('a')(r))),
    ('and the farm', lambda r: all_wet(r) or none_left('R')(r)),
])
tour('switched off, it does the one place', ['uu'], [COWS], Tools='can,pail', Config={'Farming.WholeFarm': 'false'}, checks=[
    ('it finishes', done),
    ('the plot is watered', all_wet),
    ('it never leaves the farm', went('Farm')),
    ('the barn is as it was', there('Big Barn', animals(petted=0, carrying=1))),
])
tour('switched off, in the barn it does the barn', ['uu'], [COWS], Tools='can,pail', StartIn='Big Barn', Config={'Farming.WholeFarm': 'false'}, checks=[
    ('it finishes', done),
    ('it never leaves the barn', went('Big Barn')),
    ('the plot is as it was', unchanged),
])
tour('clearing an area stays with the area', ['xst'], [COWS], Clear='0,0,3,1', checks=[
    ('it finishes', stopped('Clearing done')),
    ('the area is cleared', none_left(DEBRIS)),
    ('it never leaves the farm', went('Farm')),
    ('the barn is as it was', there('Big Barn', animals(petted=0, carrying=1))),
])
tour('away from the farm it stays where it is', ['.'], [COWS], Place='Forest', Undiggable=True, checks=[
    ('it finishes', done),
    ('it never leaves the forest', went('Forest')),
])
tour('a building that is walled off', ['uu'], [dict(COWS, WalledOff=True), place('Greenhouse', ['uu'])], Tools='can,pail', checks=[
    ('it finishes', done),
    ('it says why the barn was left', lambda r: said("The Big Barn wasn't tended: the way is blocked in Lab Coop Farm" if JOIN else "The Big Barn wasn't tended: the way is blocked in Assist Test Farm")(r)),
    ('the farm and the greenhouse are watered', lambda r: all_wet(r) or there('Greenhouse', all_wet)(r)),
    ('the barn is as it was', there('Big Barn', animals(petted=0, carrying=1))),
])
tour('pots in a shed and next to no water in the can', ['.'], [shed(['O.O.O', '.....', 'O.O.O'])], Tools='can', CanWater=1, checks=[
    ('it finishes', done),
    ('all six are watered', there('Shed', all_wet)),
    ('the can was filled once', count_is('refills', lambda r: r['refills'], 1)),
])
tour('seeds that only grow in the greenhouse', ['ee'], [MELON_BED], Give=f'{MELON}*8', checks=[
    ('it finishes', done),
    ('eight planted in the greenhouse', there('Greenhouse', planted_count(8))),
    ('none outdoors', planted_count(0)),
    ('all of them used', pack(MELON, -8)),
    ('it does not ask for a field', not_said('mark a field')),
])
tour('an animal that comes in after the barn was seen to', ['.'], [COWS, place('Greenhouse', ['uuuu', 'uuuu', 'uuuu'])], Tools='can,pail', StartIn='Big Barn', Act='comein@Greenhouse+10', checks=[
    ('it finishes', done),
    ('all three are petted', there('Big Barn', animals(petted=3))),
])
tour('things out of reach in another place', ['uu'], [place('Greenhouse', ['ffffff', 'fuuuff', 'ffffff', 'uu....'])], checks=[
    ('it finishes', done),
    ('it says where', said("couldn't be reached in the greenhouse")),
])

GARDEN = ['ffffffff', 'fuuuuuRf', 'fuuuuuRf', 'f......f', 'fff{}fff'.format('|f')]
tour('a fenced garden with a gate', GARDEN, [], checks=[
    ('it finishes', done),
    ('the garden is watered and picked', lambda r: all_wet(r) or none_left('R')(r)),
    ('the gate is shut again', has('|', 1)),
    ('nothing was out of reach', not_said("couldn't be reached")),
])
tour('a gate that was open stays open', [row.replace('|', '/') for row in GARDEN], [], checks=[
    ('it finishes', done),
    ('the garden is watered', all_wet),
    ('the gate is as it was', has('/', 1)),
])
tour('a double gate', GARDEN[:-1] + ['fff||fff'], [], checks=[
    ('it finishes', done),
    ('the garden is watered', all_wet),
    ('both halves are shut again', has('|', 2)),
])
tour('a gate in the side of the fence', ['ffffff.', 'fuuuuf.', 'fuuuu|.', 'fuuuuf.', 'ffffff.'], [], checks=[
    ('it finishes', done),
    ('the garden is watered', all_wet),
    ('the gate is shut again', has('|', 1)),
])
tour('animals in a pasture', ['fffffffff', 'f.......f', 'f.......f', 'f.......f', 'f.......f', 'ffff|ffff'], [], Tools='pail', Animals=['White Cow@2,2:ready', 'White Cow@5,3'], checks=[
    ('it finishes', done),
    ('both are petted and one milked', animals(petted=2, carrying=0)),
    ('the gate is shut again', has('|', 1)),
])
tour('a chest behind a gate', ['fffff.eee', 'f.C.f.eee', 'f...f....', 'ff|ff....'], [], Chests=[f'2,1:{PARSNIP}*20'], Answer=['take'], checks=[
    ('it suggests six seeds', suggested(parsnip=6)),
    ('it finishes', done),
    ('six planted', planted_count(6)),
    ('the gate is shut again', has('|', 1)),
])

tour('seeds from a chest in the shed', ['eee', 'eee'], [shed(['.'], Chests=[f'1,0:{PARSNIP}*20'])], Answer=['take'], checks=[
    ('it suggests six seeds', suggested(parsnip=6)),
    ('it asks once', asked_times(1)),
    ('it finishes', done),
    ('six planted on the farm', planted_count(6)),
    ('the rest stays in the chest', chest_has('Shed/1,0', parsnip=14)),
])
tour('one question for the farm and the greenhouse', ['eeee'], [MELON_BED], Chests=[f'1,2:{PARSNIP}*30,{MELON}*3'], Answer=['take'], checks=[
    ('it asks once', asked_times(1)),
    ('it suggests twelve seeds', suggested(parsnip=12)),
    ('it finishes', done),
    ('four planted outdoors', planted_count(4)),
    ('eight in the greenhouse', there('Greenhouse', planted_count(8))),
])
tour('no to the chests, and it still does the rest', ['eeu'], [shed(['.'], Chests=[f'1,0:{PARSNIP}*20']), COWS], Tools='can,pail', Answer=['without'], checks=[
    ('it finishes', done),
    ('nothing is planted', planted_count(0)),
    ('the chest is as it was', chest_has('Shed/1,0', parsnip=20)),
    ('the barn is seen to', there('Big Barn', animals(petted=2))),
])
tour('chests in two other places', ['eee'], [shed(['.'], Chests=[f'1,0:{PARSNIP}*20']), place('Greenhouse', ['.'], Chests=[f'0,0:{CAULI}*5'])], Answer=['tick:Cauliflower Seeds', 'take'], checks=[
    ('it asks once', asked_times(1)),
    ('it finishes', done),
    ('three planted', planted_count(3)),
    ('both chests were opened', opened(2)),
])

for how, act, ends in (('the farming key', 'stop@walk+40', 'Farming stopped'), ('Esc', 'esc@walk+40:5', 'Farming stopped'), ('a menu', 'menu@walk+40', 'Farming stopped: a menu opened'),
                       ('being hurt', 'hurt@walk+40', 'Farming stopped: you were hurt')):
    tour(f'{how} on the way to another place stops it', ['uu'], [COWS], Tools='can,pail', Act=act, checks=[
        ('it stops, and says so', stopped(ends)),
        ('the plot was watered first', all_wet),
        ('the barn is as it was', there('Big Barn', animals(petted=0, carrying=1))),
    ])
tour('the movement keys on the way: it goes on afterwards', ['uu'], [COWS], Tools='can,pail', Act='steer@walk+40:60', checks=[
    ('it finishes', done),
    ('the barn is seen to', there('Big Barn', animals(petted=2, carrying=0))),
])

# (The last one: it has the farmhouse made bigger, and then small again.)
tour('the cellar under the house', ['uu'], [place('Cellar', ['7.8.O'], '3,14')], Tools='can', Alone=True, checks=[
    ('it finishes', done),
    ('the farm is watered', all_wet),
    ('the cellar: the finished cask emptied, the one still ageing left, the pot watered', there('Cellar', lambda r: all_wet(r) or (None if r['after'] == ['9.8.O'] else f"it's {r['after']}"))),
    ('down through the house', went('Farm', 'FarmHouse', 'Cellar')),
])


# ---------------------------------------------------------------- plan, check, list
def label(c):
    return f"{c['group']}: {c['name']}"


def chosen(only):
    """The cases whose name has the text in it (several texts can be given, with | between them)."""
    wanted = [text.strip().lower() for text in only.split('|') if text.strip()]
    cases = [c for c in CASES if not wanted or any(text in label(c).lower() for text in wanted)]
    cases = [c for c in cases if not (PAD and 'Mouse' in c['options']) and not (JOIN and 'Alone' in c['options'])][PART[0]::PART[1]]
    return cases if TIMES == 1 else [dict(c, name=f"{c['name']}, time {n + 1}") for n in range(TIMES) for c in cases]


def plan(name, speed, only, join=False):
    scenarios = []
    for c in chosen(only):
        sc = dict(Name=label(c), Kind='farming', Ticks=8000, Plot=c['plot'], Fields=c['fields'], Tools=BASIC, Verbose=name.startswith('v'))
        sc.update((k, v) for k, v in c['options'].items() if k != 'Alone')
        if PAD:
            sc['Pad'] = True
        scenarios.append(sc)
    path = f'{S}/lab/plans/{name}.json'
    json.dump(dict(Out=f'{S}/lab/out/{name}.jsonl', Trace=f'{S}/lab/out/{name}.trace', Speed=speed, DrawEvery=30, Join='127.0.0.1' if join else '', JoinWait=int(os.environ.get('JOIN_WAIT', 120)), Scenarios=scenarios),
              open(path, 'w'), indent=1)
    if join:
        # The host's copy of the game (which has no Junimotone): it holds the clock in the morning.
        host = dict(Out=f'{S}/lab/out/{name}-host.jsonl', Ready=f'{S}/lab/out/{name}.ready', Speed=speed, DrawEvery=30, Season='spring', Day=5, ClockStop=700,
                    Houses=sorted({c['options']['House'] for c in chosen(only) if 'House' in c['options']} | {e['House'] for c in chosen(only) for e in c['options'].get('Elsewhere', []) if 'House' in e}))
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
            join = JOIN = True
        elif opt == '--times':
            TIMES = int(args.pop(0))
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
