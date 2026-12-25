#!/bin/bash
# The in-game rod suite: fishing on and on with energy that runs out, checked in the lab copy of the real
# game. Prints pass or fail for each check and exits non-zero if any fail.
#
# Usage: rod-suite.sh [--only <text>] [--part <i/n>] [--speed <n>] [name]
#   --only     run just the cases whose name has this text in it (several with | between)
#   --part     just one part of the cases, "2/4" for the second of four: lanes.sh runs the parts side by side
#   --speed    game speed (default 8)
#   name       what the plan and results are filed under (default: rod)
#
# Build and deploy first (dotnet build ..., then deploy.sh). The cases are in rodsuite.py.
S=${JUNIMOTONE_LAB:-$HOME/junimotone-lab}
HERE=$(cd "$(dirname "$(readlink -f "$0")")" && pwd)
ONLY=(); PART=(); SPEED=8; NAME=rod
while [ $# -gt 0 ]; do
  case "$1" in
    --only) ONLY=(--only "$2"); shift 2 ;;
    --part) PART=(--part "$2"); shift 2 ;;
    --speed) SPEED=$2; shift 2 ;;
    *) NAME=$1; shift ;;
  esac
done
PLAN=$(python3 "$HERE/rodsuite.py" plan --speed "$SPEED" "${ONLY[@]}" "${PART[@]}" "$NAME") || exit 2
rm -f "$S/lab/out/$NAME.jsonl" "$S/lab/out/$NAME.trace"
"$S/lab/go.sh" "$PLAN" "${ROD_SUITE_SECONDS:-1500}" "$S/lab/out/$NAME.log"
grep -E 'ERROR|rror\]' "$S/lab/out/$NAME.log" | grep -v -i 'steam' | head -20
python3 "$HERE/rodsuite.py" check "${ONLY[@]}" "${PART[@]}" "$NAME"
