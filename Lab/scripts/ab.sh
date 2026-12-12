#!/bin/bash
# ab.sh <out-name>=<plan-name> ...
S=${JUNIMOTONE_LAB:-$HOME/junimotone-lab}
for pair in "$@"; do
  out=${pair%%=*}; plan=${pair##*=}
  python3 $S/lab/matrix.py $out $S/lab/plans/$plan.json 8 10 2>&1 | tail -1
  python3 $S/lab/tab.py $S/lab/out/$out.jsonl | grep -E "TOTAL" | sed "s/^/$out: /"
done
