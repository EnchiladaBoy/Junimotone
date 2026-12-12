#!/usr/bin/env python3
"""
Write the game's dependency list for running on the system's .NET runtime: the Windows install lists its
own bundled runtime ("runtimepack" entries), which the lab copy doesn't have.
Usage: fixdeps.py "<real game folder>/Stardew Valley.deps.json" <lab game folder>
"""
import json
import os
import sys

source, target = sys.argv[1], sys.argv[2]
deps = json.load(open(source))
for libs in deps['targets'].values():
    for lib in list(libs):
        if lib.startswith('runtimepack.'):
            del libs[lib]
            continue
        wanted = libs[lib].get('dependencies', {})
        for name in list(wanted):
            if name.startswith('runtimepack.'):
                del wanted[name]
for lib in list(deps['libraries']):
    if lib.startswith('runtimepack.'):
        del deps['libraries'][lib]
text = json.dumps(deps, indent=2)
for name in ('Stardew Valley.deps.json', 'StardewModdingAPI.deps.json'):
    with open(os.path.join(target, name), 'w') as f:
        f.write(text)
