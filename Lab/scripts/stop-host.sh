#!/bin/bash
# Stop the lab's host copy of the game (matched by its working directory, so nothing else is touched).
for pid in $(pgrep -x dotnet); do
  if [ "$(readlink /proc/$pid/cwd 2>/dev/null)" = "${JUNIMOTONE_LAB:-$HOME/junimotone-lab}/lab/host" ]; then kill -9 $pid 2>/dev/null; fi
done
sleep 1
