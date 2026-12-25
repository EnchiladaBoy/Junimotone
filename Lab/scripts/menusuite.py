#!/usr/bin/env python3
"""The in-game menu suite: the mod's menu worked with the lab display's real pointer and keys, and measured.

    menusuite.py plan  [--only text] [--part i/n] <name>   write the lab plan; print a line for the game to run
    menusuite.py check [--only text] [--part i/n] <name>   read the lab's results; pass or fail per case; exit 1 if any fail
    menusuite.py list                                      the cases and their steps

menu-suite.sh runs the lot. A case is a list of steps, "what:arg", made one after the other; an "expect" step
compares something with what it should be. What each step does is in Lab/Menus.cs (MakeMenuStep).
"""
import json, os, sys

S = os.environ.get('JUNIMOTONE_LAB', os.path.expanduser('~/junimotone-lab'))
CASES = []

# Settings a case changes are put back to these before every case.
CONFIG = {'AutoFishing': 'true', 'FishingMode': 'Auto', 'CombatAssist': 'true', 'CombatMode': 'Auto', 'PeopleOrder': 'Name'}


def case(group, name, *steps, title=False, **options):
    CASES.append(dict(name=f'{group}: {name}', steps=list(steps), title=title, options=options))


# A journal with a bit of everything in it: ready, to be fetched, to be bought, for later, the player's own, and done.
JOURNAL = ['date spring 5', 'deliver Jodi (O)190*1 title=Cauliflower pay=350 days=2', 'npc Jodi Town<BusStop+6,3', 'chest Farm+5,4 (O)190*4', 'greet Lewis Robin Pierre', 'collect Clint (O)378*20 title=A_Gathering_With_Quite_A_Long_Name',
           'slay Dust_Spirit*10 Clint title=Dusty', 'go Beach title=Outing', 'riddle', 'quest 102', 'quest 14', 'order Willy', 'order Emily', 'finished 300']

# ---------------------------------------------------------------- how it's laid out
SCREENS = ['1280x720', '1366x768', '1440x900', '1512x945', '1728x1080', '1920x1080', '2560x1440', '1024x768', '1024x576', '853x480', '640x720']
for screen in SCREENS:
    case('Layout', f'every page on a screen of {screen}', 'open:overview', f'fit:{screen}', Set=JOURNAL)
    case('Layout', f'the Custom pages on a screen of {screen}', 'open:overview', 'set:FishingMode=Custom', 'set:CombatMode=Custom', f'fit:{screen}')
for scale in (0.75, 1.25, 1.5):
    case('Layout', f'every page with the game\'s UI at {scale:.0%}', 'open:overview', f'audit:{scale:.0%}', UiScale=scale, Set=JOURNAL)
case('Layout', 'the title screen\'s pages', 'press:F7', 'expect:menu=AssistMenu', 'audit:title', 'shot:menu-title', 'press:Escape', 'expect:menu=none', title=True)
for screen in ('853x480', '1920x1080'):
    case('Layout', f'the title screen\'s pages on a screen of {screen}', 'press:F7', f'fit:{screen}', 'press:Escape', title=True)

# ---------------------------------------------------------------- opening and closing
case('Opening', 'F7 opens the overview, and closes it', 'press:F7', 'expect:page=overview', 'press:F7', 'expect:menu=none')
case('Opening', 'Esc closes it', 'press:F7', 'expect:menu=AssistMenu', 'press:Escape', 'expect:menu=none')
case('Opening', 'the red cross closes it', 'press:F7', 'clickclose', 'expect:menu=none')
case('Opening', 'F6 opens the People page, goes to it, and closes it',
     'press:F6', 'expect:page=people', 'press:F6', 'expect:menu=none', 'press:F7', 'press:F6', 'expect:page=people', 'press:F6', 'expect:menu=none')
case('Opening', 'on the title screen', 'press:F7', 'expect:menu=AssistMenu', 'expect:page=overview', 'clickpage:fishing', 'expect:page=fishing',
     'click:Auto-fishing', 'expect:AutoFishing=False', 'click:Auto-fishing', 'expect:AutoFishing=True', 'press:Escape', 'expect:menu=none', title=True)

# ---------------------------------------------------------------- the pointer
case('Pointer', 'each page by its name', *[step for page in ('fishing', 'combat', 'mining', 'farming', 'foraging', 'festivals', 'home', 'quests', 'items', 'people', 'controls', 'overview')
                                          for step in (f'clickpage:{page}', f'expect:page={page}')], before=['open:overview'])
case('Pointer', 'a tick box, on the box and on its name', 'open:farming', 'set:Farming.Water=true', 'click:Water', 'expect:Farming.Water=False',
     'click:Water#line', 'expect:Farming.Water=True')
case('Pointer', 'a tick box that\'s switched off by another', 'open:farming', 'set:Farming.Harvest=false', 'set:Farming.LeaveFlowers=false',
     'click:Leave flowers', 'expect:Farming.LeaveFlowers=False', 'click:Pick what\'s ripe', 'click:Leave flowers', 'expect:Farming.LeaveFlowers=True', 'set:Farming.LeaveFlowers=false')
case('Pointer', 'a choice between two', 'open:mining', 'set:Mining.EachFloor=GoDown', 'click:On each floor#p1', 'expect:Mining.EachFloor=ClearIt',
     'click:On each floor#p1', 'expect:Mining.EachFloor=ClearIt', 'click:On each floor#p0', 'expect:Mining.EachFloor=GoDown')
case('Pointer', 'a choice with arrows', 'open:farming', 'set:Farming.FertilizerFirst=Best', 'click:Which kind first#p2', 'expect:Farming.FertilizerFirst=Quality',
     'click:Which kind first#p1', 'expect:Farming.FertilizerFirst=Speed', 'click:Which kind first#p0', 'expect:Farming.FertilizerFirst=Quality',
     'click:Which kind first#p0', 'click:Which kind first#p0', 'expect:Farming.FertilizerFirst=Best')
case('Pointer', 'Custom shows its settings, Auto puts them away', 'open:fishing', 'expect:row Reel it in=False', 'click:Mode#p1', 'expect:FishingMode=Custom',
     'expect:row Reel it in=True', 'set:AutoReel=true', 'click:Reel it in', 'expect:AutoReel=False', 'click:Reel it in', 'expect:AutoReel=True', 'click:Mode#p0', 'expect:row Reel it in=False')
case('Pointer', 'a slider, clicked and dragged', 'open:home', 'set:Home.SpareMinutes=30', 'click:Time to spare#t100', 'expect:Home.SpareMinutes=240',
     'click:Time to spare#t0', 'expect:Home.SpareMinutes=10', 'point:Time to spare#t0', 'down', 'point:Time to spare#t100', 'wait:12', 'up', 'expect:Home.SpareMinutes=240', 'set:Home.SpareMinutes=30')
case('Pointer', 'a click on a slider\'s name changes nothing', 'open:home', 'set:Home.SpareMinutes=30', 'click:Time to spare#line', 'expect:Home.SpareMinutes=30')
case('Pointer', 'the overview\'s switches, and its lines', 'open:overview', 'click:Fishing', 'expect:AutoFishing=False', 'expect:page=overview', 'click:Fishing', 'expect:AutoFishing=True',
     'click:Combat#line', 'expect:page=combat', 'show:overview', 'click:Farm chores#line', 'expect:page=farming', 'show:overview', 'click:Quests#line', 'expect:page=quests')
case('Pointer', 'Start on the overview starts the farm chores', 'open:overview', 'click:Farm chores', 'expect:menu=none', 'press:F7', 'expect:farming=False')
case('Pointer', 'the wheel scrolls to both ends', 'open:farming', 'point:Start farming', 'wheel:60', 'wait:20', 'expect:bottom=True', 'wheel:-60', 'wait:20', 'expect:top=0')
case('Pointer', 'the scroll bar, dragged', 'open:farming', 'pointbar:0', 'down', 'pointbar:100', 'wait:12', 'up', 'expect:bottom=True', 'pointbar:100', 'down', 'pointbar:0', 'wait:12', 'up', 'expect:top=0')
case('Pointer', 'the scroll bar, clicked', 'open:farming', 'pointbar:100', 'down', 'up', 'expect:bottom=True', 'pointbar:0', 'down', 'up', 'expect:top=0')
case('Pointer', 'a page stays where it was scrolled to', 'open:farming', 'pointbar:100', 'down', 'up', 'expect:bottom=True', 'clickpage:home', 'expect:top=0', 'clickpage:farming', 'expect:bottom=True')
case('Pointer', 'with the game\'s UI at 125%', 'open:farming', 'set:Farming.Water=true', 'click:Water', 'expect:Farming.Water=False', 'click:Water', 'expect:Farming.Water=True',
     'clickpage:mining', 'expect:page=mining', 'clickclose', 'expect:menu=none', UiScale=1.25)
case('Pointer', 'with the game\'s UI at 75%', 'open:farming', 'set:Farming.Water=true', 'click:Water', 'expect:Farming.Water=False', 'click:Water', 'expect:Farming.Water=True',
     'clickpage:mining', 'expect:page=mining', 'clickclose', 'expect:menu=none', UiScale=0.75)
case('Pointer', 'Mark a field closes the menu and starts marking', 'open:farming', 'click:Mark a field', 'expect:menu=none', 'press:Escape')

# ---------------------------------------------------------------- keys
case('Keys', 'a new key', 'open:controls', 'click:Find items', 'expect:listening=True', 'press:F11', 'expect:listening=False', 'expect:ItemsKey=F11',
     'press:F11', 'expect:page=items', 'press:F11', 'expect:menu=none', 'press:F11', 'expect:page=items')
case('Keys', 'Esc leaves the key as it was, and the menu open', 'open:controls', 'click:Farm chores start/stop', 'expect:listening=True', 'press:Escape',
     'expect:listening=False', 'expect:FarmKey=F10', 'expect:menu=AssistMenu')
case('Keys', 'a click leaves the key as it was', 'open:controls', 'click:Farm chores start/stop', 'expect:listening=True', 'down', 'up', 'expect:listening=False', 'expect:FarmKey=F10')
case('Keys', 'a key that\'s taken is refused', 'open:controls', 'click:Farm chores start/stop', 'press:F8', 'expect:listening=True', 'expect:FarmKey=F10', 'expect:AutoFishing=True',
     'shot:menu-taken', 'press:Escape', 'expect:FarmKey=F10')
case('Keys', 'the same key again is fine', 'open:controls', 'click:Farm chores start/stop', 'press:F10', 'expect:listening=False', 'expect:FarmKey=F10', 'expect:farming=False')

# ---------------------------------------------------------------- finding items, people
case('Lists', 'typing looks an item up, and keys typed do nothing else', 'open:items', 'click:Find an item', 'expect:typing=True', 'type:parsnip', 'expect:row Parsnip=True',
     'expect:menu=AssistMenu', 'press:Escape', 'expect:typing=False', 'expect:menu=AssistMenu', 'shot:menu-parsnip', 'press:Escape', 'expect:menu=none')
case('Lists', 'every place an item can be got from, and back', 'open:items', 'click:Find an item', 'type:parsnip', 'press:Escape', 'click:Parsnip Seeds#0', 'expect:menu=SourceMenu', 'shot:menu-places',
     'press:Escape', 'wait:20', 'expect:page=items', 'expect:row Parsnip Seeds=True')
case('Lists', 'the quests: a line for each, and every place one can be got from', 'open:quests', 'wait:40', 'expect:row Cauliflower=True', 'expect:row Introductions=True', 'expect:row Lab riddle=True', 'expect:row Outing=True', 'expect:row Lab finished=True', 'shot:menu-quests',
     'click:Cauliflower#0', 'expect:menu=SourceMenu', 'press:Escape', 'wait:20', 'expect:page=quests', 'expect:row Cauliflower=True', Set=JOURNAL)
case('Lists', 'Do it closes the menu and sets off', 'open:quests', 'wait:40', 'click:Outing', 'expect:menu=none', 'expect:quests=True', 'press:Escape', 'wait:20', 'expect:quests=False', Set=JOURNAL)
case('Lists', 'Do my quests asks first, and Esc to that starts nothing', 'open:quests', 'wait:40', 'click:Do my quests', 'wait:60', 'expect:menu=QuestAskMenu', 'shot:menu-quest-ask', 'press:Escape', 'wait:20', 'expect:menu=none', 'expect:quests=False',
     Set=['date spring 5', 'deliver Jodi (O)190*1 title=Cauliflower pay=350', 'npc Jodi Town<BusStop+6,3', 'chest Farm+5,4 (O)190*4'])
case('Lists', 'an empty journal', 'open:quests', 'wait:20', 'expect:row Do my quests=True', 'shot:menu-quests-none')
case('Lists', 'people as a farmhand sees them, by schedule', 'farmhand:on', 'open:people', 'wait:90', 'shot:menu-farmhand', 'audit:farmhand', 'fit:853x480', 'fit:1920x1080')
case('Lists', 'people by place', 'open:people', 'click:Order#p1', 'expect:PeopleOrder=Place', 'click:Order#p0', 'expect:PeopleOrder=Name')
case('Lists', 'the list of people stays put while it keeps itself up to date', 'open:people', 'pointbar:100', 'down', 'up', 'expect:bottom=True', 'wait:150', 'expect:bottom=True')

# ---------------------------------------------------------------- a controller
case('Controller', 'comes to everything on every page', 'pads:on', 'open:overview', 'walkpad', Set=JOURNAL)
case('Controller', 'comes to everything, the Custom pages too, on a small screen', 'set:FishingMode=Custom', 'set:CombatMode=Custom', 'pads:on', 'open:overview', 'walkpad', UiScale=1.5, Set=JOURNAL)
case('Controller', 'A ticks and starts', 'pads:on', 'open:overview', 'expect:on=Fishing', 'pad:a', 'expect:AutoFishing=False', 'pad:a', 'expect:AutoFishing=True',
     'pad:left', 'expect:on=Fishing#0', 'pad:a', 'expect:page=fishing')
case('Controller', 'left and right change a value', 'pads:on', 'open:home', 'set:Home.SpareMinutes=30', 'expect:on=Go home now', 'pad:down', 'expect:on=Take me home before 2:00am', 'pad:down', 'expect:on=Time to spare',
     'pad:right', 'expect:Home.SpareMinutes=40', 'pad:left left', 'expect:Home.SpareMinutes=20', 'expect:on=Time to spare', 'pad:a', 'expect:Home.SpareMinutes=20', 'set:Home.SpareMinutes=30')
case('Controller', 'a choice', 'pads:on', 'open:fishing', 'pad:down', 'expect:on=Mode', 'pad:right', 'expect:FishingMode=Custom', 'pad:left', 'expect:FishingMode=Auto', 'pad:a', 'expect:FishingMode=Custom', 'pad:a', 'expect:FishingMode=Auto')
case('Controller', 'left goes to the pages, right comes back', 'pads:on', 'open:fishing', 'expect:on=Auto-fishing', 'pad:left', 'expect:on=page fishing', 'pad:down', 'expect:page=combat', 'pad:up up', 'expect:page=overview',
     'pad:right', 'expect:on=Fishing')
case('Controller', 'the shoulder buttons turn the pages', 'pads:on', 'open:overview', 'pad:rb', 'expect:page=fishing', 'expect:on=Auto-fishing', 'pad:lb lb', 'expect:page=test-festivals', 'pad:rb', 'expect:page=overview')
case('Controller', 'up from the top is the red cross', 'pads:on', 'open:fishing', 'pad:up', 'expect:on=close', 'pad:down', 'expect:on=Auto-fishing', 'pad:up', 'pad:a', 'expect:menu=none')
case('Controller', 'goes on from where the pointer was moved to', 'pads:on', 'open:farming', 'point:Water', 'pad:down', 'expect:on=Pick what\'s ripe')
case('Controller', 'on the title screen', 'pads:on', 'press:F7', 'expect:on=Fishing', 'pad:a', 'expect:AutoFishing=False', 'pad:a', 'expect:AutoFishing=True', 'walkpad', 'pads:off', 'press:Escape', title=True)


def chosen(only, part):
    i, n = part
    picked = [c for c in CASES if not only or any(text in c['name'] for text in only.split('|'))]
    return [c for k, c in enumerate(picked) if k % n == i]


def paths(name, part):
    run = name if part == (0, 1) else f'{name}-{part[0] + 1}'
    return run, f'{S}/lab/plans/{run}.json', f'{S}/lab/out/{run}.jsonl'


def main():
    args = sys.argv[1:]
    if not args or args[0] not in ('plan', 'check', 'list'):
        sys.exit(__doc__)
    verb, args = args[0], args[1:]
    only, part = '', (0, 1)
    while args and args[0].startswith('--'):
        opt = args.pop(0)
        if opt == '--only':
            only = args.pop(0)
        elif opt == '--part':
            i, n = args.pop(0).split('/')
            part = (int(i) - 1, int(n))
        else:
            sys.exit(f'What is {opt}?')
    cases = chosen(only, part)
    if verb == 'list':
        for c in cases:
            print(c['name'] + '\n    ' + '; '.join(c['steps']))
        return
    if not cases:
        sys.exit(f'No case has "{only}" in its name')
    run, plan, out = paths(args[0] if args else 'menu', part)
    if verb == 'plan':
        def scenario(c):
            options = dict(c['options'])
            return dict(Name=c['name'], Kind='menu', Steps=options.pop('before', []) + c['steps'], **options)
        # (The lab leaves only once it has had a scenario in the save.)
        inside = [scenario(c) for c in cases if not c['title']] or [dict(Name='(nothing)', Kind='menu', Steps=['wait:1'])]
        json.dump(dict(Out=out, Speed=8, DrawEvery=30, Config=CONFIG, Scenarios=inside, Title=[scenario(c) for c in cases if c['title']]), open(plan, 'w'), indent=1)
        print(run, plan, sep='\t')
        return
    results = {}
    if os.path.exists(out):
        for line in open(out):
            r = json.loads(line)
            if 'name' in r:
                results[r['name']] = r
    failed = checks = 0
    for c in cases:
        r = results.get(c['name'])
        checks += r['measured'] if r else 0
        if r is None:
            failed += 1
            print(f"FAIL {c['name']}\n     the game gave no result for it")
        elif r['wrong']:
            failed += 1
            print(f"FAIL {c['name']}\n     " + '\n     '.join(r['wrong'][:40]))
        else:
            print(f"pass {c['name']} ({r['measured']})")
    print(f"\n{len(cases) - failed} checks passed, {failed} failed, in {len(cases)} cases. ({checks} things measured or compared)")
    sys.exit(1 if failed else 0)


main()
