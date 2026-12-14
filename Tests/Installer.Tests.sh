#!/bin/bash
# Tests for Installer/unix/setup.sh, the installer for the Mac and for Linux, and for the files that start
# it on each. Runs the real script against fake game, Steam and home folders in a temporary directory, so
# it's safe to run anywhere: bash Tests/Installer.Tests.sh
# Both installers are tested wherever this runs (the script is told which kind of computer it's on). On a
# Mac that checks the bash 3.2 and BSD tools Mac players have; on Linux, the GNU ones.
# Doesn't cover what needs the real thing: SMAPI's own installer, Rosetta, a double-click in Finder.
# The real home folder, Steam settings and game are never touched: all are faked, and so are the programs
# the installer calls that would look at or change the Mac (ps, curl, xattr, arch, softwareupdate, uname).
#
# shellcheck disable=SC2319  # "[ test ]; expect $? ..." is how every check here is written
# shellcheck disable=SC2012  # names_in lists folders whose names these tests choose

repo=$(cd "$(dirname "$0")/.." && pwd -P)
mac_source="$repo/Installer/macOS"
linux_source="$repo/Installer/Linux"
shared_script="$repo/Installer/unix/setup.sh"
failures=0
out=''
code=0

pass() { printf '  ok    %s\n' "$1"; }

flunk() {
    failures=$((failures + 1))
    printf '  FAIL  %s\n' "$1"
    if [ -n "${2-}" ]; then printf '%s\n' "$2" | sed -e 's/^/        | /'; fi
}

# expect <result of the test just run> <what it shows> [text to print if it failed]
expect() {
    if [ "$1" -eq 0 ]; then pass "$2"; else flunk "$2" "${3-}"; fi
}

has() { printf '%s\n' "$1" | grep -q -E -- "$2"; }
lacks() { ! has "$1" "$2"; }
names_in() { ls -A "$1" 2> /dev/null | LC_ALL=C sort | tr '\n' ' ' | sed -e 's/ $//'; }

root=$(mktemp -d "${TMPDIR:-/tmp}/junimotone-installer-tests.XXXXXXXX") || exit 1
root=$(cd "$root" && pwd -P)
trap 'rm -rf "$root"' EXIT
fake_home="$root/Home Folder"
config="$fake_home/.config"
state="$root/state"
shims="$root/shims"
mkdir -p "$fake_home" "$state" "$shims" "$root/tmp" "$root/disk"

# Stand-ins for the programs the installer calls. Files in $state say how they behave.
real_uname=$(command -v uname)
cat > "$shims/ps" << 'EOF'
#!/bin/bash
cat "$JT_STATE/ps" 2> /dev/null
exit 0
EOF
cat > "$shims/curl" << 'EOF'
#!/bin/bash
target=''; url=''
while [ $# -gt 0 ]; do
    case "$1" in
        -o) target=$2; shift ;;
        -H) shift ;;
        -*) ;;
        *) url=$1 ;;
    esac
    shift
done
echo "$url" >> "$JT_STATE/curl.log"
[ -e "$JT_STATE/offline" ] && exit 6
if [ -n "$target" ]; then
    cp "$JT_STATE/smapi.zip" "$target"
else
    cat "$JT_STATE/release.json"
fi
EOF
cat > "$shims/xattr" << 'EOF'
#!/bin/bash
echo "$*" >> "$JT_STATE/xattr.log"
exit 0
EOF
cat > "$shims/arch" << 'EOF'
#!/bin/bash
[ -e "$JT_STATE/no-rosetta" ] && exit 1
exit 0
EOF
cat > "$shims/softwareupdate" << 'EOF'
#!/bin/bash
echo "$*" >> "$JT_STATE/softwareupdate.log"
rm -f "$JT_STATE/no-rosetta"
exit 0
EOF
# (Which kind of computer this is: the one the test asks for, whatever it really is. A Mac unless
# $state/platform says linux; an Intel chip unless $state/apple-chip is there.)
cat > "$shims/uname" << EOF
#!/bin/bash
if [ "\$1" = -s ]; then
    if [ "\$(cat "\$JT_STATE/platform" 2> /dev/null)" = linux ]; then echo Linux; else echo Darwin; fi
    exit 0
fi
if [ "\$1" = -m ]; then
    if [ -e "\$JT_STATE/apple-chip" ]; then echo arm64; else echo x86_64; fi
    exit 0
fi
exec "$real_uname" "\$@"
EOF
chmod +x "$shims"/*

# Run the installer. $1 holds the answers typed at its questions, one per line (it's always given input,
# so it can't hang). The rest are its arguments. Its output goes in $out and its exit code in $code.
run_setup() {
    local script=$1 answers=$2
    shift 2
    out=$(printf '%s\n' "$answers" | env HOME="$fake_home" XDG_CONFIG_HOME="$config" TMPDIR="$root/tmp" \
        JUNIMOTONE_TEST_ROOT="$root/disk" JT_STATE="$state" PATH="$shims:$PATH" "$BASH" "$script" "$@" 2>&1)
    code=$?
}

# Lay out an installer like the release zip: files/setup.sh plus files/Junimotone/ (manifest and a
# stand-in dll). Prints the path of setup.sh.
new_installer() {
    local dir=$1
    mkdir -p "$dir/files"
    if [ "${3-}" = linux ]; then
        cp "$linux_source/Install.sh" "$linux_source/Uninstall.sh" "$dir/"
    else
        cp "$mac_source/Install.command" "$mac_source/Uninstall.command" "$dir/"
    fi
    cp "$shared_script" "$dir/files/"
    if [ "${2-}" != without-mod ]; then
        mkdir -p "$dir/files/Junimotone"
        cp "$repo/Junimotone/manifest.json" "$dir/files/Junimotone/"
        echo 'new dll' > "$dir/files/Junimotone/Junimotone.dll"
    fi
    printf '%s\n' "$dir/files/setup.sh"
}

# A copy of the game the way it is on Linux: everything in the one folder. Prints that folder.
new_linux_game() {
    local program=$1
    mkdir -p "$program/Content"
    echo 'game' > "$program/Stardew Valley.dll"
    printf '#!/bin/bash\n./"Stardew Valley" $@\n' > "$program/StardewValley"
    chmod +x "$program/StardewValley"
    if [ "${2-}" != without-smapi ]; then
        mkdir -p "$program/Mods"
        echo 'smapi' > "$program/StardewModdingAPI.dll"
    fi
    printf '%s\n' "$program"
}

# A copy of the game laid out the way Steam does on a Mac. Prints its program folder (Contents/MacOS).
new_game() {
    local dir=$1 program="$1/Contents/MacOS"
    mkdir -p "$program" "$dir/Contents/Resources/Content"
    echo 'game' > "$program/Stardew Valley.dll"
    printf '#!/bin/bash\n./"Stardew Valley" $@\n' > "$program/StardewValley"
    chmod +x "$program/StardewValley"
    echo '413150' > "$program/steam_appid.txt"
    if [ "${2-}" != without-smapi ]; then
        mkdir -p "$program/Mods"
        echo 'smapi' > "$program/StardewModdingAPI.dll"
    fi
    printf '%s\n' "$program"
}

# A mod that is only a manifest, named after its folder.
new_manifest() {
    mkdir -p "$1"
    printf '{ "Name": "%s", "UniqueID": "%s", "Version": "%s" }\n' "$(basename "$1")" "$2" "${3:-1.0.0}" > "$1/manifest.json"
}

# Everything SMAPI's installer puts in a Mac game folder (its launcher in place of the game's, with the
# game's kept as a backup), plus what SMAPI writes while running.
add_smapi() {
    local program=$1 file
    for file in StardewModdingAPI StardewModdingAPI.dll StardewModdingAPI.deps.json StardewModdingAPI.runtimeconfig.json StardewModdingAPI.xml; do
        echo 'smapi' > "$program/$file"
    done
    if [ ! -e "$program/StardewValley-original" ]; then mv "$program/StardewValley" "$program/StardewValley-original"; fi
    printf '#!/bin/bash\n./StardewModdingAPI "$@"\n' > "$program/StardewValley"
    mkdir -p "$program/smapi-internal" "$program/Mods/SaveBackup/backups" "$program/Mods/.cache"
    echo '{}' > "$program/smapi-internal/config.user.json"
    new_manifest "$program/Mods/ConsoleCommands" 'SMAPI.ConsoleCommands'
    new_manifest "$program/Mods/SaveBackup" 'SMAPI.SaveBackup'
    echo 'backup' > "$program/Mods/SaveBackup/backups/2026-12-09 - SAVES.zip"
    mkdir -p "$config/StardewValley/ErrorLogs" "$config/StardewValley/.smapi/mod-data" "$config/StardewValley/Saves/Farm_123"
    echo 'log' > "$config/StardewValley/ErrorLogs/SMAPI-latest.txt"
    echo 'log' > "$config/StardewValley/ErrorLogs/SMAPI-crash.txt"
    echo 'not SMAPI' > "$config/StardewValley/ErrorLogs/game-crash.txt"
    echo 'save' > "$config/StardewValley/Saves/Farm_123/Farm_123"
}

# How many copies of a mod are under a game's Mods folder (by ID, which isn't case-sensitive).
copies() {
    local id=${2:-EnchiladaBoy.Junimotone}
    [ -d "$1/Mods" ] || { echo 0; return; }
    find "$1/Mods" -type f -name manifest.json -exec grep -l -i "\"$id\"" {} + 2> /dev/null | grep -c .
}

# A fake Steam with a launch option that starts SMAPI, next to another game's option.
new_steam_with_launch_option() {
    mkdir -p "$1/userdata/12345/config"
    printf '"UserLocalConfigStore"\n{\n\t"apps"\n\t{\n\t\t"413150"\n\t\t{\n\t\t\t"LaunchOptions"\t\t"\\"/Games/Stardew Valley/Contents/MacOS/StardewModdingAPI\\" %%command%%"\n\t\t}\n\t\t"440"\n\t\t{\n\t\t\t"LaunchOptions"\t\t"-novid"\n\t\t}\n\t}\n}\n' \
        > "$1/userdata/12345/config/localconfig.vdf"
}

setup=$(new_installer "$root/Junimotone installer")
game=$(new_game "$root/Games/Stardew Valley")
mod="$game/Mods/Junimotone"

echo 'Fresh install'
run_setup "$setup" '' --game-path "$game" --yes
[ "$code" -eq 0 ]; expect $? 'exits 0' "$out"
[ -f "$mod/manifest.json" ] && [ -f "$mod/Junimotone.dll" ]; expect $? 'copies the mod into Mods/Junimotone' "$out"
has "$out" 'is installed in'; expect $? 'says it was installed' "$out"
has "$out" 'start the game with'; expect $? 'says how to start the game with mods' "$out"
has "$out" 'hold fn'; expect $? 'says the F keys need fn on a Mac laptop' "$out"

echo 'Update keeps settings and clears old files'
echo '{ "AutoFishing": false }' > "$mod/config.json"
echo 'old dll' > "$mod/Junimotone.dll"
echo 'old' > "$mod/leftover.txt"
run_setup "$setup" '' --game-path "$game" --yes
[ "$code" -eq 0 ]; expect $? 'exits 0' "$out"
grep -q false "$mod/config.json"; expect $? 'keeps config.json'
grep -q 'new dll' "$mod/Junimotone.dll"; expect $? 'replaces the dll'
[ ! -e "$mod/leftover.txt" ]; expect $? 'removes files the new version does not have'
has "$out" 'is updated' && has "$out" 'settings were kept'; expect $? 'says it updated and kept settings' "$out"

echo 'Moved, duplicated and old copies'
mkdir -p "$game/Mods/Gameplay"
mv "$mod" "$game/Mods/Gameplay/Junimotone"
new_manifest "$game/Mods/Duplicate" 'ENCHILADABOY.junimotone'
new_manifest "$game/Mods/PerfectFishing" 'local.PerfectFishing'
new_manifest "$game/Mods/Other Mod" 'someone.OtherMod'
run_setup "$setup" '' --game-path "$game" --yes
[ "$code" -eq 0 ]; expect $? 'exits 0' "$out"
[ "$(copies "$game")" -eq 1 ]; expect $? 'leaves exactly one copy (IDs are not case-sensitive)' "$out"
[ "$(copies "$game" 'local.PerfectFishing')" -eq 0 ]; expect $? 'removes the old Perfect Fishing mod' "$out"
[ -f "$game/Mods/Other Mod/manifest.json" ]; expect $? 'leaves other mods alone'

echo 'Renamed from Stardew Assist'
renamed_game=$(new_game "$root/Games/Renamed")
old_mod="$renamed_game/Mods/StardewAssist"
new_mod="$renamed_game/Mods/Junimotone"
new_manifest "$old_mod" 'local.StardewAssist'
echo 'old dll' > "$old_mod/StardewAssist.dll"
echo '{ "AutoFishing": false }' > "$old_mod/config.json"
run_setup "$setup" '' --game-path "$renamed_game" --yes
[ "$code" -eq 0 ]; expect $? 'exits 0' "$out"
[ ! -e "$old_mod" ]; expect $? 'removes the Stardew Assist folder' "$out"
[ "$(copies "$renamed_game")" -eq 1 ] && [ -f "$new_mod/Junimotone.dll" ]; expect $? 'installs Junimotone in its place' "$out"
grep -q false "$new_mod/config.json" 2> /dev/null; expect $? 'carries the settings over'
has "$out" 'is now called Junimotone' && has "$out" 'is updated' && has "$out" 'settings were kept'
expect $? 'says it was renamed, updated, and kept settings' "$out"

echo 'Renamed, with both copies present'
new_manifest "$old_mod" 'local.StardewAssist'
echo '{ "AutoFishing": true }' > "$old_mod/config.json"
run_setup "$setup" '' --game-path "$renamed_game" --yes
[ "$code" -eq 0 ] && [ ! -e "$old_mod" ]; expect $? 'removes the old copy' "$out"
grep -q false "$new_mod/config.json"; expect $? 'keeps the settings Junimotone already has'

echo 'Uninstall removes a copy under the old name'
new_manifest "$old_mod" 'local.StardewAssist'
run_setup "$setup" '' --uninstall --game-path "$renamed_game" --yes --keep-smapi
[ "$code" -eq 0 ] && [ ! -e "$old_mod" ] && [ ! -e "$new_mod" ]; expect $? 'removes both' "$out"

echo 'Test Save add-on'
addon_game=$(new_game "$root/Games/Addon")
addon="$addon_game/Mods/JunimotoneTestSave"
new_manifest "$addon" 'EnchiladaBoy.JunimotoneTestSave'
run_setup "$setup" '' --game-path "$addon_game" --yes
[ "$code" -eq 0 ] && [ -f "$addon/manifest.json" ]; expect $? 'install leaves the add-on in place' "$out"
has "$out" 'Junimotone Test Save add-on' && has "$out" 'is version 1\.0\.0'; expect $? 'says the add-on is from another version' "$out"
mod_version=$(sed -n -E 's/.*"Version"[[:space:]]*:[[:space:]]*"([^"]+)".*/\1/p' "$repo/Junimotone/manifest.json" | head -n 1)
new_manifest "$addon" 'EnchiladaBoy.JunimotoneTestSave' "$mod_version"
run_setup "$setup" '' --game-path "$addon_game" --yes
[ "$code" -eq 0 ] && lacks "$out" 'add-on'; expect $? 'says nothing when the add-on is the same version' "$out"
[ ! -e "$addon_game/Mods/Junimotone/JunimotoneTestSave.dll" ]; expect $? 'the installer does not install the add-on'
run_setup "$setup" '' --uninstall --game-path "$addon_game" --yes --keep-smapi
[ "$code" -eq 0 ] && [ ! -e "$addon" ] && [ ! -e "$addon_game/Mods/Junimotone" ]; expect $? 'uninstall removes the mod and the add-on' "$out"

echo 'Game path forms'
run_setup "$setup" '' --game-path "\"$game/Stardew Valley.dll\"" --yes
[ "$code" -eq 0 ]; expect $? 'accepts a quoted path to a file in the game folder' "$out"
run_setup "$setup" '' --game-path "$root/Games/Stardew Valley" --yes
[ "$code" -eq 0 ] && has "$out" "in $game/Mods/"; expect $? 'accepts the Stardew Valley folder around Contents/MacOS' "$out"
run_setup "$setup" '' --game-path "$root/Games/Stardew Valley/Contents/" --yes
[ "$code" -eq 0 ]; expect $? 'accepts the Contents folder, with a slash on the end' "$out"
home_game=$(new_game "$fake_home/Games/Stardew Valley")
run_setup "$setup" '' "--game-path=~/Games/Stardew Valley" --yes
[ "$code" -eq 0 ] && [ "$(copies "$home_game")" -eq 1 ]; expect $? 'accepts a path that starts with ~' "$out"
rm -rf "$fake_home/Games"
run_setup "$setup" '' --game-path "$root/nowhere" --yes
[ "$code" -eq 1 ] && has "$out" "There's no Stardew Valley"; expect $? 'rejects a folder without the game' "$out"
run_setup "$setup" '' --game-path
[ "$code" -eq 1 ] && has "$out" 'needs the game folder'; expect $? 'says so when --game-path has nothing after it' "$out"
run_setup "$setup" '' --frobnicate
[ "$code" -eq 1 ] && has "$out" 'Unknown option'; expect $? 'rejects an option it does not know' "$out"
run_setup "$setup" '' --help
[ "$code" -eq 0 ] && has "$out" '--keep-smapi' && lacks "$out" '^#'; expect $? '--help lists the options' "$out"

echo 'No SMAPI, user declines the download'
bare=$(new_game "$root/Games/No SMAPI" without-smapi)
run_setup "$setup" 'n' --game-path "$bare"
[ "$code" -eq 0 ]; expect $? 'exits 0' "$out"
has "$out" "isn't installed yet" && has "$out" "won't load until SMAPI"; expect $? 'explains SMAPI is needed' "$out"
has "$out" 'install on macOS.command'; expect $? "points at SMAPI's own Mac installer" "$out"
[ "$(copies "$bare")" -eq 1 ]; expect $? 'still installs the mod'
[ ! -e "$state/curl.log" ]; expect $? 'downloads nothing'

echo 'No SMAPI, and the download fails'
fresh=$(new_game "$root/Games/Fresh" without-smapi)
touch "$state/offline"
run_setup "$setup" '' --game-path "$fresh" --yes
[ "$code" -eq 0 ] && has "$out" "Couldn't install SMAPI: couldn't reach GitHub"; expect $? 'says it could not reach GitHub' "$out"
has "$out" "won't load until SMAPI" && [ "$(copies "$fresh")" -eq 1 ]; expect $? 'still installs the mod, and says SMAPI is missing' "$out"
rm -f "$state/offline" "$state/curl.log"

echo 'No SMAPI: download it and run its installer'
if command -v zip > /dev/null 2>&1 && command -v unzip > /dev/null 2>&1; then
    # A stand-in for SMAPI's download: a zip with an installer for each kind of computer, as the real one
    # has. Each does what the real one does to a game folder (and, like the real one, leaves a folder
    # behind in the temporary folder), and notes which of them it was.
    fake_smapi="$root/fake-smapi/SMAPI 9.9.9 installer"
    mkdir -p "$fake_smapi/internal/macOS" "$fake_smapi/internal/linux" "$fake_smapi/internal/windows"
    echo 'wrong one' > "$fake_smapi/internal/windows/SMAPI.Installer.exe"
    cat > "$fake_smapi/internal/macOS/SMAPI.Installer" << 'EOF'
#!/bin/bash
basename "$(dirname "$0")" > "$JT_STATE/smapi-flavour"
printf '%s\n' "$@" >> "$JT_STATE/smapi-installer.log"
game=''
while [ $# -gt 0 ]; do
    if [ "$1" = --game-path ]; then game=$2; shift; fi
    shift
done
echo "Fake SMAPI installer: installing into $game"
mkdir -p "$TMPDIR/SMAPI-installer-0123abcd" "$game/smapi-internal" "$game/Mods/ConsoleCommands" "$game/Mods/SaveBackup"
for file in StardewModdingAPI StardewModdingAPI.dll StardewModdingAPI.deps.json StardewModdingAPI.runtimeconfig.json; do
    echo smapi > "$game/$file"
done
printf 'F\000i\000l\000e\000V\000e\000r\000s\000i\000o\000n\000\000\0004\000.\0005\000.\0002\000.\0000\000\000' > "$game/StardewModdingAPI.dll"
mv "$game/StardewValley" "$game/StardewValley-original"
printf '#!/bin/bash\n./StardewModdingAPI "$@"\n' > "$game/StardewValley"
echo '{ "Name": "Console Commands", "UniqueID": "SMAPI.ConsoleCommands", "Version": "9.9.9" }' > "$game/Mods/ConsoleCommands/manifest.json"
echo '{ "Name": "Save Backup", "UniqueID": "SMAPI.SaveBackup", "Version": "9.9.9" }' > "$game/Mods/SaveBackup/manifest.json"
EOF
    cp "$fake_smapi/internal/macOS/SMAPI.Installer" "$fake_smapi/internal/linux/SMAPI.Installer"
    # Not marked as programs, the way a zip made on Windows would have it.
    chmod -x "$fake_smapi/internal/macOS/SMAPI.Installer" "$fake_smapi/internal/linux/SMAPI.Installer"
    (cd "$root/fake-smapi" && zip -q -r "$state/smapi.zip" .)
    printf '{\n  "tag_name": "9.9.9",\n  "assets": [\n    { "name": "SMAPI-9.9.9-installer-double-zipped.zip", "browser_download_url": "https://github.com/Pathoschild/SMAPI/releases/download/9.9.9/SMAPI-9.9.9-installer-double-zipped.zip" },\n    { "name": "SMAPI-9.9.9-installer.zip", "browser_download_url": "https://github.com/Pathoschild/SMAPI/releases/download/9.9.9/SMAPI-9.9.9-installer.zip" }\n  ]\n}\n' > "$state/release.json"

    run_setup "$setup" '' --game-path "$fresh"
    [ "$code" -eq 0 ]; expect $? 'exits 0 (Return takes the default, yes)' "$out"
    grep -q 'api.github.com/repos/Pathoschild/SMAPI/releases/latest' "$state/curl.log" &&
        grep -q '/SMAPI-9.9.9-installer.zip$' "$state/curl.log"
    expect $? 'asks GitHub for the latest release and downloads its installer zip (not the double-zipped one)' "$(cat "$state/curl.log" 2>&1)"
    [ "$(tr '\n' ' ' < "$state/smapi-installer.log")" = "--install --game-path $fresh --no-prompt " ]
    expect $? "runs SMAPI's installer for this game folder, without questions" "$(cat "$state/smapi-installer.log" 2>&1)"
    [ "$(cat "$state/smapi-flavour" 2> /dev/null)" = macOS ]; expect $? "and it's the Mac one of the three in the download" "$(cat "$state/smapi-flavour" 2>&1)"
    has "$out" 'SMAPI is installed. Back to the Junimotone installer'; expect $? 'says SMAPI went in' "$out"
    has "$out" 'start the game the way you always do'; expect $? 'says Steam now starts the game with mods' "$out"
    [ "$(copies "$fresh")" -eq 1 ]; expect $? 'installs the mod'
    [ -z "$(names_in "$root/tmp")" ]; expect $? 'leaves nothing in the temporary folder' "$(names_in "$root/tmp")"
    run_setup "$setup" '' --game-path "$fresh" --yes
    [ "$code" -eq 0 ] && has "$out" 'SMAPI 4\.5\.2 is installed'; expect $? "reads SMAPI's version from its file the next time" "$out"

    echo 'SMAPI too old'
    printf 'xxFileVersion3.18.6.0xx' > "$fresh/StardewModdingAPI.dll"
    run_setup "$setup" 'n' --game-path "$fresh"
    [ "$code" -eq 0 ] && has "$out" 'SMAPI 3\.18\.6 is too old'; expect $? 'offers to update it' "$out"

    echo 'An Apple chip without Rosetta'
    rosetta=$(new_game "$root/Games/Rosetta" without-smapi)
    touch "$state/apple-chip" "$state/no-rosetta"
    run_setup "$setup" "$(printf 'y\nn')" --game-path "$rosetta"
    [ "$code" -eq 0 ] && has "$out" 'it needs Rosetta' && [ ! -e "$state/softwareupdate.log" ] && [ ! -e "$rosetta/StardewModdingAPI.dll" ]
    expect $? 'answering no to Rosetta leaves SMAPI out and says why' "$out"
    run_setup "$setup" "$(printf 'y\ny')" --game-path "$rosetta"
    [ "$code" -eq 0 ] && grep -q -- '--install-rosetta' "$state/softwareupdate.log" 2> /dev/null && [ -f "$rosetta/StardewModdingAPI.dll" ]
    expect $? 'answering yes installs Rosetta through Software Update, then SMAPI' "$out"
    rm -f "$state/apple-chip" "$state/no-rosetta"
else
    echo '  skipped: these need the zip and unzip tools'
fi

echo 'Installer unzipped inside Mods'
inside=$(new_installer "$game/Mods/Junimotone installer")
run_setup "$inside" '' --game-path "$game" --yes
[ "$code" -eq 1 ] && has "$out" "inside the game's Mods folder"; expect $? 'refuses and says to move it' "$out"
rm -rf "$game/Mods/Junimotone installer"

echo 'Installer without the mod files'
empty=$(new_installer "$root/Broken installer" without-mod)
run_setup "$empty" '' --game-path "$game" --yes
[ "$code" -eq 1 ] && has "$out" 'unzip it first'; expect $? 'says to unzip first' "$out"

echo 'The double-click files'
out=$(printf '\n' | env HOME="$fake_home" XDG_CONFIG_HOME="$config" TMPDIR="$root/tmp" JUNIMOTONE_TEST_ROOT="$root/disk" JT_STATE="$state" PATH="$shims:$PATH" \
    "$BASH" "$root/Junimotone installer/Install.command" --game-path "$game" --yes 2>&1)
code=$?
[ "$code" -eq 0 ] && has "$out" 'is updated in' && has "$out" 'You can close this window'; expect $? 'Install.command runs the installer from its own folder' "$out"
mkdir -p "$root/Just the command"
cp "$mac_source/Uninstall.command" "$root/Just the command/"
out=$("$BASH" "$root/Just the command/Uninstall.command" 2>&1)
code=$?
[ "$code" -eq 1 ] && has "$out" 'unzip it first'; expect $? 'Uninstall.command without its files says to unzip first' "$out"
[ -x "$mac_source/Install.command" ] && [ -x "$mac_source/Uninstall.command" ]; expect $? 'both are marked as programs, so a double-click runs them'

echo 'The game is running'
echo '/Users/someone/Library/Application Support/Steam/steamapps/common/Stardew Valley/Contents/MacOS/StardewModdingAPI' > "$state/ps"
run_setup "$setup" '' --game-path "$game" --yes
[ "$code" -eq 1 ] && has "$out" 'Stardew Valley is running'; expect $? 'with --yes, stops and says to close it' "$out"
run_setup "$setup" 'q' --game-path "$game"
[ "$code" -eq 0 ] && has "$out" 'Cancelled'; expect $? 'otherwise waits, and q cancels' "$out"
printf '%s\n' '/usr/libexec/something' './Stardew Valley' > "$state/ps"
run_setup "$setup" '' --uninstall --game-path "$game" --yes
[ "$code" -eq 1 ] && has "$out" 'Stardew Valley is running'; expect $? 'notices the game started without SMAPI too, and when uninstalling' "$out"
printf '%s\n' '/Applications/Stardew Valley Planner.app/Contents/MacOS/Planner' '/bin/bash' > "$state/ps"
run_setup "$setup" '' --game-path "$game" --yes
[ "$code" -eq 0 ]; expect $? 'is not fooled by other programs' "$out"
rm -f "$state/ps"

echo 'Uninstall with another mod that needs SMAPI'
run_setup "$setup" "$(printf 'n\nn')" --uninstall --game-path "$game"
[ "$code" -eq 0 ] && has "$out" 'Other Mod' && has "$out" 'Nothing was removed'; expect $? 'lists the other mod; answering no removes nothing' "$out"
[ "$(copies "$game")" -eq 1 ]; expect $? 'mod still there after answering no'
run_setup "$setup" "$(printf 'n\ny')" --uninstall --game-path "$game"
[ "$code" -eq 0 ] && has "$out" 'is removed'; expect $? 'keeping SMAPI, then yes, removes the mod' "$out"
[ "$(copies "$game")" -eq 0 ]; expect $? 'no copy left'
[ -f "$game/StardewModdingAPI.dll" ]; expect $? 'SMAPI kept'
[ -f "$game/Mods/Other Mod/manifest.json" ]; expect $? 'leaves other mods alone'
has "$out" 'left installed for your other mods'; expect $? 'says SMAPI was kept for the other mods' "$out"
run_setup "$setup" '' --uninstall --game-path "$game" --yes
[ "$code" -eq 0 ] && has "$out" 'nothing to remove'; expect $? 'uninstalling again (keeping SMAPI) says there is nothing to remove' "$out"

echo 'Full uninstall: mod, SMAPI and everything it added'
full=$(new_game "$root/Games/Full/steamapps/common/Stardew Valley")
add_smapi "$full"
run_setup "$setup" '' --game-path "$full" --yes
[ "$code" -eq 0 ] && has "$out" 'start the game the way you always do'; expect $? "install notices SMAPI's launcher is in place" "$out"
touch "$full/Mods/.DS_Store"
run_setup "$setup" '' --uninstall --game-path "$full" --yes
[ "$code" -eq 0 ] && has "$out" 'and SMAPI are removed'; expect $? 'exits 0 and says both are removed' "$out"
has "$out" 'spare copies of your saves'; expect $? 'warns that Save Backup copies go too' "$out"
left=$(names_in "$full")
[ "$left" = 'Stardew Valley.dll StardewValley steam_appid.txt' ]
expect $? 'game folder is back to just the game (no SMAPI files, no Mods; steam_appid.txt, which is the game'"'"'s, stays)' "$left"
grep -q '"Stardew Valley"' "$full/StardewValley" && [ -x "$full/StardewValley" ]; expect $? "the game's own launcher is back" "$(cat "$full/StardewValley")"
logs=$(names_in "$config/StardewValley/ErrorLogs")
[ "$logs" = 'game-crash.txt' ]; expect $? "removes SMAPI logs, keeps the game's own" "$logs"
[ ! -e "$config/StardewValley/.smapi" ]; expect $? "removes SMAPI's data folder"
[ -f "$config/StardewValley/Saves/Farm_123/Farm_123" ]; expect $? 'keeps saves'
run_setup "$setup" '' --uninstall --game-path "$full" --yes
[ "$code" -eq 0 ] && has "$out" 'nothing to remove'; expect $? 'uninstalling again says there is nothing to remove' "$out"

echo 'Uninstall choosing to remove SMAPI despite another mod'
shared=$(new_game "$root/Games/Shared")
add_smapi "$shared"
new_manifest "$shared/Mods/Other Mod" 'someone.OtherMod'
run_setup "$setup" '' --game-path "$shared" --yes
run_setup "$setup" "$(printf 'y\ny')" --uninstall --game-path "$shared"
[ "$code" -eq 0 ] && has "$out" 'and SMAPI are removed'; expect $? 'removes the mod and SMAPI' "$out"
[ ! -e "$shared/smapi-internal" ] && [ ! -e "$shared/Mods/SaveBackup" ]; expect $? 'SMAPI files and built-in mods gone'
[ -f "$shared/Mods/Other Mod/manifest.json" ]; expect $? 'other mod (and so Mods) stays'
[ -e "$config/StardewValley/.smapi" ]; expect $? "keeps SMAPI's data folder, which the other mod may use"
[ ! -e "$shared/StardewValley-original" ] && grep -q '"Stardew Valley"' "$shared/StardewValley"; expect $? "the game's own launcher is back"

echo 'Uninstall with --keep-smapi'
keep=$(new_game "$root/Games/Keep")
add_smapi "$keep"
run_setup "$setup" '' --game-path "$keep" --yes
run_setup "$setup" '' --uninstall --game-path "$keep" --keep-smapi --yes
[ "$code" -eq 0 ] && has "$out" 'left installed, as asked'; expect $? 'removes only the mod' "$out"
[ "$(copies "$keep")" -eq 0 ] && [ -d "$keep/Mods/SaveBackup" ]; expect $? "mod gone, SMAPI's built-in mods stay"
grep -q 'StardewModdingAPI' "$keep/StardewValley" && [ -f "$keep/StardewValley-original" ]; expect $? "leaves SMAPI's launcher, since SMAPI is still there"

echo "Uninstall when the game's own launcher is missing"
stuck=$(new_game "$root/Games/Stuck")
add_smapi "$stuck"
rm -f "$stuck/StardewValley-original"
run_setup "$setup" '' --game-path "$stuck" --yes
run_setup "$setup" '' --uninstall --game-path "$stuck" --yes
[ "$code" -eq 0 ] && has "$out" 'Verify integrity of game files'; expect $? 'removes SMAPI and says how to get the launcher back' "$out"

echo 'Uninstall with a Steam launch option that starts SMAPI'
steam="$root/Steam with option"
new_steam_with_launch_option "$steam"
before=$(cat "$steam/userdata/12345/config/localconfig.vdf")
option_game=$(new_game "$root/Games/Option")
add_smapi "$option_game"
run_setup "$setup" '' --game-path "$option_game" --yes
run_setup "$setup" '' --uninstall --game-path "$option_game" --steam-path "$steam" --keep-smapi --yes
[ "$code" -eq 0 ] && lacks "$out" 'Launch Options'; expect $? 'says nothing about it while SMAPI stays' "$out"
run_setup "$setup" '' --uninstall --game-path "$option_game" --steam-path "$steam" --yes
[ "$code" -eq 0 ] && has "$out" 'clear' && has "$out" 'Launch Options'; expect $? 'once SMAPI is gone, says to clear it' "$out"
[ "$(cat "$steam/userdata/12345/config/localconfig.vdf")" = "$before" ]; expect $? "leaves Steam's settings file alone"

echo 'Game not found'
run_setup "$setup" '' --yes
[ "$code" -eq 1 ] && has "$out" '--game-path'; expect $? 'with --yes, says to pass --game-path' "$out"
run_setup "$setup" ''
[ "$code" -eq 0 ] && has "$out" 'Cancelled'; expect $? 'otherwise asks for the folder, and Return cancels' "$out"
dragged=$(printf '%s' "$root/Games/Stardew Valley" | sed -e 's/ /\\ /g')
run_setup "$setup" "$(printf '%s\n%s ' "$root/nowhere" "$dragged")"
[ "$code" -eq 0 ] && has "$out" "doesn't have" && [ "$(copies "$game")" -eq 1 ]
expect $? 'asks again after a wrong folder, and takes one dragged into the window (spaces written as "\ ")' "$out"

echo 'Finding the game'
steam_home="$fake_home/Library/Application Support/Steam"
first=$(new_game "$steam_home/steamapps/common/Stardew Valley")
run_setup "$setup" '' --yes
[ "$code" -eq 0 ] && has "$out" "Found it: $first" && [ "$(copies "$first")" -eq 1 ]; expect $? "finds it in Steam's own library" "$out"
second=$(new_game "$root/Other Drive/SteamLibrary/steamapps/common/Stardew Valley")
printf '"libraryfolders"\n{\n\t"0"\n\t{\n\t\t"path"\t\t"%s"\n\t\t"apps"\n\t\t{\n\t\t\t"413150"\t\t"123"\n\t\t}\n\t}\n\t"1"\n\t{\n\t\t"path"\t\t"%s"\n\t}\n}\n' \
    "$steam_home" "$root/Other Drive/SteamLibrary" > "$steam_home/steamapps/libraryfolders.vdf"
run_setup "$setup" '2'
[ "$code" -eq 0 ] && has "$out" 'more than one copy' && [ "$(copies "$second")" -eq 1 ]
expect $? 'finds a second copy in another Steam library, asks which, and uses the answer' "$out"
run_setup "$setup" "$(printf 'x\n7\n1\ny')" --uninstall --keep-smapi
[ "$code" -eq 0 ] && [ "$(copies "$first")" -eq 0 ] && [ "$(copies "$second")" -eq 1 ]; expect $? 'asks again until the answer is one of the numbers' "$out"
rm -rf "$fake_home/Library"
run_setup "$setup" '' --steam-path "$root/Other Drive/SteamLibrary" --uninstall --keep-smapi --yes
[ "$code" -eq 0 ] && [ "$(copies "$second")" -eq 0 ]; expect $? 'looks in the folder given with --steam-path' "$out"
gog=$(new_game "$root/disk/Applications/Stardew Valley.app")
run_setup "$setup" '' --yes
[ "$code" -eq 0 ] && has "$out" "Found it: $gog"; expect $? 'finds the app in /Applications (GOG)' "$out"
rm -rf "$root/disk/Applications"
volume=$(new_game "$root/disk/Volumes/Games/SteamLibrary/steamapps/common/Stardew Valley")
run_setup "$setup" '' --yes
[ "$code" -eq 0 ] && has "$out" "Found it: $volume"; expect $? 'finds a Steam library on another drive' "$out"

#########
## The same installer on Linux
#########
echo linux > "$state/platform"
fake_home="$root/Linux Home"
config="$fake_home/.config"
mkdir -p "$fake_home"
rm -rf "$root/disk" "$state/curl.log" "$state/smapi-installer.log" "$state/smapi-flavour" "$state/softwareupdate.log"
mkdir -p "$root/disk"
lsetup=$(new_installer "$root/Junimotone for Linux" with-mod linux)

echo 'Linux: fresh install'
lgame=$(new_linux_game "$root/Linux Games/Stardew Valley")
run_setup "$lsetup" '' --game-path "$lgame" --yes
[ "$code" -eq 0 ] && [ -f "$lgame/Mods/Junimotone/manifest.json" ] && [ -f "$lgame/Mods/Junimotone/Junimotone.dll" ]
expect $? 'copies the mod into Mods/Junimotone, in the game folder itself' "$out"
has "$out" 'is installed in' && has "$out" 'start the game with'; expect $? 'says it was installed and how to start the game' "$out"
lacks "$out" 'hold fn' && lacks "$out" 'Finder' && lacks "$out" '\.command'; expect $? "says nothing that's only true of a Mac" "$out"
has "$out" 'Uninstall\.sh puts everything back'; expect $? 'names the Linux uninstaller' "$out"

echo 'Linux: finding the game'
run_setup "$lsetup" '' --yes
[ "$code" -eq 1 ] && has "$out" '--game-path'; expect $? "doesn't take a Mac's Steam folder for Steam" "$out"
usual=$(new_linux_game "$fake_home/.local/share/Steam/steamapps/common/Stardew Valley")
mkdir -p "$fake_home/.steam"
ln -s "$fake_home/.local/share/Steam" "$fake_home/.steam/steam"
ln -s "$fake_home/.local/share/Steam" "$fake_home/.steam/root"
run_setup "$lsetup" '' --yes
[ "$code" -eq 0 ] && has "$out" "Found it: $usual" && lacks "$out" 'more than one copy'
expect $? "finds it in Steam's usual folder, once, though that folder has three names" "$out"
rm -rf "$fake_home/.local" "$fake_home/.steam"
flatpak=$(new_linux_game "$fake_home/.var/app/com.valvesoftware.Steam/data/Steam/steamapps/common/Stardew Valley")
run_setup "$lsetup" '' --yes
[ "$code" -eq 0 ] && has "$out" "Found it: $flatpak"; expect $? 'finds it in Steam installed as a Flatpak' "$out"
rm -rf "$fake_home/.var"
snap=$(new_linux_game "$fake_home/snap/steam/common/.local/share/Steam/steamapps/common/Stardew Valley")
run_setup "$lsetup" '' --yes
[ "$code" -eq 0 ] && has "$out" "Found it: $snap"; expect $? 'finds it in Steam installed as a snap' "$out"
rm -rf "$fake_home/snap"
gog=$(new_linux_game "$fake_home/GOG Games/Stardew Valley/game")
run_setup "$lsetup" '' --yes
[ "$code" -eq 0 ] && has "$out" "Found it: $gog"; expect $? 'finds the GOG copy (its program files are in "game")' "$out"
run_setup "$lsetup" '' --game-path "$fake_home/GOG Games/Stardew Valley" --yes
[ "$code" -eq 0 ] && has "$out" "in $gog/Mods/"; expect $? 'and takes the GOG folder around "game" when given it' "$out"
rm -rf "$fake_home/GOG Games"
card=$(new_linux_game "$root/disk/run/media/deck/card/SteamLibrary/steamapps/common/Stardew Valley")
run_setup "$lsetup" '' --yes
[ "$code" -eq 0 ] && has "$out" "Found it: $card"; expect $? 'finds a Steam library on another drive' "$out"
rm -rf "$root/disk/run"
mkdir -p "$fake_home/.local/share/Steam/steamapps"
listed=$(new_linux_game "$root/Second Drive/Games/steamapps/common/Stardew Valley")
printf '"libraryfolders"\n{\n\t"0"\n\t{\n\t\t"path"\t\t"%s"\n\t}\n\t"1"\n\t{\n\t\t"path"\t\t"%s"\n\t}\n}\n' \
    "$fake_home/.local/share/Steam" "$root/Second Drive/Games" > "$fake_home/.local/share/Steam/steamapps/libraryfolders.vdf"
run_setup "$lsetup" '' --yes
[ "$code" -eq 0 ] && has "$out" "Found it: $listed"; expect $? "finds one in a library that Steam's own list names" "$out"
rm -rf "$fake_home/.local"

echo 'Linux: SMAPI'
bare=$(new_linux_game "$root/Linux Games/No SMAPI" without-smapi)
run_setup "$lsetup" 'n' --game-path "$bare"
[ "$code" -eq 0 ] && has "$out" 'install on Linux\.sh' && [ ! -e "$state/curl.log" ]; expect $? "declining points at SMAPI's own Linux installer" "$out"
if command -v zip > /dev/null 2>&1 && command -v unzip > /dev/null 2>&1; then
    # (An Apple chip would mean Rosetta on a Mac. Here it means nothing.)
    touch "$state/apple-chip" "$state/no-rosetta"
    run_setup "$lsetup" '' --game-path "$bare"
    [ "$code" -eq 0 ] && has "$out" 'SMAPI is installed. Back to the Junimotone installer' && [ "$(cat "$state/smapi-flavour" 2> /dev/null)" = linux ]
    expect $? "downloads SMAPI and runs the Linux one of its installers" "$out"
    [ "$(tr '\n' ' ' < "$state/smapi-installer.log")" = "--install --game-path $bare --no-prompt " ]; expect $? 'for this game folder, without questions' "$(cat "$state/smapi-installer.log" 2>&1)"
    lacks "$out" 'Rosetta' && [ ! -e "$state/softwareupdate.log" ]; expect $? 'with no word about Rosetta' "$out"
    has "$out" 'start the game the way you always do' && lacks "$out" 'GOG Galaxy'; expect $? 'says Steam now starts the game with mods' "$out"
    [ -z "$(names_in "$root/tmp")" ]; expect $? 'leaves nothing in the temporary folder' "$(names_in "$root/tmp")"
    rm -f "$state/apple-chip" "$state/no-rosetta"
else
    echo '  skipped: this needs the zip and unzip tools'
fi

echo 'Linux: the game is running'
echo 'StardewModdingA' > "$state/ps"
run_setup "$lsetup" '' --game-path "$lgame" --yes
[ "$code" -eq 1 ] && has "$out" 'Stardew Valley is running'; expect $? "notices SMAPI by the fifteen letters Linux keeps of its name" "$out"
echo 'Stardew Valley' > "$state/ps"
run_setup "$lsetup" 'q' --game-path "$lgame"
[ "$code" -eq 0 ] && has "$out" 'press Enter' && has "$out" 'Cancelled'; expect $? 'and the game itself; asks for Enter, not Return' "$out"
printf '%s\n' 'steam' 'steamwebhelper' 'bash' > "$state/ps"
run_setup "$lsetup" '' --game-path "$lgame" --yes
[ "$code" -eq 0 ]; expect $? 'is not fooled by Steam being open' "$out"
rm -f "$state/ps"

echo 'Linux: full uninstall'
lfull=$(new_linux_game "$root/Linux Games/Full")
add_smapi "$lfull"
run_setup "$lsetup" '' --game-path "$lfull" --yes
[ "$code" -eq 0 ] && has "$out" 'start the game the way you always do'; expect $? "install notices SMAPI's launcher is in place" "$out"
run_setup "$lsetup" '' --uninstall --game-path "$lfull" --yes
[ "$code" -eq 0 ] && has "$out" 'and SMAPI are removed'; expect $? 'exits 0 and says both are removed' "$out"
left=$(names_in "$lfull")
[ "$left" = 'Content Stardew Valley.dll StardewValley' ]; expect $? 'game folder is back to just the game' "$left"
grep -q '"Stardew Valley"' "$lfull/StardewValley" && [ -x "$lfull/StardewValley" ]; expect $? "the game's own launcher is back" "$(cat "$lfull/StardewValley")"
[ "$(names_in "$config/StardewValley/ErrorLogs")" = 'game-crash.txt' ] && [ ! -e "$config/StardewValley/.smapi" ] && [ -f "$config/StardewValley/Saves/Farm_123/Farm_123" ]
expect $? "removes SMAPI's logs and data from ~/.config/StardewValley, keeps saves and the game's own log"
lother=$(new_linux_game "$root/Linux Games/Other")
add_smapi "$lother"
new_manifest "$lother/Mods/Other Mod" 'someone.OtherMod'
run_setup "$lsetup" '' --game-path "$lother" --yes
run_setup "$lsetup" "$(printf 'n\ny')" --uninstall --game-path "$lother"
[ "$code" -eq 0 ] && has "$out" 'Run Uninstall\.sh again'; expect $? 'with another mod there, keeps SMAPI and names the Linux uninstaller for later' "$out"

echo 'Linux: the files that start it'
run_wrapper() {
    out=$(printf '\n' | env HOME="$fake_home" XDG_CONFIG_HOME="$config" TMPDIR="$root/tmp" JUNIMOTONE_TEST_ROOT="$root/disk" JT_STATE="$state" PATH="$shims:$PATH" \
        JUNIMOTONE_IN_TERMINAL=1 "$BASH" "$@" 2>&1)
    code=$?
}
run_wrapper "$root/Junimotone for Linux/Install.sh" --game-path "$lgame" --yes
[ "$code" -eq 0 ] && has "$out" 'is updated in' && has "$out" 'Done\.'; expect $? 'Install.sh runs the installer from its own folder' "$out"
run_wrapper "$root/Junimotone for Linux/Uninstall.sh" --game-path "$lgame" --yes --keep-smapi
[ "$code" -eq 0 ] && has "$out" 'Junimotone is removed' && [ "$(copies "$lgame")" -eq 0 ]; expect $? 'Uninstall.sh removes it again' "$out"
mkdir -p "$root/Just the script"
cp "$linux_source/Install.sh" "$root/Just the script/"
run_wrapper "$root/Just the script/Install.sh"
[ "$code" -eq 1 ] && has "$out" 'unzip it first'; expect $? 'Install.sh without its files says to unzip first' "$out"
[ -x "$linux_source/Install.sh" ] && [ -x "$linux_source/Uninstall.sh" ] && [ -x "$shared_script" ]; expect $? 'all are marked as programs'
# Started from a file manager there's no terminal to show anything in. (A stand-in for the terminal
# program: it notes what it was asked to run.)
# shellcheck disable=SC2016  # the stand-in's own text, not this script's
printf '#!/bin/bash\nprintf "%%s\\n" "$@" > "$JT_STATE/terminal"\n' > "$shims/x-terminal-emulator"
chmod +x "$shims/x-terminal-emulator"
out=$(env HOME="$fake_home" XDG_CONFIG_HOME="$config" TMPDIR="$root/tmp" JT_STATE="$state" PATH="$shims:$PATH" DISPLAY=:0 \
    "$BASH" "$root/Junimotone for Linux/Install.sh" --game-path "$lgame" < /dev/null 2>&1)
code=$?
[ "$code" -eq 0 ] && [ "$(tr '\n' '|' < "$state/terminal" 2> /dev/null)" = "-e|bash|$root/Junimotone for Linux/Install.sh|--game-path|$lgame|" ] && [ "$(copies "$lgame")" -eq 0 ]
expect $? 'with no terminal to show itself in, Install.sh opens one and starts again there' "$out $(cat "$state/terminal" 2>&1)"
rm -f "$shims/x-terminal-emulator"

rm -f "$state/platform"

echo 'Steam library list parsing'
eval "$(sed -n '/^steam_library_paths() {$/,/^}$/p' "$shared_script")"
paths=$(printf '"libraryfolders"\n{\n\t"0"\n\t{\n\t\t"path"\t\t"/Users/someone/Library/Application Support/Steam"\n\t\t"label"\t\t""\n\t\t"contentid"\t\t"919200828799016023"\n\t\t"apps"\n\t\t{\n\t\t\t"413150"\t\t"123"\n\t\t}\n\t}\n\t"1"\n\t{\n\t\t"path"\t\t"/Volumes/Games/SteamLibrary"\n\t}\n}\n' | steam_library_paths | tr '\n' '|')
[ "$paths" = '/Users/someone/Library/Application Support/Steam|/Volumes/Games/SteamLibrary|' ]; expect $? 'current format' "$paths"
paths=$(printf '"LibraryFolders"\n{\n\t"TimeNextStatsReport"\t\t"1600000000"\n\t"ContentStatsID"\t\t"-123"\n\t"1"\t\t"/Volumes/Old Drive/Steam"\n}\n' | steam_library_paths | tr '\n' '|')
[ "$paths" = '/Volumes/Old Drive/Steam|' ]; expect $? 'pre-2021 format' "$paths"

echo
if [ "$failures" -eq 0 ]; then
    echo 'All installer tests passed.'
    exit 0
fi
echo "$failures installer test(s) failed."
exit 1
