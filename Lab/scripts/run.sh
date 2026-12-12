#!/bin/bash
# Launch the lab copy of the game on a virtual display. Usage: run.sh <seconds> <logfile> [env assignments...]
S=/tmp/claude-1000/s/379726341351/scratchpad
SECS=$1; LOG=$2; shift 2
pgrep -x Xvfb >/dev/null || (Xvfb :99 -screen 0 1280x720x24 -nolisten tcp >/dev/null 2>&1 &)
sleep 1
cd $S/lab/game
tail -f /dev/null | env "$@" DISPLAY=:99 HOME=$S/lab/home XDG_CONFIG_HOME=$S/lab/home/.config XDG_DATA_HOME=$S/lab/home/.local/share LIBGL_ALWAYS_SOFTWARE=1 ALSOFT_DRIVERS=null SDL_AUDIODRIVER=dummy DOTNET_ROOT=$S/dotnet6 timeout -k 5 $SECS $S/dotnet6/dotnet StardewModdingAPI.dll > $LOG 2>&1
