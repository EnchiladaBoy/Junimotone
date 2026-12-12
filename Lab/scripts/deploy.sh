#!/bin/bash
# Copy the lab driver and a build of the mod into the lab copy of the game.
# Usage: deploy.sh [path-to-Junimotone.dll]   (default: the project's Release build)
S=/tmp/claude-1000/s/379726341351/scratchpad
P=/d/AI/stardew-assist
DLL=${1:-$P/Junimotone/bin/Debug/net6.0/Junimotone.dll}
mkdir -p $S/lab/game/Mods/JunimotoneLab
cp $P/Lab/bin/Release/net6.0/JunimotoneLab.dll $P/Lab/manifest.json $S/lab/game/Mods/JunimotoneLab/
cp "$DLL" $S/lab/game/Mods/Junimotone/Junimotone.dll
cp $P/Junimotone/manifest.json $S/lab/game/Mods/Junimotone/manifest.json
rm -f $S/lab/game/Mods/Junimotone/config.json
sha256sum $S/lab/game/Mods/Junimotone/Junimotone.dll | cut -c1-16
