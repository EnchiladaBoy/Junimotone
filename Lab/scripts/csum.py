#!/usr/bin/env python3
"""Crab and barrel runs: one line each."""
import json, sys
for path in sys.argv[1:]:
    for l in open(path):
        r = json.loads(l)
        if 'firstFloorTicks' not in r: continue
        print(f"{r['name'][:58]:58} floors+{r['floors']} firstFloor {r['firstFloorTicks']:5} crabsLeft {r['crabsLeft']} barrels {r['barrelTicks']} left {r['barrelsLeft']} pick {r['pickSwings']} wpn {r['weaponSwings']} energy {r['energyUsed']} hits {r['hits']} lowHP {r['lowestHealth']} | {r['ended']}")
