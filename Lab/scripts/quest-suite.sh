#!/bin/bash
# The in-game quest suite: has the mod do the quests in the journal in the lab copy of the real game, and checks with
# the game what came of them. Prints pass or fail for each check and exits non-zero if any fail.
#
# Usage: quest-suite.sh [--only <text>] [--speed <n>] [--verbose] [--join] [--times <n>] [name]
#   --only     run just the cases whose name has this text in it ("Asking", "drop box"; several with | between)
#   --join     run the co-op cases: as a farmhand, in a game hosted by a second copy of the game with no mods
#   --part     just one part of the cases, "2/4" for the second of four: lanes.sh runs the parts side by side
#   --times    run the lot this many times over, and fail if any time does (the host makes a new farm each time)
#   --speed    game speed (default 8)
#   --verbose  also write down what the mod decided, tick by tick (out/<name>.trace)
#   name       what the plan and results are filed under (default: quest)
#
# Build and deploy first (dotnet build ..., then deploy.sh). The cases are in questsuite.py.
S=${JUNIMOTONE_LAB:-$HOME/junimotone-lab}
HERE=$(cd "$(dirname "$(readlink -f "$0")")" && pwd)
ONLY=(); PART=(); SPEED=8; NAME=quest; VERBOSE=0; JOIN=(); TIMES=1
while [ $# -gt 0 ]; do
  case "$1" in
    --only) ONLY=(--only "$2"); shift 2 ;;
    --join) JOIN=(--join); shift ;;
    --part) PART=(--part "$2"); shift 2 ;;
    --times) TIMES=$2; shift 2 ;;
    --speed) SPEED=$2; shift 2 ;;
    --verbose) VERBOSE=1; shift ;;
    *) NAME=$1; shift ;;
  esac
done
[ $VERBOSE = 1 ] && case "$NAME" in v*) ;; *) NAME=v$NAME ;; esac
# Some cases press real keys and click with a real pointer on the lab's display.
command -v xdotool >/dev/null 2>&1 || echo "No xdotool here, so the cases with real keys and a real pointer will fail: apt-get install xdotool"
failed=0
for time in $(seq 1 "$TIMES"); do
  [ "$TIMES" -gt 1 ] && echo "== time $time of $TIMES"
  GAMES=$(python3 "$HERE/questsuite.py" plan --speed "$SPEED" "${ONLY[@]}" "${PART[@]}" "${JOIN[@]}" "$NAME") || exit 2
  while IFS=$'\t' read -r run plan host; do
    [ -n "$run" ] || continue
    rm -f "$S/lab/out/$run.jsonl" "$S/lab/out/$run.trace"
    if [ -n "$host" ]; then
      "$S/lab/coop.sh" "$host" "$plan" "${QUEST_SUITE_SECONDS:-1500}" "$run" < /dev/null
    else
      "$S/lab/go.sh" "$plan" "${QUEST_SUITE_SECONDS:-1500}" "$S/lab/out/$run.log" < /dev/null
    fi
    grep -E 'ERROR|rror\]' "$S/lab/out/$run.log" | grep -v -i 'steam' | head -20
  done <<< "$GAMES"
  python3 "$HERE/questsuite.py" check "${ONLY[@]}" "${PART[@]}" "${JOIN[@]}" "$NAME" || failed=1
done
[ "$TIMES" -gt 1 ] && { [ $failed = 0 ] && echo "All $TIMES times passed." || echo "At least one of the $TIMES times failed."; }
exit $failed
