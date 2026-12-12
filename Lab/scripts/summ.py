#!/usr/bin/env python3
"""summ.py <name>... : one line per result file: fights, minutes, body hits, shots landed, other, fights with neither."""
import json, sys, collections
import os
S=os.environ.get('JUNIMOTONE_LAB', os.path.expanduser('~/junimotone-lab'))
for n in sys.argv[1:]:
    try: rows=[json.loads(l) for l in open(f'{S}/lab/out/{n}.jsonl')]
    except FileNotFoundError: print(f'{n:16} missing'); continue
    t=sum(r['contactHits'] for r in rows); s=sum(r['shotHits'] for r in rows); o=sum(r['otherHits'] for r in rows)
    clean=sum(1 for r in rows if r['contactHits']+r['shotHits']==0)
    ticks=sum(r['ticks'] for r in rows)
    st=collections.Counter()
    for r in rows:
        for k,v in r['byState'].items(): st[k]+=v
    other_by=collections.Counter()
    for r in rows:
        if r['otherHits']: other_by[r['monster']]+=r['otherHits']
    print(f"{n:16} fights {len(rows):3}  minutes {ticks/3600:5.1f}  body {t:3}  shots {s:3}  other {o:3} {dict(other_by)}  no-body-or-shot {clean}/{len(rows)}  kills {sum(r['kills'] for r in rows)} blocks {sum(r['blocks'] for r in rows)} swats {sum(r['shotsSwatted'] for r in rows)}")
