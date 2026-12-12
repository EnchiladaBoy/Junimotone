#!/bin/bash
# Build the lab: a copy of the game that runs on Linux without a screen, for the scripts in this folder.
# It needs the Windows install of the game (with SMAPI) to copy from, plus Xvfb, SDL2, OpenAL and Mesa.
# Usage: setup.sh "<game folder>"
#
# What it makes under $JUNIMOTONE_LAB (default ~/junimotone-lab):
#   dotnet6/          the .NET 6 runtime the game runs on
#   lab/game/         the game's program files and SMAPI for Linux; Content is a link to the real game's
#                     Content folder, which is only ever read
#   lab/home/         the lab's own home folder, so its saves and settings stay away from yours
#   lab/*.sh, *.py    these scripts
set -e
G=${1:?give the game folder}
S=${JUNIMOTONE_LAB:-$HOME/junimotone-lab}
HERE=$(cd "$(dirname "$(readlink -f "$0")")" && pwd)
SMAPI=4.5.2
mkdir -p $S/dl/dotnet-install $S/dl/smapi $S/lab/out $S/lab/plans $S/lab/shots $S/lab/home

if [ ! -x $S/dotnet6/dotnet ]; then
  curl -sSL -o $S/dl/dotnet-install/dotnet-install.sh https://dot.net/v1/dotnet-install.sh
  bash $S/dl/dotnet-install/dotnet-install.sh --runtime dotnet --channel 6.0 --install-dir $S/dotnet6
fi
RT=$(ls -d $S/dotnet6/shared/Microsoft.NETCore.App/6.* | tail -1)

if [ ! -e $S/lab/smapi-linux/StardewModdingAPI.dll ]; then
  curl -sSL -o $S/dl/smapi/smapi.zip https://github.com/Pathoschild/SMAPI/releases/download/$SMAPI/SMAPI-$SMAPI-installer.zip
  unzip -q -o -j $S/dl/smapi/smapi.zip "SMAPI $SMAPI installer/internal/linux/install.dat" -d $S/dl/smapi
  rm $S/dl/smapi/smapi.zip
  mkdir -p $S/lab/smapi-linux
  (cd $S/lab/smapi-linux && unzip -q -o $S/dl/smapi/install.dat)
fi

rm -rf $S/lab/game
mkdir -p $S/lab/game
(cd "$G" && for f in *; do case "$f" in Content|Mods|save-backups|ErrorLogs|*.pdb) ;; *) cp -r "$f" $S/lab/game/ ;; esac; done)
cd $S/lab/game
ln -s "$G/Content" Content
# The Windows install carries its own .NET runtime; the Linux one replaces it.
for f in *.dll; do [ -e "$RT/$f" ] && rm -f "$f"; done
rm -f coreclr.dll clrjit.dll hostfxr.dll hostpolicy.dll mscordaccore*.dll mscordbi.dll mscorrc.dll clretwrc.dll dbgshim.dll \
  createdump.exe msquic.dll ucrtbase.dll api-ms-win-*.dll Microsoft.DiaSymReader.Native.amd64.dll *.deps.json
cat > StardewModdingAPI.runtimeconfig.json <<'JSON'
{
  "runtimeOptions": {
    "tfm": "net6.0",
    "framework": { "name": "Microsoft.NETCore.App", "version": "6.0.0" },
    "configProperties": { "System.Runtime.TieredCompilation": false }
  }
}
JSON
cp StardewModdingAPI.runtimeconfig.json "Stardew Valley.runtimeconfig.json"
python3 "$HERE/fixdeps.py" "$G/Stardew Valley.deps.json" .
cp $S/lab/smapi-linux/StardewModdingAPI.dll .
cp -r $S/lab/smapi-linux/smapi-internal/. smapi-internal/
mkdir -p Mods
cp -r $S/lab/smapi-linux/Mods/ConsoleCommands Mods/

for f in "$HERE"/*.sh "$HERE"/*.py; do ln -sf "$f" $S/lab/$(basename "$f"); done
echo "lab ready in $S/lab (game files: $(du -sh --exclude=Content $S/lab/game | cut -f1))"
