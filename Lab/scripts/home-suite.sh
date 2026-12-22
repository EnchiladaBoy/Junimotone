#!/bin/bash
# The in-game suite for the way-home safeguard: puts the farmer all over the lab copy of the real game of an
# evening, with the clock running, and checks that they're home before 2am. Prints pass or fail for each
# check and exits non-zero if any fail.
#
# Usage: home-suite.sh [--only <text>] [--speed <n>] [--verbose] [--join] [--times <n>] [name]
#   --only     run just the cases whose name has this text in it ("Mines", "saloon"; several with | between)
#   --join     run the co-op cases: as a farmhand, in a game hosted by a second copy of the game with no mods
#   --part     just one part of the cases, "2/4" for the second of four: lanes.sh runs the parts side by side
#   --times    run the lot this many times over, and fail if any time does (the host makes a new farm each time)
#   --seeds    which dice the "Everywhere" cases roll for where to start: "3" or "3-6" (default 1-2)
#   --speed    game speed (default 20)
#   name       what the plan and results are filed under (default: home)
#
# Build and deploy first (dotnet build ..., then deploy.sh). The cases are in homesuite.py; what the mod decided
# on each trip is in out/<name>.trace.
S=${JUNIMOTONE_LAB:-$HOME/junimotone-lab}
HERE=$(cd "$(dirname "$(readlink -f "$0")")" && pwd)
ONLY=(); PART=(); SPEED=20; NAME=home; JOIN=(); SEEDS=(); TIMES=1
while [ $# -gt 0 ]; do
  case "$1" in
    --only) ONLY=(--only "$2"); shift 2 ;;
    --join) JOIN=(--join); shift ;;
    --part) PART=(--part "$2"); shift 2 ;;
    --seeds) SEEDS=(--seeds "$2"); shift 2 ;;
    --times) TIMES=$2; shift 2 ;;
    --speed) SPEED=$2; shift 2 ;;
    *) NAME=$1; shift ;;
  esac
done
# Some cases press real keys and click with a real pointer on the lab's display.
command -v xdotool >/dev/null 2>&1 || echo "No xdotool here, so the cases with real keys and a real pointer will fail: apt-get install xdotool"
failed=0
for time in $(seq 1 "$TIMES"); do
  [ "$TIMES" -gt 1 ] && echo "== time $time of $TIMES"
  GAMES=$(python3 "$HERE/homesuite.py" plan --speed "$SPEED" "${ONLY[@]}" "${PART[@]}" "${SEEDS[@]}" "${JOIN[@]}" "$NAME") || exit 2
  while IFS=$'\t' read -r run plan host; do
    [ -n "$run" ] || continue
    rm -f "$S/lab/out/$run.jsonl" "$S/lab/out/$run.trace"
    if [ -n "$host" ]; then
      "$S/lab/coop.sh" "$host" "$plan" "${HOME_SUITE_SECONDS:-1500}" "$run" < /dev/null
    else
      "$S/lab/go.sh" "$plan" "${HOME_SUITE_SECONDS:-1500}" "$S/lab/out/$run.log" < /dev/null
    fi
    grep -E 'ERROR|rror\]' "$S/lab/out/$run.log" | grep -v -i 'steam' | head -20
  done <<< "$GAMES"
  python3 "$HERE/homesuite.py" check "${ONLY[@]}" "${PART[@]}" "${SEEDS[@]}" "${JOIN[@]}" "$NAME" || failed=1
done
[ "$TIMES" -gt 1 ] && { [ $failed = 0 ] && echo "All $TIMES times passed." || echo "At least one of the $TIMES times failed."; }
exit $failed
