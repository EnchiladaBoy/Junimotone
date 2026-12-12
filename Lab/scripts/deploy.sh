#!/bin/bash
# Copy the lab driver and a build of the mod into the lab copy of the game.
# Usage: deploy.sh [path-to-StardewAssist.dll]   (default: the project's Release build)
S=/tmp/claude-1000/s/379726341351/scratchpad
P=/d/AI/stardew-assist
DLL=${1:-$P/StardewAssist/bin/Debug/net6.0/StardewAssist.dll}
mkdir -p $S/lab/game/Mods/StardewAssistLab
cp $P/Lab/bin/Release/net6.0/StardewAssistLab.dll $P/Lab/manifest.json $S/lab/game/Mods/StardewAssistLab/
cp "$DLL" $S/lab/game/Mods/StardewAssist/StardewAssist.dll
cp $P/StardewAssist/manifest.json $S/lab/game/Mods/StardewAssist/manifest.json
rm -f $S/lab/game/Mods/StardewAssist/config.json
sha256sum $S/lab/game/Mods/StardewAssist/StardewAssist.dll | cut -c1-16
