#!/bin/bash
# The in-game foraging suite: has the mod gather what grows wild in the lab copy of the real game and checks what was got, what was left and where
# everyone ended up. Prints pass or fail for each check and exits non-zero if any fail.
#
# Usage: forage-suite.sh [--only <text>] [--speed <n>] [--verbose] [--join] [--times <n>] [--seeds <a-b>] [--dice <n>] [name]
#   --only     run just the cases whose name has this text in it ("Kinds", "full backpack"; several with | between)
#   --join     run the co-op cases: as a farmhand, in a game hosted by a second copy of the game with no mods
#   --part     just one part of the cases, "2/4" for the second of four: lanes.sh runs the parts side by side
#   --times    run the lot this many times over, and fail if any time does (the host makes a new farm each time;
#              what a time that failed left behind is kept as out/<name>-failed-<time>.*)
#   --seeds    the whole-day rounds on these farms instead of the usual ones, "101-140"
#   --dice     the wild things grow by this throw of the dice: a case that failed says by which it was
#   --speed    game speed (default 8)
#   --verbose  also write down what the mod decided, tick by tick (out/<name>.trace)
#   name       what the plan and results are filed under (default: forage)
#
# Build and deploy first (dotnet build ..., then deploy.sh). The cases are in foragesuite.py.
S=${JUNIMOTONE_LAB:-$HOME/junimotone-lab}
HERE=$(cd "$(dirname "$(readlink -f "$0")")" && pwd)
ONLY=(); PART=(); SEEDS=(); DICE=(); SPEED=8; NAME=forage; VERBOSE=0; JOIN=(); TIMES=1
while [ $# -gt 0 ]; do
  case "$1" in
    --only) ONLY=(--only "$2"); shift 2 ;;
    --join) JOIN=(--join); shift ;;
    --part) PART=(--part "$2"); shift 2 ;;
    --seeds) SEEDS=(--seeds "$2"); shift 2 ;;
    --dice) DICE=(--dice "$2"); shift 2 ;;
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
  GAMES=$(python3 "$HERE/foragesuite.py" plan --speed "$SPEED" "${ONLY[@]}" "${PART[@]}" "${JOIN[@]}" "${SEEDS[@]}" "${DICE[@]}" "$NAME") || exit 2
  while IFS=$'\t' read -r run plan host; do
    [ -n "$run" ] || continue
    rm -f "$S/lab/out/$run.jsonl" "$S/lab/out/$run.trace"
    if [ -n "$host" ]; then
      "$S/lab/coop.sh" "$host" "$plan" "${FORAGE_SUITE_SECONDS:-1500}" "$run" < /dev/null
    else
      "$S/lab/go.sh" "$plan" "${FORAGE_SUITE_SECONDS:-1500}" "$S/lab/out/$run.log" < /dev/null
    fi
    grep -E 'ERROR|rror\]' "$S/lab/out/$run.log" | grep -v -i 'steam' | head -20
  done <<< "$GAMES"
  python3 "$HERE/foragesuite.py" check "${ONLY[@]}" "${PART[@]}" "${JOIN[@]}" "${SEEDS[@]}" "$NAME" || { failed=1; [ "$TIMES" -gt 1 ] && for f in "$S/lab/out/$NAME".{jsonl,trace}; do [ -f "$f" ] && cp "$f" "${f%.*}-failed-$time.${f##*.}"; done; }
done
[ "$TIMES" -gt 1 ] && { [ $failed = 0 ] && echo "All $TIMES times passed." || echo "At least one of the $TIMES times failed."; }
exit $failed
