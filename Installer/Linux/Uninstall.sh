#!/usr/bin/env bash
# Run this to remove Junimotone: in a terminal, "bash Uninstall.sh", or from a file manager that runs scripts.
# A plain script, like everything in this folder.
cd "$(dirname "$0")" || exit 1

# Started from a file manager, with no terminal to show anything in: open one and start again there.
# (Not when there's no desktop to open it on, or when something else is reading the output.)
if [ ! -t 0 ] && [ ! -t 1 ] && [ -z "${JUNIMOTONE_IN_TERMINAL-}" ] && [ -n "${DISPLAY-}${WAYLAND_DISPLAY-}" ]; then
    export JUNIMOTONE_IN_TERMINAL=1
    for terminal in x-terminal-emulator konsole gnome-terminal alacritty kitty xterm; do
        command -v "$terminal" > /dev/null 2>&1 || continue
        case "$terminal" in
            gnome-terminal) exec "$terminal" -- bash "$PWD/Uninstall.sh" "$@" ;;
            kitty) exec "$terminal" bash "$PWD/Uninstall.sh" "$@" ;;
            *) exec "$terminal" -e bash "$PWD/Uninstall.sh" "$@" ;;
        esac
    done
    # No terminal program that this knows how to start. Say so where a desktop will show it, and carry on
    # here: with nobody to answer its questions it stops at the first one, changing nothing.
    command -v notify-send > /dev/null 2>&1 &&
        notify-send --app-name='Junimotone' --urgency=critical "Open a terminal in this folder and type: bash Uninstall.sh"
    unset JUNIMOTONE_IN_TERMINAL
fi

if [ ! -f files/setup.sh ]; then
    echo "The installer's files are missing. If you opened the zip, unzip it first,"
    echo "then run Uninstall.sh from the unzipped folder."
    exit 1
fi
bash files/setup.sh --uninstall "$@"
code=$?
echo
# (In a window that was opened just for this, there'd be no time to read any of it.)
if [ -t 0 ] && [ -n "${JUNIMOTONE_IN_TERMINAL-}" ]; then
    read -r -p 'Press Enter to close this window.' _
else
    echo 'Done.'
fi
exit $code
