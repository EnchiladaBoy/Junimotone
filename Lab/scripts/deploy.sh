#!/bin/bash
# Copy builds of the mod, the Test Save add-on and the lab driver into the lab copy of the game.
# Usage: deploy.sh [debug|release] [--no-addon]
#   --no-addon leaves out the add-on and the lab driver (which needs it), to check the mod by itself.
S=${JUNIMOTONE_LAB:-$HOME/junimotone-lab}
P=$(cd "$(dirname "$(readlink -f "$0")")/../.." 2>/dev/null && pwd)
[ -e "$P/Junimotone/manifest.json" ] || P=/d/AI/stardew-assist
CONF=Debug; ADDON=1
for a in "$@"; do
  case "$a" in
    debug) CONF=Debug ;;
    release) CONF=Release ;;
    --no-addon) ADDON=0 ;;
  esac
done
M=$S/lab/game/Mods
rm -rf $M/Junimotone $M/JunimotoneTestSave $M/JunimotoneLab
mkdir -p $M/Junimotone
cp $P/Junimotone/bin/$CONF/net6.0/Junimotone.dll $P/Junimotone/manifest.json $M/Junimotone/
if [ $ADDON = 1 ]; then
  mkdir -p $M/JunimotoneTestSave $M/JunimotoneLab
  cp $P/TestSave/bin/$CONF/net6.0/JunimotoneTestSave.dll $P/TestSave/manifest.json $M/JunimotoneTestSave/
  cp $P/Lab/bin/Release/net6.0/JunimotoneLab.dll $P/Lab/manifest.json $M/JunimotoneLab/
fi
echo "$CONF: $(sha256sum $M/Junimotone/Junimotone.dll | cut -c1-16) $(ls $M | tr '\n' ' ')"
