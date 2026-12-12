#!/bin/bash
# Run a lab plan in the real game. Usage: go.sh <plan.json> <max-seconds> [log]
S=/tmp/claude-1000/s/379726341351/scratchpad
PLAN=$1; SECS=${2:-600}; LOG=${3:-$S/lab/out/last.log}
$S/lab/stop.sh
rm -rf $S/lab/home/.config/StardewValley/Saves
$S/lab/run.sh $SECS $LOG ASSIST_LAB_PLAN=$PLAN
