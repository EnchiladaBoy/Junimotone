#!/bin/bash
# Launch the host copy of the game (no Stardew Assist) on its own virtual display. Usage: host.sh <plan.json> <seconds> <logfile>
S=/tmp/claude-1000/s/379726341351/scratchpad
PLAN=$1; SECS=$2; LOG=$3
[ -e /tmp/.X11-unix/X98 ] || (Xvfb :98 -screen 0 1280x720x24 -nolisten tcp >/dev/null 2>&1 &)
sleep 1
cp /d/AI/stardew-assist/LabHost/bin/Release/net6.0/StardewAssistLabHost.dll /d/AI/stardew-assist/LabHost/manifest.json $S/lab/host/Mods/StardewAssistLabHost/
rm -rf $S/lab/home-host/.config/StardewValley/Saves
cd $S/lab/host
tail -f /dev/null | env ASSIST_HOST_PLAN=$PLAN DISPLAY=:98 HOME=$S/lab/home-host XDG_CONFIG_HOME=$S/lab/home-host/.config XDG_DATA_HOME=$S/lab/home-host/.local/share LIBGL_ALWAYS_SOFTWARE=1 ALSOFT_DRIVERS=null SDL_AUDIODRIVER=dummy DOTNET_ROOT=$S/dotnet6 timeout -k 5 $SECS $S/dotnet6/dotnet StardewModdingAPI.dll > $LOG 2>&1
