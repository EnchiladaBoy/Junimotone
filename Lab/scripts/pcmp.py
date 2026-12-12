#!/usr/bin/env python3
"""Compare the farmhand's list of where everyone is with where the host says they really are.
Usage: pcmp.py <farmhand.jsonl> <host.jsonl> [-v]"""
import json, sys, collections
farm = [json.loads(l) for l in open(sys.argv[1]) if l.strip()]
host = {}
for l in open(sys.argv[2]):
    d = json.loads(l); host[d['time']] = d
verbose = '-v' in sys.argv
tot = collections.Counter(); by = collections.defaultdict(collections.Counter); bad = []
for f in farm:
    if f.get('kind') != 'watch' or f['time'] not in host: continue
    h = host[f['time']]; names = f['names']
    nm = lambda loc: names.get(loc, loc)
    sc = by[f['name']]
    for who, (place, detail, est, shown) in f['people'].items():
        if who not in h['people']: sc['not on host'] += 1; continue
        loc, heading, invisible, social, key = h['people'][who]
        real = 'Away' if invisible else nm(loc)
        way = 'On the way to '
        if not est:
            k = 'live right' if place == real else 'live WRONG'
        elif place == real: k = 'guess right'
        elif place.startswith(way) and heading and nm(heading) == place[len(way):]: k = 'guess right (walking)'
        elif place.startswith(way) and real in (place[len(way):], detail.replace('By schedule, from ', '')): k = 'guess close'
        elif heading and nm(heading) == place: k = 'guess close'
        else: k = 'guess WRONG'
        sc[k] += 1; tot[k] += 1
        if 'WRONG' in k: bad.append(f"{f['time']} [{f['name']}] {who}: listed '{place}' ({detail}); really {real}{' -> ' + nm(heading) if heading else ''}")
    for who, (loc, heading, invisible, social, key) in h['people'].items():
        if social and who not in f['people'] and who not in ('Dwarf', 'Krobus'):
            sc['MISSING'] += 1; tot['MISSING'] += 1; bad.append(f"{f['time']} [{f['name']}] {who} missing from the list; really {nm(loc)}")
    for who, place in f['players'].items():
        real = h['farmers'].get(who)
        k = 'player right' if real and (nm(real) == place or place in ('The farmhouse',) and real.startswith('FarmHouse')) else 'player WRONG'
        sc[k] += 1; tot[k] += 1
        if 'WRONG' in k: bad.append(f"{f['time']} player {who}: listed '{place}'; really {real}")
for name, sc in by.items(): print(f"{name:10s}", dict(sc))
print('TOTAL     ', dict(tot))
ms = [f['ms'] for f in farm if f.get('kind') == 'watch']
if ms: print(f"list took: first {ms[0]} ms, then median {sorted(ms[1:])[len(ms[1:])//2] if len(ms) > 1 else 0} ms, worst {max(ms[1:]) if len(ms) > 1 else 0} ms")
for b in bad[: (400 if verbose else 25)]: print('  ', b)
