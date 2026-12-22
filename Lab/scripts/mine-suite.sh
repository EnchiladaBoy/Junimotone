#!/bin/bash
# The in-game mine suite: the reward chests and coal carts a descent opens, checked in the lab copy of the
# real game. Prints pass or fail for each check and exits non-zero if any fail.
#
# Usage: mine-suite.sh [--only <text>] [--part <i/n>] [--speed <n>] [--join] [name]
#   --only     run just the cases whose name has this text in it (several with | between)
#   --part     just one part of the cases, "2/4" for the second of four: lanes.sh runs the parts side by side
#   --join     the co-op cases, as a farmhand in a game hosted by a second copy of the game with no mods
#   --speed    game speed (default 8)
#   name       what the plan and results are filed under (default: mine)
#
# Build and deploy first (dotnet build ..., then deploy.sh). The cases are in minesuite.py.
S=${JUNIMOTONE_LAB:-$HOME/junimotone-lab}
HERE=$(cd "$(dirname "$(readlink -f "$0")")" && pwd)
ONLY=(); PART=(); SPEED=8; NAME=mine; JOIN=()
while [ $# -gt 0 ]; do
  case "$1" in
    --only) ONLY=(--only "$2"); shift 2 ;;
    --join) JOIN=(--join); shift ;;
    --part) PART=(--part "$2"); shift 2 ;;
    --speed) SPEED=$2; shift 2 ;;
    *) NAME=$1; shift ;;
  esac
done
PLAN=$(python3 "$HERE/minesuite.py" plan --speed "$SPEED" "${ONLY[@]}" "${PART[@]}" "${JOIN[@]}" "$NAME") || exit 2
rm -f "$S/lab/out/$NAME.jsonl" "$S/lab/out/$NAME.trace"
if [ ${#JOIN[@]} -gt 0 ]; then
  "$S/lab/coop.sh" "$S/lab/plans/$NAME-host.json" "$PLAN" "${MINE_SUITE_SECONDS:-3000}" "$NAME"
else
  "$S/lab/go.sh" "$PLAN" "${MINE_SUITE_SECONDS:-3000}" "$S/lab/out/$NAME.log"
fi
grep -E 'ERROR|rror\]' "$S/lab/out/$NAME.log" | grep -v -i 'steam' | head -20
python3 "$HERE/minesuite.py" check "${ONLY[@]}" "${PART[@]}" "${JOIN[@]}" "$NAME"
