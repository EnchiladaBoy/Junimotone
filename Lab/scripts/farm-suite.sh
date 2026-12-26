#!/bin/bash
# The in-game farming suite: runs every farm chore in the lab copy of the real game and checks the ground
# afterwards. Prints pass or fail for each check and exits non-zero if any fail.
#
# Usage: farm-suite.sh [--only <text>] [--speed <n>] [--verbose] [--join] [--times <n>] [name]
#   --only     run just the cases whose name has this text in it ("Water", "boulder"; several with | between)
#   --join     run them as a farmhand, in a co-op game hosted by a second copy of the game with no mods
#   --part     just one part of the cases, "2/4" for the second of four: lanes.sh runs the parts side by side
#   --pad      play them with the game's controller settings on (leaves out the cases about a mouse)
#   --times    each case that many times over, in the same game
#   --speed    game speed (default 8)
#   --verbose  also write down what the mod decided, tick by tick (out/<name>.trace)
#   name       what the plan and results are filed under (default: farm)
#
# Build and deploy first (dotnet build ..., then deploy.sh). The cases are in farmsuite.py.
S=${JUNIMOTONE_LAB:-$HOME/junimotone-lab}
HERE=$(cd "$(dirname "$(readlink -f "$0")")" && pwd)
ONLY=(); PART=(); PAD=(); TIMES=(); SPEED=8; NAME=farm; VERBOSE=0; JOIN=()
while [ $# -gt 0 ]; do
  case "$1" in
    --only) ONLY=(--only "$2"); shift 2 ;;
    --join) JOIN=(--join); shift ;;
    --part) PART=(--part "$2"); shift 2 ;;
    --pad) PAD=(--pad); shift ;;
    --times) TIMES=(--times "$2"); shift 2 ;;
    --speed) SPEED=$2; shift 2 ;;
    --verbose) VERBOSE=1; shift ;;
    *) NAME=$1; shift ;;
  esac
done
[ $VERBOSE = 1 ] && case "$NAME" in v*) ;; *) NAME=v$NAME ;; esac
# The Mouse cases press real buttons on the lab's display.
command -v xdotool >/dev/null 2>&1 || echo "No xdotool here, so the Mouse cases (a real pointer and real keys) will fail: apt-get install xdotool"
PLAN=$(python3 "$HERE/farmsuite.py" plan --speed "$SPEED" "${ONLY[@]}" "${PART[@]}" "${PAD[@]}" "${JOIN[@]}" "${TIMES[@]}" "$NAME") || exit 2
rm -f "$S/lab/out/$NAME.jsonl" "$S/lab/out/$NAME.trace"
if [ ${#JOIN[@]} -gt 0 ]; then
  "$S/lab/coop.sh" "$S/lab/plans/$NAME-host.json" "$PLAN" "${FARM_SUITE_SECONDS:-3000}" "$NAME"
else
  "$S/lab/go.sh" "$PLAN" "${FARM_SUITE_SECONDS:-3000}" "$S/lab/out/$NAME.log"
fi
grep -E 'ERROR|rror\]' "$S/lab/out/$NAME.log" | grep -v -i 'steam' | head -20
python3 "$HERE/farmsuite.py" check "${ONLY[@]}" "${PART[@]}" "${PAD[@]}" "${JOIN[@]}" "${TIMES[@]}" "$NAME"
