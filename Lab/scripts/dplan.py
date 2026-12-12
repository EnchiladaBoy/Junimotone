#!/usr/bin/env python3
"""Write a lab plan of mine descents. Usage: dplan.py <name> <ticks> <spec>...   spec = gear@floor[#seed][+Setting=value...]"""
import json, sys
import os
S = os.environ.get('JUNIMOTONE_LAB', os.path.expanduser('~/junimotone-lab'))
GEAR = {
    'basic': dict(Weapon='(W)0', Pickaxe='(T)Pickaxe', MaxHealth=100, MaxEnergy=270),
    'mid':   dict(Weapon='(W)10', Pickaxe='(T)SteelPickaxe', MaxHealth=125, MaxEnergy=270),
    'top':   dict(Weapon='(W)4', Pickaxe='(T)IridiumPickaxe', MaxHealth=150, MaxEnergy=304),
    # The mid set with another kind of weapon, or none: for what breaks a barrel fastest.
    'club':   dict(Weapon='(W)26', Pickaxe='(T)SteelPickaxe', MaxHealth=125, MaxEnergy=270),
    'dagger': dict(Weapon='(W)17', Pickaxe='(T)SteelPickaxe', MaxHealth=125, MaxEnergy=270),
    'bare':   dict(Weapon='', Pickaxe='(T)SteelPickaxe', MaxHealth=125, MaxEnergy=270),
}
# Options before the name: --join (run on a farmhand's game, against the lab's host copy), --speed N
args = sys.argv[1:]
join, speed = '', 8
while args and args[0].startswith('--'):
    opt = args.pop(0)
    if opt == '--join': join = '127.0.0.1'
    elif opt == '--speed': speed = int(args.pop(0))
name, ticks, specs = args[0], int(args[1]), args[2:]
verbose = name.startswith('v')
scenarios = []
for spec in specs:
    parts = spec.split('+')
    head, settings = parts[0], dict(p.split('=', 1) for p in parts[1:])
    seed = 1
    if '#' in head:
        head, seed = head.split('#'); seed = int(seed)
    gear, floor = head.split('@')
    sc = dict(Name=f'{gear}@{floor}#{seed}' + ''.join('+' + p for p in parts[1:]), Kind='descent', MineLevel=int(floor), Ticks=ticks, Seed=seed,
              Pack='(O)403*10,(O)196*10', Verbose=verbose, **GEAR[gear])
    lab = {k[4:]: settings.pop(k) for k in list(settings) if k.startswith('Lab.')}
    for k, v in lab.items():
        sc[k] = True if v == 'true' else False if v == 'false' else int(v) if v.lstrip('-').isdigit() else v
    sc['Config'] = settings
    scenarios.append(sc)
plan = dict(Out=f'{S}/lab/out/{name}.jsonl', Trace=f'{S}/lab/out/{name}.trace', Speed=speed, DrawEvery=30, Join=join, Scenarios=scenarios)
if join:
    # The host copy: holds the clock in the morning so the time of day never ends a run.
    host = dict(Out=f'{S}/lab/out/{name}-host.jsonl', Ready=f'{S}/lab/out/{name}.ready', Speed=speed, DrawEvery=30, Season='spring', Day=5, ClockStop=700)
    # Rock crabs are the host's to place (it owns the monsters): it does so on the first scenario's floor.
    first = scenarios[0]
    if first.get('Crabs'):
        host.update(CrabFloor=first['MineLevel'], Crabs=first['Crabs'], CrabsWait=first.get('CrabsWait', True))
    json.dump(host, open(f'{S}/lab/plans/{name}-host.json', 'w'), indent=1)
json.dump(plan, open(f'{S}/lab/plans/{name}.json', 'w'), indent=1)
print(f'{S}/lab/plans/{name}.json')
