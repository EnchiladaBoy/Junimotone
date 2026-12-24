#!/bin/bash
# The in-game menu suite: opens the mod's menu in the lab copy of the real game, works it with the lab display's real
# pointer and keys and as a controller would, and measures every page on screens of many sizes. Prints pass or fail
# for each case and exits non-zero if any fail.
#
# Usage: menu-suite.sh [--only <text>] [--part i/n] [name]
#   --only   run just the cases whose name has this text in it ("Layout", "Keys"; several with | between)
#   --part   just one part of the cases, "2/4" for the second of four: lanes.sh runs the parts side by side
#   name     what the plan and results are filed under (default: menu)
#
# Build and deploy first (dotnet build ..., then deploy.sh). The cases are in menusuite.py.
S=${JUNIMOTONE_LAB:-$HOME/junimotone-lab}
HERE=$(cd "$(dirname "$(readlink -f "$0")")" && pwd)
ONLY=(); PART=(); NAME=menu
while [ $# -gt 0 ]; do
  case "$1" in
    --only) ONLY=(--only "$2"); shift 2 ;;
    --part) PART=(--part "$2"); shift 2 ;;
    *) NAME=$1; shift ;;
  esac
done
command -v xdotool >/dev/null 2>&1 || { echo "No xdotool here, and this suite works the menu with a real pointer: apt-get install xdotool"; exit 2; }
GAME=$(python3 "$HERE/menusuite.py" plan "${ONLY[@]}" "${PART[@]}" "$NAME") || exit 2
IFS=$'\t' read -r run plan <<< "$GAME"
rm -f "$S/lab/out/$run.jsonl"
"$S/lab/go.sh" "$plan" "${MENU_SUITE_SECONDS:-600}" "$S/lab/out/$run.log" < /dev/null
grep -E 'ERROR|rror\]' "$S/lab/out/$run.log" | grep -v -i 'steam' | head -20
python3 "$HERE/menusuite.py" check "${ONLY[@]}" "${PART[@]}" "$NAME"
