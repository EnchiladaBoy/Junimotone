#!/bin/bash
# The in-game festival suite: holds each festival in the lab copy of the real game, lets the festival helper
# play its contest, and checks the game's own count of how it went. Prints pass or fail for each check and
# exits non-zero if any fail.
#
# Usage: fest-suite.sh [--only <text>] [--speed <n>] [--verbose] [--join] [--times <n>] [name]
#   --only     run just the cases whose name has this text in it ("Egg", "booth"; several with | between)
#   --join     run the co-op cases: as a farmhand at a festival held by a second copy of the game with no mods
#   --part     just one part of the cases, "2/4" for the second of four: lanes.sh runs the parts side by side
#   --times    run the lot this many times over, and fail if any time does (fish bite when they like)
#   --odds N   instead of the cases: play the ice contest and the fair's fishing booth N times each, as a farmer who
#              has never fished and as one at Fishing level 10, and say how often they were won and for how much
#   --speed    game speed (default 8)
#   --verbose  also write down what the mod decided, tick by tick (out/<name>.trace)
#   name       what the plan and results are filed under (default: fest)
#
# Build and deploy first (dotnet build ..., then deploy.sh). The cases are in festsuite.py.
S=${JUNIMOTONE_LAB:-$HOME/junimotone-lab}
HERE=$(cd "$(dirname "$(readlink -f "$0")")" && pwd)
ONLY=(); PART=(); SPEED=8; NAME=fest; VERBOSE=0; TIMES=1; JOIN=(); ODDS=0
while [ $# -gt 0 ]; do
  case "$1" in
    --only) ONLY=(--only "$2"); shift 2 ;;
    --join) JOIN=(--join); shift ;;
    --part) PART=(--part "$2"); shift 2 ;;
    --times) TIMES=$2; shift 2 ;;
    --odds) ODDS=$2; shift 2 ;;
    --speed) SPEED=$2; shift 2 ;;
    --verbose) VERBOSE=1; shift ;;
    *) NAME=$1; shift ;;
  esac
done
[ $VERBOSE = 1 ] && case "$NAME" in v*) ;; *) NAME=v$NAME ;; esac
# Two cases click with a real pointer on the lab's display.
command -v xdotool >/dev/null 2>&1 || echo "No xdotool here, so the cases with a real pointer will fail: apt-get install xdotool"
if [ "$ODDS" -gt 0 ]; then
  [ "$NAME" = fest ] && NAME=festodds
  python3 "$HERE/festsuite.py" odds-plan --speed "$SPEED" "$ODDS" "$NAME" > /dev/null || exit 2
  rm -f "$S/lab/out/$NAME.jsonl"
  # (About twenty seconds a game at speed 8, and four lots of N games.)
  "$S/lab/go.sh" "$S/lab/plans/$NAME.json" "${FEST_SUITE_SECONDS:-$((ODDS * 4 * 30 + 300))}" "$S/lab/out/$NAME.log" < /dev/null
  grep -E 'ERROR|rror\]' "$S/lab/out/$NAME.log" | grep -v -i 'steam' | head -20
  python3 "$HERE/festsuite.py" odds-check "$NAME"
  exit $?
fi
failed=0
for time in $(seq 1 "$TIMES"); do
  [ "$TIMES" -gt 1 ] && echo "== time $time of $TIMES"
  GAMES=$(python3 "$HERE/festsuite.py" plan --speed "$SPEED" "${ONLY[@]}" "${PART[@]}" "${JOIN[@]}" "$NAME") || exit 2
  while IFS=$'\t' read -r run plan host; do
    [ -n "$run" ] || continue
    rm -f "$S/lab/out/$run.jsonl" "$S/lab/out/$run.trace" "$S/lab/out/$run.go"
    if [ -n "$host" ]; then
      "$S/lab/coop.sh" "$host" "$plan" "${FEST_SUITE_SECONDS:-2400}" "$run" < /dev/null
    else
      "$S/lab/go.sh" "$plan" "${FEST_SUITE_SECONDS:-2400}" "$S/lab/out/$run.log" < /dev/null
    fi
    grep -E 'ERROR|rror\]' "$S/lab/out/$run.log" | grep -v -i 'steam' | head -20
  done <<< "$GAMES"
  python3 "$HERE/festsuite.py" check "${ONLY[@]}" "${PART[@]}" "${JOIN[@]}" "$NAME" || failed=1
done
[ "$TIMES" -gt 1 ] && { [ $failed = 0 ] && echo "All $TIMES times passed." || echo "At least one of the $TIMES times failed."; }
exit $failed
