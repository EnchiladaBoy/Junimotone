#!/usr/bin/env python3
"""Barrel runs: swings per barrel and the ticks between them, from the trace. Usage: bsum.py <name>"""
import re, json, sys
import os
S=os.environ.get('JUNIMOTONE_LAB', os.path.expanduser('~/junimotone-lab'))+'/lab/out/'
run=sys.argv[1]
res={}
for l in open(S+run+'.jsonl'):
    r=json.loads(l)
    if 'name' in r: res[r['name']]=r
name=None; stats={}
for line in open(S+run+'.trace'):
    m=re.match(r'===== (.*) =====', line)
    if m: name=m.group(1); stats[name]={}; continue
    m=re.match(r't(\d+) (weapon|pickaxe) at (Barrel|Weed) at \{X:(\d+) Y:(\d+)\} from \{X:(\d+) Y:(\d+)\}', line)
    if m and name:
        t=int(m.group(1)); key=(m.group(3),m.group(4),m.group(5)); d=(int(m.group(4))-int(m.group(6)), int(m.group(5))-int(m.group(7)))
        stats[name].setdefault(key, dict(tool=m.group(2), ticks=[], side=d))['ticks'].append(t)
for name, bs in stats.items():
    r=res.get(name, {})
    for kind in ('Barrel','Weed'):
        sel=[b for k,b in bs.items() if k[0]==kind]
        if not sel: continue
        swings=[len(b['ticks']) for b in sel]
        gap=sorted(b['ticks'][i+1]-b['ticks'][i] for b in sel for i in range(len(b['ticks'])-1))
        sides={}
        for b in sel: sides.setdefault(str(b['side']), []).append(len(b['ticks']))
        print(f"{name.split('+')[0]:12} {kind:6} tool {sorted({b['tool'] for b in sel})} worked {len(sel):2} swings each {swings} gaps {gap[:1]}..{gap[-1:]} by side {sides}")
    print(f"{'':12} energy {r.get('energyUsed')} barrelsLeft {r.get('barrelsLeft')} barrelTicks {r.get('barrelTicks')} ended {r.get('ended')}")
