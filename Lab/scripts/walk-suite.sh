#!/bin/bash
# The in-game walking suite: runs the walk to a person in the lab copy of the real game and checks where
# everyone ended up. Prints pass or fail for each check and exits non-zero if any fail.
#
# Usage: walk-suite.sh [--only <text>] [--speed <n>] [--verbose] [--join] [name]
#   --only     run just the cases whose name has this text in it ("Shut", "saloon"; several with | between)
#   --join     run the co-op cases: as a farmhand, in a game hosted by a second copy of the game with no mods
#   --speed    game speed (default 8)
#   --verbose  also write down what the mod decided, tick by tick (out/<name>.trace)
#   name       what the plan and results are filed under (default: walk)
#
# Build and deploy first (dotnet build ..., then deploy.sh). The cases are in walksuite.py.
S=${JUNIMOTONE_LAB:-$HOME/junimotone-lab}
HERE=$(cd "$(dirname "$(readlink -f "$0")")" && pwd)
ONLY=(); SPEED=8; NAME=walk; VERBOSE=0; JOIN=()
while [ $# -gt 0 ]; do
  case "$1" in
    --only) ONLY=(--only "$2"); shift 2 ;;
    --join) JOIN=(--join); shift ;;
    --speed) SPEED=$2; shift 2 ;;
    --verbose) VERBOSE=1; shift ;;
    *) NAME=$1; shift ;;
  esac
done
[ $VERBOSE = 1 ] && case "$NAME" in v*) ;; *) NAME=v$NAME ;; esac
# Some cases press real keys and click with a real pointer on the lab's display.
command -v xdotool >/dev/null 2>&1 || echo "No xdotool here, so the cases with real keys and a real pointer will fail: apt-get install xdotool"
PLAN=$(python3 "$HERE/walksuite.py" plan --speed "$SPEED" "${ONLY[@]}" "${JOIN[@]}" "$NAME") || exit 2
rm -f "$S/lab/out/$NAME.jsonl" "$S/lab/out/$NAME.trace"
if [ ${#JOIN[@]} -gt 0 ]; then
  "$S/lab/coop.sh" "$S/lab/plans/$NAME-host.json" "$PLAN" "${WALK_SUITE_SECONDS:-1500}" "$NAME"
else
  "$S/lab/go.sh" "$PLAN" "${WALK_SUITE_SECONDS:-1500}" "$S/lab/out/$NAME.log"
fi
grep -E 'ERROR|rror\]' "$S/lab/out/$NAME.log" | grep -v -i 'steam' | head -20
python3 "$HERE/walksuite.py" check "${ONLY[@]}" "${JOIN[@]}" "$NAME"
