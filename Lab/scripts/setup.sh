#!/bin/bash
# Build the lab: a copy of the game that runs on Linux without a screen, for the scripts in this folder.
# It needs an install of the game to copy from, plus Xvfb, SDL2, OpenAL and Mesa. The install can be the
# Windows one (the folder with "Stardew Valley.dll") or the Mac one (the "Stardew Valley" folder that holds
# Contents, or its Contents/MacOS); it doesn't need SMAPI in it.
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
G=${G%/}
# A Mac install keeps the program files in Contents/MacOS and the content in Contents/Resources/Content.
case "$G" in */Contents/MacOS) G=${G%/Contents/MacOS} ;; esac
if [ -e "$G/Contents/MacOS/Stardew Valley.dll" ]; then
  PROGRAM="$G/Contents/MacOS"; CONTENT="$G/Contents/Resources/Content"
else
  PROGRAM="$G"; CONTENT="$G/Content"
fi
[ -e "$PROGRAM/Stardew Valley.dll" ] || { echo "no Stardew Valley.dll in $PROGRAM"; exit 1; }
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
(cd "$PROGRAM" && for f in *; do case "$f" in Content|Mods|save-backups|ErrorLogs|*.pdb) ;; *) cp -r "$f" $S/lab/game/ ;; esac; done)
cd $S/lab/game
ln -s "$CONTENT" Content
# The install carries its own .NET runtime; the Linux one replaces it.
for f in *.dll; do [ -e "$RT/$f" ] && rm -f "$f"; done
# What only a Mac can run: its native libraries and the two launchers.
rm -f ./*.dylib createdump "Stardew Valley" StardewValley StardewValley-original StardewModdingAPI
# The game ships SDL2, OpenAL and Steam for 64-bit Intel Linux. Anywhere else the system's own are used.
[ "$(uname -m)" = x86_64 ] || rm -f ./*.so ./*.so.*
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
python3 "$HERE/fixdeps.py" "$PROGRAM/Stardew Valley.deps.json" .
cp $S/lab/smapi-linux/StardewModdingAPI.dll .
mkdir -p smapi-internal
cp -r $S/lab/smapi-linux/smapi-internal/. smapi-internal/
mkdir -p Mods
cp -r $S/lab/smapi-linux/Mods/ConsoleCommands Mods/
# The game and SMAPI are stamped as Intel-only; on an ARM machine (a Linux VM on an Apple silicon Mac, say)
# the stamp is changed so the ARM runtime will load them.
case "$(uname -m)" in aarch64|arm64) python3 "$HERE/retarget.py" . ;; esac

# Co-op only: the game packs what it sends with LZ4, which it reaches through a library the install only has
# for its own system. With a C compiler and the LZ4 headers here, build the few lines that pass those calls
# on to this system's LZ4 (without them, single-player scenarios still run).
if command -v cc >/dev/null 2>&1 && cc -shared -fPIC -O2 -o liblwjgl_lz4.so "$HERE/lz4shim.c" -llz4 2>/dev/null; then
  # A second copy of the game with no Junimotone in it, to host the farm a farmhand scenario joins.
  rm -rf $S/lab/host
  cp -a $S/lab/game $S/lab/host
  mkdir -p $S/lab/host/Mods/JunimotoneLabHost $S/lab/home-host
else
  echo "no C compiler or LZ4 headers: co-op (farmhand) scenarios won't run here"
fi

# The farming suite's Mouse cases move a real pointer on the virtual display, and take pictures of it.
command -v xdotool >/dev/null 2>&1 || echo "no xdotool: the farming suite's Mouse cases won't run here (apt-get install xdotool)"
command -v import >/dev/null 2>&1 || echo "no ImageMagick: the lab can't take pictures of its screen here (apt-get install imagemagick)"

for f in "$HERE"/*.sh "$HERE"/*.py; do ln -sf "$f" $S/lab/$(basename "$f"); done
echo "lab ready in $S/lab (game files: $(du -sh --exclude=Content $S/lab/game | cut -f1))"
