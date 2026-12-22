#!/bin/bash
# Run several lab commands at the same time, each in a copy of the lab of its own (its own Mods folder,
# config, saves, results and display), so that they can't get in each other's way.
#
# Usage: lanes.sh [--at-once N] "<command>" "<command>" ...
#   --at-once  how many copies of the game may run at the same time (default 8, or two under the number of
#              processor cores if that's less: each takes about 1 GB); the others start as those finish.
#              A co-op command (--join, coop) is two copies: the host's and the farmhand's.
#   A command is anything that's in the lab folder, with its arguments: "farm-suite.sh --part 1/4 farm".
#   Results are in <lab>/lanes/<n>/lab/out/; each command's output is printed, in order, when all are done.
#   Exits non-zero if any of them did.
#
# The game itself isn't copied (the lanes' files are links to the lab's); the mods are, as last deployed.
# Co-op commands (--join, coop.sh) all use the game's one network port, so each gets a private network of its
# own (unshare -rn). Where that isn't allowed, give no more than one of them at a time.
S=${JUNIMOTONE_LAB:-$HOME/junimotone-lab}
CORES=$(nproc); MOST=$((CORES > 10 ? 8 : CORES > 3 ? CORES - 2 : 1))
[ "$1" = --at-once ] && { MOST=$2; shift 2; }
coop() { case "$1" in *--join*|*coop*) return 0 ;; *) return 1 ;; esac; }
declare -A COPIES     # the games each running lane has open, by its process
running() {
  local pid sum=0
  for pid in "${!COPIES[@]}"; do
    if kill -0 "$pid" 2>/dev/null; then sum=$((sum + COPIES[$pid])); else unset "COPIES[$pid]"; fi
  done
  OPEN=$sum
}
private() { coop "$1" && unshare -rn true 2>/dev/null; }
n=0
for cmd in "$@"; do
  n=$((n + 1)); L=$S/lanes/$n
  if coop "$cmd"; then need=2; else need=1; fi
  while running; [ "$OPEN" -gt 0 ] && [ $((OPEN + need)) -gt "$MOST" ]; do wait -n; done
  mkdir -p "$L/lab/out" "$L/lab/plans" "$L/lab/shots"
  ln -sfn "$S/dotnet6" "$L/dotnet6"
  for f in "$S"/lab/*.sh "$S"/lab/*.py; do ln -sfn "$(readlink -f "$f")" "$L/lab/$(basename "$f")"; done
  cp "$S"/lab/plans/*.json "$L/lab/plans/" 2>/dev/null
  sed -i "s#$S/lab/#$L/lab/#g" "$L"/lab/plans/*.json
  for copy in game host; do
    [ -d "$L/lab/$copy" ] || cp -al "$S/lab/$copy" "$L/lab/$copy"
    rm -rf "$L/lab/$copy/Mods"; cp -r "$S/lab/$copy/Mods" "$L/lab/$copy/Mods"
  done
  for home in home home-host; do [ -d "$L/lab/$home" ] || cp -r "$S/lab/$home" "$L/lab/$home"; done
  rm -f "$L/lab/out/lane.exit"
  (
    export JUNIMOTONE_LAB=$L JUNIMOTONE_DISPLAY=$((100 + n)) JUNIMOTONE_HOST_DISPLAY=$((120 + n)) LP_NUM_THREADS=2
    cd "$L/lab" || exit 1
    if private "$cmd"; then unshare -rn bash -c "ip link set lo up; ./$cmd"; else eval "./$cmd"; fi
    echo $? > "$L/lab/out/lane.exit"
  ) > "$L/lab/out/lane.log" 2>&1 &
  COPIES[$!]=$need
done
wait
bad=0; n=0
for cmd in "$@"; do
  n=$((n + 1)); L=$S/lanes/$n
  code=$(cat "$L/lab/out/lane.exit" 2>/dev/null || echo "none: it never finished")
  [ "$code" = 0 ] || bad=1
  echo "=== lane $n, exit $code: $cmd"
  cat "$L/lab/out/lane.log"
done
exit $bad
