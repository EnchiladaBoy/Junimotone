#!/bin/bash
# Run a plan with "shot" scenarios (default: plans/shots.json) and take a picture of the virtual screen each time the lab says a tab is showing.
S=${JUNIMOTONE_LAB:-$HOME/junimotone-lab}
PLAN=$(readlink -f "${1:-$S/lab/plans/shots.json}")
[ -s "$PLAN" ] || { echo "There's no plan ${1:-$S/lab/plans/shots.json}"; exit 2; }
rm -f $S/lab/out/shot-*.ready
$S/lab/go.sh "$PLAN" "${SHOTS_SECONDS:-120}" $S/lab/out/shots.log &
GO=$!
for i in $(seq 1 480); do
  for f in $S/lab/out/shot-*.ready; do
    [ -e "$f" ] || continue
    name=$(basename "$f" .ready); name=${name#shot-}
    import -display ":${JUNIMOTONE_DISPLAY:-99}" -window root $S/lab/shots/$name.png 2>/dev/null
    rm -f "$f"
    echo "took $name"
  done
  kill -0 $GO 2>/dev/null || break
  read -t 0.4 < /dev/null 2>/dev/null || true
  python3 -c "import time; time.sleep(0.4)"
done
wait $GO
