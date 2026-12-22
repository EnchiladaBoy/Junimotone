#!/bin/bash
# Run a farmhand plan against a freshly hosted co-op farm. Usage: coop.sh <host-plan.json> <farmhand-plan.json> <max-seconds> <name>
S=${JUNIMOTONE_LAB:-$HOME/junimotone-lab}
HP=$1; FP=$2; SECS=${3:-500}; NAME=${4:-coop}
$S/lab/stop-host.sh; $S/lab/stop.sh
READY=$(python3 -c "import json,sys; print(json.load(open('$HP'))['Ready'])")
rm -f "$READY"
D=${JUNIMOTONE_DISPLAY:-99}
[ -e /tmp/.X11-unix/X$D ] || (Xvfb :$D -screen 0 1280x720x24 -nolisten tcp >/dev/null 2>&1 &)
$S/lab/host.sh $HP $SECS $S/lab/out/$NAME-host.log &
for i in $(seq 1 240); do
  [ -e "$READY" ] && break
  python3 -c "import time; time.sleep(0.5)"
done
if [ ! -e "$READY" ]; then echo "host never came up"; tail -5 $S/lab/out/$NAME-host.log; $S/lab/stop-host.sh; exit 3; fi
echo "host is up"
$S/lab/go.sh $FP $((SECS - 40)) $S/lab/out/$NAME.log
echo "farmhand exit $?"
$S/lab/stop-host.sh
