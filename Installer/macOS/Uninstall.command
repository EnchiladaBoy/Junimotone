#!/bin/bash
# Double-click to remove Junimotone. A plain script, like everything in this folder.
cd "$(dirname "$0")" || exit 1
if [ ! -f files/setup.sh ]; then
    echo "The installer's files are missing. If you opened the zip, unzip it first,"
    echo "then run Uninstall.command from the unzipped folder."
    exit 1
fi
/bin/bash files/setup.sh --uninstall "$@"
code=$?
echo
echo "You can close this window."
exit $code
