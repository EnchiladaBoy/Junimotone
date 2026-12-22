#!/bin/bash
# Make sure a virtual display is running. Usage: display.sh <number>
#
# It asks the display itself. The file in /tmp/.X11-unix isn't enough to go by: after a restart it's still
# there with nothing behind it, and then the game runs without a window and never hears the lab's real keys
# and clicks.
D=$1
answers() { DISPLAY=:$D timeout 5 xdotool getdisplaygeometry > /dev/null 2>&1; }
answers && exit 0
# What a display that's gone left behind (its number may belong to another process by now).
pid=$(cat "/tmp/.X$D-lock" 2> /dev/null | tr -d ' ')
[ -n "$pid" ] && [ "$(cat "/proc/$pid/comm" 2> /dev/null)" = Xvfb ] || rm -f "/tmp/.X$D-lock" "/tmp/.X11-unix/X$D"
(Xvfb ":$D" -screen 0 1280x720x24 -nolisten tcp > /dev/null 2>&1 &)
for _ in $(seq 1 40); do answers && exit 0; sleep 0.25; done
echo "Display :$D didn't start." >&2
exit 1
