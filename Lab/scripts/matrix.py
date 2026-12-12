#!/usr/bin/env python3
"""Run a set of lab scenarios across several copies of the game at once.
Usage: matrix.py <name> <scenarios.json> [workers] [speed]
  scenarios.json: {"Config": {...}, "TraceHits": n, "Scenarios": [...]}   (the same shape as a lab plan)
Writes out/<name>.jsonl (one line per scenario) and out/<name>.trace."""
import json, os, subprocess, sys, time, shutil
S = os.environ.get('JUNIMOTONE_LAB', os.path.expanduser('~/junimotone-lab'))
name, src = sys.argv[1], sys.argv[2]
workers = int(sys.argv[3]) if len(sys.argv) > 3 else 8
speed = int(sys.argv[4]) if len(sys.argv) > 4 else 10
plan = json.load(open(src))
scen = plan['Scenarios']
workers = max(1, min(workers, len(scen)))
subprocess.run([f'{S}/lab/stop.sh'])
# Deal the scenarios out so each worker gets a similar load (longest first).
order = sorted(range(len(scen)), key=lambda i: -scen[i].get('Ticks', 3600))
load = [0] * workers; parts = [[] for _ in range(workers)]
for i in order:
    w = load.index(min(load)); parts[w].append(i); load[w] += scen[i].get('Ticks', 3600) + 300
procs = []
for w in range(workers):
    home = f'{S}/lab/home-{w}'
    shutil.rmtree(f'{home}/.config/StardewValley/Saves', ignore_errors=True)
    os.makedirs(home, exist_ok=True)
    p = dict(plan); p['Scenarios'] = [scen[i] for i in sorted(parts[w])]
    p['Out'] = f'{S}/lab/out/{name}.{w}.jsonl'; p['Trace'] = f'{S}/lab/out/{name}.{w}.trace'
    p['Speed'] = speed; p.setdefault('DrawEvery', 60)
    for f in (p['Out'], p['Trace']):
        if os.path.exists(f): os.remove(f)
    pf = f'{S}/lab/out/{name}.{w}.plan.json'; json.dump(p, open(pf, 'w'))
    disp = f':{100 + w}'
    if subprocess.run(['pgrep', '-f', f'Xvfb {disp} '], capture_output=True).returncode != 0:
        subprocess.Popen(['Xvfb', disp, '-screen', '0', '1280x720x24', '-nolisten', 'tcp'], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, start_new_session=True)
        time.sleep(0.5)
    env = dict(os.environ, ASSIST_LAB_PLAN=pf, DISPLAY=disp, HOME=home, XDG_CONFIG_HOME=f'{home}/.config', XDG_DATA_HOME=f'{home}/.local/share',
               LIBGL_ALWAYS_SOFTWARE='1', ALSOFT_DRIVERS='null', SDL_AUDIODRIVER='dummy', DOTNET_ROOT=f'{S}/dotnet6')
    budget = 120 + int(load[w] * 0.02 * 10 / speed) + 60
    log = open(f'{S}/lab/out/{name}.{w}.log', 'w')
    tail = subprocess.Popen(['tail', '-f', '/dev/null'], stdout=subprocess.PIPE)
    procs.append((subprocess.Popen(['timeout', '-k', '5', str(budget), f'{S}/dotnet6/dotnet', 'StardewModdingAPI.dll'], cwd=f'{S}/lab/game', env=env, stdin=tail.stdout, stdout=log, stderr=subprocess.STDOUT), tail))
    time.sleep(4 if w == 0 else 1.5)   # the first copy writes the mod's settings file; the rest then only read it
for p, tail in procs:
    p.wait(); tail.kill()
done = {}
with open(f'{S}/lab/out/{name}.trace', 'w') as tr:
    for w in range(workers):
        f = f'{S}/lab/out/{name}.{w}.jsonl'
        if os.path.exists(f):
            for l in open(f):
                d = json.loads(l)
                if 'name' in d: done[d['name']] = l
        t = f'{S}/lab/out/{name}.{w}.trace'
        if os.path.exists(t): tr.write(open(t).read())
with open(f'{S}/lab/out/{name}.jsonl', 'w') as out:
    for s in scen:
        if s['Name'] in done: out.write(done[s['Name']])
missing = [s['Name'] for s in scen if s['Name'] not in done]
print(f'{len(done)}/{len(scen)} scenarios finished' + (f'; MISSING: {missing}' if missing else ''))
