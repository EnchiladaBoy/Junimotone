#!/usr/bin/env python3
"""Summarise descent results. Usage: dsum.py <out.jsonl>..."""
import json, sys
rows = []
for path in sys.argv[1:]:
    for line in open(path):
        d = json.loads(line)
        if 'name' in d: rows.append(d)
# turn = times the toolbar was turned to another row of the backpack; got = wanted things collected; left = wanted things left behind.
print(f"{'name':34} {'floors':>6} {'f/h':>5} {'hits':>4} {'dmg':>4} {'lowHP':>5} {'die':>3} {'kill':>4} {'rock':>4} {'eat':>3} {'stk':>3} {'gvu':>3} {'turn':>4} {'got':>4} {'left':>4} {'lad':>7}  ended")
for d in rows:
    print(f"{d['name'][:34]:34} {d['startFloor']:>3}+{d['floors']:<3}{d['floorsPerHour']:>5} {d['hits']:>4} {d['damageTaken']:>4} {d['lowestHealth']:>5} {d['deaths']:>3} {d['kills']:>4} {d['rocksBroken']:>4} {d['foodEaten']:>3} {d['stuck']:>3} {d['goalsGivenUp']:>3} {d.get('rowTurns', '-'):>4} {d.get('collected', '-'):>4} {d.get('leftBehind', '-'):>4} {str(d['ladderRight'])+'/'+str(d['ladderWrong']):>7}  {d['ended'][:60]}")
