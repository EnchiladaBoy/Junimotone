#!/bin/bash
# Installs or removes the Junimotone mod on a Mac or on Linux, and SMAPI (the mod loader) with it.
# Run Install.command (Mac) or Install.sh (Linux), or their Uninstall twins, rather than this file.
#
#   --uninstall          Remove the mod, SMAPI and everything they added, instead of installing.
#   --game-path <path>   The game, if it isn't found automatically: the folder with "Stardew Valley.dll"
#                        in it, or the "Stardew Valley" folder (or app) around that.
#   --steam-path <path>  Steam's own folder, if it isn't where Steam usually puts itself.
#   --keep-smapi         When uninstalling, remove only the mod and leave SMAPI installed.
#   --yes                Don't ask anything; take the default answer to every question.
#
# Written for what every Mac has, which is also the least a Linux has: bash 3.2 and the BSD sed, grep
# and find. So: no associative arrays, no mapfile, no ${var,,}, no sed -i, no grep -P, no readlink -f,
# and no "case" inside $( ).

MOD_NAME='Junimotone'
MOD_ID='enchiladaboy.junimotone'
MOD_FOLDER_NAME='Junimotone'
# The mod's earlier names. Having two would press every button twice.
# Stardew Assist (up to 1.6.1) had the same settings file, so those are carried over.
RENAMED_FROM_ID='local.stardewassist'
RENAMED_FROM_NAME='Stardew Assist'
OLD_FISHING_ID='local.perfectfishing'
# The optional Test Save add-on. It isn't in this installer (it's a separate download, unzipped into Mods),
# but it can't run without the mod, so the uninstaller takes it out too.
ADDON_ID='enchiladaboy.junimotonetestsave'
ADDON_NAME='Junimotone Test Save'
# Mods that SMAPI installs itself (ErrorHandler is from older versions).
SMAPI_BUNDLED_IDS='smapi.consolecommands smapi.savebackup smapi.errorhandler'
BUILT_FOR_GAME='1.6.15'
MIN_SMAPI_MAJOR=4
GAME_DLL='Stardew Valley.dll'
SMAPI_DLL='StardewModdingAPI.dll'
# What Steam (or the app) starts. SMAPI's installer puts its own here and keeps the game's as the backup.
LAUNCHER='StardewValley'
LAUNCHER_BACKUP='StardewValley-original'

# A Mac or Linux: they differ in where the game is, in which of SMAPI's installers to run, and in a few words.
if [ "$(uname -s)" = Darwin ]; then
    MAC=1
    SMAPI_FLAVOUR='macOS'
    SMAPI_OWN_INSTALLER='install on macOS.command'
    INSTALL_NAME='Install.command'
    UNINSTALL_NAME='Uninstall.command'
    RETURN_KEY='Return'
else
    MAC=0
    SMAPI_FLAVOUR='linux'
    SMAPI_OWN_INSTALLER='install on Linux.sh'
    INSTALL_NAME='Install.sh'
    UNINSTALL_NAME='Uninstall.sh'
    RETURN_KEY='Enter'
fi

UNINSTALL=0
GAME_PATH=''
STEAM_PATH=''
KEEP_SMAPI=0
YES=0

SCRIPT_DIR=$(cd "$(dirname "$0")" && pwd -P)
# For the tests only: a folder that stands in for the top of the disk (/Applications, /Volumes).
DISK_ROOT=${JUNIMOTONE_TEST_ROOT-}
GAME=''
ANSWER=''
CARRIED=''
SMAPI_TEMP=''


#########
## Output and questions
#########
if [ -t 1 ]; then
    GREEN=$'\033[32m'; YELLOW=$'\033[33m'; RED=$'\033[31m'; PLAIN=$'\033[0m'
else
    GREEN=''; YELLOW=''; RED=''; PLAIN=''
fi

show_line() { printf '%s\n' "${1-}"; }
show_good() { printf '%s%s%s\n' "$GREEN" "$1" "$PLAIN"; }
show_warning() { printf '%s%s%s\n' "$YELLOW" "$1" "$PLAIN"; }
show_problem() { printf '%s%s%s\n' "$RED" "$1" "$PLAIN"; }

# Stop with a message. A code of 0 means nothing is wrong (the user cancelled, say).
stop_setup() {
    if [ "${2:-1}" -eq 0 ]; then show_line "$1"; else show_problem "$1"; fi
    exit "${2:-1}"
}

fail() {
    show_problem "Something went wrong: $1"
    show_line 'If a file was in use, close the game and any open mod folders, then run this again.'
    exit 1
}

# shellcheck disable=SC2317  # reached through the trap below
cleanup() {
    [ -n "$CARRIED" ] && rm -f "$CARRIED"
    [ -n "$SMAPI_TEMP" ] && rm -rf "$SMAPI_TEMP"
    return 0
}
trap cleanup EXIT

trim() {
    local text=$1
    text="${text#"${text%%[![:space:]]*}"}"
    text="${text%"${text##*[![:space:]]}"}"
    printf '%s' "$text"
}

lower() { printf '%s' "$1" | tr '[:upper:]' '[:lower:]'; }

count_lines() { printf '%s\n' "$1" | grep -c .; }

# Ask a question; the answer goes in ANSWER. Backslashes are read the way the shell reads them, so a
# folder dragged into the Terminal window (it arrives as "Application\ Support") comes out right.
read_answer() {
    printf '%s: ' "$1"
    # shellcheck disable=SC2162
    if ! IFS= read ANSWER; then
        show_line
        stop_setup 'No answer given, so stopping here.'
    fi
    # Typed answers end the line themselves; piped ones don't.
    [ -t 0 ] || show_line
    ANSWER=$(trim "$ANSWER")
}

# Ask a yes/no question. $2 is the answer taken for an empty reply, and for every question with --yes.
confirm() {
    local hint='[y/N]' reply
    [ "$2" = y ] && hint='[Y/n]'
    if [ "$YES" = 1 ]; then
        [ "$2" = y ]
        return
    fi
    while :; do
        read_answer "$1 $hint"
        reply=$(lower "$ANSWER")
        if [ -z "$reply" ]; then
            [ "$2" = y ]
            return
        fi
        if [ "$reply" = y ] || [ "$reply" = yes ]; then return 0; fi
        if [ "$reply" = n ] || [ "$reply" = no ]; then return 1; fi
        show_line 'Please type y or n.'
    done
}

remove_path() {
    if [ -e "$1" ] || [ -L "$1" ]; then
        rm -rf "$1" || fail "couldn't remove $1"
    fi
}

# Whether a folder has nothing in it (the .DS_Store that Finder leaves behind doesn't count).
empty_folder() {
    [ -d "$1" ] && [ -z "$(find "$1" -mindepth 1 -maxdepth 1 ! -name .DS_Store 2>/dev/null | head -n 1)" ]
}

remove_empty_folder() {
    rm -f "$1/.DS_Store"
    rmdir "$1" 2>/dev/null
}


#########
## Finding the game and Steam
#########
# Turn what was typed or found into the game's program folder (the one with "Stardew Valley.dll" in it),
# or print nothing. Accepts that folder, the folder or app around it (a Mac keeps the program files in
# Contents/MacOS; GOG on Linux in "game"), or a file in one.
game_folder_from() {
    local path candidate
    path=$(trim "$1")
    # One pair of quotes around it.
    if [ "${path#\"}" != "$path" ] && [ "${path%\"}" != "$path" ]; then path=${path#\"}; path=${path%\"}; fi
    if [ "${path#\'}" != "$path" ] && [ "${path%\'}" != "$path" ]; then path=${path#\'}; path=${path%\'}; fi
    path=$(trim "$path")
    [ -n "$path" ] || return 1
    if [ "$path" = '~' ]; then path=$HOME; fi
    if [ "${path#\~/}" != "$path" ]; then path="$HOME/${path#\~/}"; fi
    [ -f "$path" ] && path=$(dirname "$path")
    [ -d "$path" ] || return 1
    path=$(cd "$path" 2>/dev/null && pwd -P) || return 1
    for candidate in "$path" "$path/Contents/MacOS" "$path/MacOS" "$path/game"; do
        if [ -f "$candidate/$GAME_DLL" ]; then
            printf '%s\n' "$candidate"
            return 0
        fi
    done
    return 1
}

# Steam's own folders, one per line: --steam-path if given, otherwise wherever Steam puts itself (on
# Linux that depends on how Steam was installed: the usual way, as a Flatpak, or as a snap).
steam_roots() {
    local root real seen=''
    if [ -n "$STEAM_PATH" ]; then
        set -- "$STEAM_PATH"
    elif [ "$MAC" = 1 ]; then
        set -- "$HOME/Library/Application Support/Steam"
    else
        set -- "$HOME/.local/share/Steam" "$HOME/.steam/steam" "$HOME/.steam/root" "$HOME/.steam/debian-installation" \
            "$HOME/.var/app/com.valvesoftware.Steam/data/Steam" "$HOME/.var/app/com.valvesoftware.Steam/.local/share/Steam" \
            "$HOME/snap/steam/common/.local/share/Steam"
    fi
    for root in "$@"; do
        [ -d "$root" ] || continue
        real=$(cd "$root" 2>/dev/null && pwd -P) || continue
        # (Several of those are the same folder under different names.)
        if [ "${seen#*"|$real|"}" != "$seen" ]; then continue; fi
        seen="$seen|$real|"
        printf '%s\n' "$real"
    done
}

# Library folders listed in Steam's libraryfolders.vdf (read from standard input). Handles both the
# current format ("path" keys) and the pre-2021 one (numbered keys).
steam_library_paths() {
    sed -n -E 's#^[[:space:]]*"([Pp][Aa][Tt][Hh]|[0-9]+)"[[:space:]]+"(/.*)"[[:space:]]*$#\2#p' | sed -e 's/\\\\/\\/g'
}

# Every copy of the game that can be found, one program folder per line.
find_game_folders() {
    local candidates='' root library folder key seen=''

    # Steam: its own library, then every other library it lists.
    while IFS= read -r root; do
        [ -n "$root" ] || continue
        candidates="$candidates$root/steamapps/common/Stardew Valley"$'\n'
        if [ -f "$root/steamapps/libraryfolders.vdf" ]; then
            while IFS= read -r library; do
                [ -n "$library" ] || continue
                candidates="$candidates$library/steamapps/common/Stardew Valley"$'\n'
            done <<< "$(steam_library_paths < "$root/steamapps/libraryfolders.vdf")"
        fi
    done <<< "$(steam_roots)"

    # GOG (on a Mac, the game kept as an app), and Steam libraries on other drives.
    if [ "$MAC" = 1 ]; then
        candidates="$candidates$DISK_ROOT/Applications/Stardew Valley.app"$'\n'
        candidates="$candidates$HOME/Applications/Stardew Valley.app"$'\n'
        set -- "$DISK_ROOT"/Volumes/*/SteamLibrary
    else
        candidates="$candidates$HOME/GOG Games/Stardew Valley"$'\n'
        candidates="$candidates$HOME/Games/Heroic/Stardew Valley"$'\n'
        set -- "$DISK_ROOT"/mnt/*/SteamLibrary "$DISK_ROOT"/media/*/*/SteamLibrary "$DISK_ROOT"/run/media/*/*/SteamLibrary "$DISK_ROOT"/run/media/*/SteamLibrary
    fi
    for library in "$@"; do
        [ -d "$library" ] || continue
        candidates="$candidates$library/steamapps/common/Stardew Valley"$'\n'
    done

    while IFS= read -r folder; do
        [ -n "$folder" ] || continue
        folder=$(game_folder_from "$folder") || continue
        # (A Mac's disk usually doesn't tell upper case from lower.)
        key=$(lower "$folder")
        if [ "${seen#*"|$key|"}" != "$seen" ]; then continue; fi
        seen="$seen|$key|"
        printf '%s\n' "$folder"
    done <<< "$candidates"
}

# Put the game's program folder in GAME, asking if need be.
resolve_game_folder() {
    local found count number
    if [ -n "$GAME_PATH" ]; then
        GAME=$(game_folder_from "$GAME_PATH") ||
            stop_setup "There's no Stardew Valley in '$GAME_PATH'. Give the folder that has '$GAME_DLL' in it, or the \"Stardew Valley\" folder (or app) around it."
        return
    fi

    show_line 'Looking for Stardew Valley...'
    found=$(find_game_folders)
    count=$(count_lines "$found")
    if [ "$count" -eq 1 ]; then
        GAME=$found
        show_line "Found it: $GAME"
        return
    fi
    if [ "$count" -gt 1 ]; then
        show_line 'Found more than one copy of the game:'
        number=0
        while IFS= read -r GAME; do
            number=$((number + 1))
            show_line "  [$number] $GAME"
        done <<< "$found"
        if [ "$YES" = 1 ]; then
            GAME=$(printf '%s\n' "$found" | sed -n '1p')
            return
        fi
        while :; do
            read_answer "Which one? Type a number from 1 to $count"
            number=$(printf '%s' "$ANSWER" | tr -cd '0-9')
            if [ -n "$number" ] && [ "$number" = "$ANSWER" ] && [ "$number" -ge 1 ] && [ "$number" -le "$count" ]; then
                GAME=$(printf '%s\n' "$found" | sed -n "${number}p")
                return
            fi
        done
    fi

    [ "$YES" = 1 ] && stop_setup "Couldn't find Stardew Valley. Run this again with --game-path \"<game folder>\"."
    show_warning "Couldn't find Stardew Valley automatically."
    show_line 'To see where it is: in Steam, right-click Stardew Valley > Manage > Browse local files.'
    while :; do
        read_answer "Drag the Stardew Valley folder into this window (or type where it is) and press $RETURN_KEY, or just press $RETURN_KEY to cancel"
        [ -z "$ANSWER" ] && stop_setup 'Cancelled. Nothing was changed.' 0
        if GAME=$(game_folder_from "$ANSWER"); then return; fi
        show_warning "That folder doesn't have '$GAME_DLL' in it."
    done
}

# The game, or SMAPI running the game. (Matched on what ps says: pgrep cuts names short on a Mac, and
# Linux cuts them at fifteen letters for both.)
game_running() {
    # shellcheck disable=SC2009  # see above: pgrep can't match these names
    ps -A -o comm= 2>/dev/null | grep -q -E '(^|/)(Stardew Valley|StardewModdingAPI|StardewModdingA)[[:space:]]*$'
}

wait_game_closed() {
    while game_running; do
        [ "$YES" = 1 ] && stop_setup 'Stardew Valley is running. Close it and try again.'
        read_answer "Stardew Valley is running. Close the game, then press $RETURN_KEY (or type q to cancel)"
        [ "$ANSWER" = q ] && stop_setup 'Cancelled. Nothing was changed.' 0
    done
}

# Where the game keeps saves and logs, on a Mac and on Linux: ~/.config/StardewValley.
game_data_folder() {
    printf '%s\n' "${XDG_CONFIG_HOME:-$HOME/.config}/StardewValley"
}


#########
## Mods and SMAPI
#########
# A .NET program file's version (like 1.6.15), read from the version stamp inside it. Nothing if it has none.
file_version() {
    [ -f "$1" ] || return 0
    LC_ALL=C tr -d '\000' < "$1" 2>/dev/null | LC_ALL=C grep -a -o -E 'FileVersion[0-9]+(\.[0-9]+)+' |
        head -n 1 | sed -e 's/^FileVersion//' | cut -d. -f1-3
}

# One text field from a manifest.json (field names aren't case-sensitive).
manifest_field() {
    trim "$(grep -i -o -E "\"$2\"[[:space:]]*:[[:space:]]*\"[^\"]*\"" "$1" 2>/dev/null | head -n 1 |
        sed -E 's/^"[^"]*"[[:space:]]*:[[:space:]]*"//; s/"$//')"
}

# Every mod under Mods (SMAPI looks in subfolders too), one per line: its folder, its ID in lower case
# (IDs aren't case-sensitive) and its name, with tabs between. Skips this installer's own copy, in case
# it was unzipped into Mods.
installed_mods() {
    local mods=$1 own manifest folder key id name
    [ -d "$mods" ] || return 0
    own=$(lower "$SCRIPT_DIR/")
    find "$mods" -type f -name manifest.json 2>/dev/null | LC_ALL=C sort | while IFS= read -r manifest; do
        folder=$(dirname "$manifest")
        key=$(lower "$folder/")
        if [ "${key#"$own"}" != "$key" ]; then continue; fi
        id=$(lower "$(manifest_field "$manifest" UniqueID)")
        [ -n "$id" ] || continue
        name=$(manifest_field "$manifest" Name)
        [ -n "$name" ] || name=$(basename "$folder")
        printf '%s\t%s\t%s\n' "$folder" "$id" "$name"
    done
}

# From a list made by installed_mods ($2), the mods whose ID is ($1 = with) or isn't ($1 = without) one
# of the rest of the arguments.
filter_mods() {
    local mode=$1 list=$2 folder id name want hit
    shift 2
    while IFS=$'\t' read -r folder id name; do
        [ -n "$folder" ] || continue
        hit=0
        for want in "$@"; do
            if [ "$id" = "$want" ]; then hit=1; break; fi
        done
        if { [ "$mode" = with ] && [ "$hit" = 1 ]; } || { [ "$mode" = without ] && [ "$hit" = 0 ]; }; then
            printf '%s\t%s\t%s\n' "$folder" "$id" "$name"
        fi
    done <<< "$list"
}

# Just the folders of the mods with these IDs.
mod_folders() {
    filter_mods with "$@" | cut -f1
}

# SMAPI's files in the game folder, matched by name so files from newer SMAPI versions are included too.
# Not steam_appid.txt, which SMAPI's own uninstaller removes: the game comes with that file (it's in a
# fresh install on a Mac), and it does no harm where SMAPI was the one to add it.
smapi_game_paths() {
    local game=$1 item name
    for item in "$game"/StardewModdingAPI* "$game"/smapi-*; do
        if [ -e "$item" ] || [ -L "$item" ]; then printf '%s\n' "$item"; fi
    done
    for name in .cache ErrorHandler TrainerMod; do
        if [ -e "$game/Mods/$name" ]; then printf '%s\n' "$game/Mods/$name"; fi
    done
}

# Whether what Steam starts is SMAPI's launcher rather than the game's own.
launcher_is_smapi() {
    [ -f "$1/$LAUNCHER" ] && grep -q 'StardewModdingAPI' "$1/$LAUNCHER" 2>/dev/null
}

# The game and SMAPI are Intel programs. A Mac with an Apple chip runs them through Rosetta, which has
# to be installed once.
missing_rosetta() {
    [ "$(uname -s)" = Darwin ] && [ "$(uname -m)" = arm64 ] && ! arch -x86_64 /usr/bin/true > /dev/null 2>&1
}

# Download the official SMAPI installer from GitHub and run it for this game folder.
install_smapi() {
    local game=$1 temp_root release url name zip installer code problem=''
    show_line
    show_warning "$2"
    if ! confirm 'Download the official SMAPI installer from GitHub and run it now?' y; then
        show_line "Get SMAPI from https://smapi.io and run \"$SMAPI_OWN_INSTALLER\"."
        return 1
    fi

    if missing_rosetta; then
        show_line
        show_warning "This Mac has an Apple chip, and Stardew Valley and SMAPI are Intel programs. They run through Apple's Rosetta, which isn't installed yet."
        if confirm 'Install Rosetta now? It comes from Apple, through Software Update.' y; then
            softwareupdate --install-rosetta
        fi
        if missing_rosetta; then
            show_problem "Couldn't install SMAPI: it needs Rosetta."
            show_line 'Start Stardew Valley once and let macOS install Rosetta when it offers to, then run this installer again.'
            return 1
        fi
    fi

    temp_root=${TMPDIR:-/tmp}
    temp_root=${temp_root%/}
    while :; do
        SMAPI_TEMP=$(mktemp -d "$temp_root/Junimotone-SMAPI.XXXXXXXX") || { problem="couldn't make a temporary folder"; break; }

        show_line 'Asking GitHub for the latest SMAPI release...'
        release=$(curl -fsSL -H 'User-Agent: Junimotone-Installer' 'https://api.github.com/repos/Pathoschild/SMAPI/releases/latest') ||
            { problem="couldn't reach GitHub (is this Mac online?)"; break; }
        url=$(printf '%s\n' "$release" | grep -o -E 'https://[^"]*/SMAPI-[0-9.]+-installer\.zip' | head -n 1)
        [ -n "$url" ] || { problem='the latest release has no installer zip'; break; }
        name=${url##*/}
        zip="$SMAPI_TEMP/$name"

        show_line "Downloading $name..."
        curl -fsSL -H 'User-Agent: Junimotone-Installer' -o "$zip" "$url" || { problem="couldn't download $name"; break; }
        unzip -q "$zip" -d "$SMAPI_TEMP" || { problem="couldn't unzip $name"; break; }
        installer=$(find "$SMAPI_TEMP" -type f -name SMAPI.Installer -path "*/$SMAPI_FLAVOUR/*" | head -n 1)
        [ -n "$installer" ] || { problem='the download has no installer for this kind of computer in it'; break; }
        # What a browser download is marked with, which makes macOS refuse to start it.
        if command -v xattr > /dev/null 2>&1; then xattr -r -d com.apple.quarantine "$SMAPI_TEMP" 2> /dev/null; fi
        chmod +x "$installer"

        show_line 'Running the SMAPI installer...'
        # Run it in this window, not with its output captured: it clears the screen first.
        "$installer" --install --game-path "$game" --no-prompt
        code=$?
        show_line
        [ -f "$game/$SMAPI_DLL" ] || { problem="its installer didn't finish (exit code $code; its messages are above)"; break; }
        break
    done

    [ -n "$SMAPI_TEMP" ] && rm -rf "$SMAPI_TEMP"
    SMAPI_TEMP=''
    # The SMAPI installer unpacks itself into the temporary folder and leaves that behind.
    rm -rf "$temp_root"/SMAPI-installer-* 2> /dev/null

    if [ -n "$problem" ]; then
        show_problem "Couldn't install SMAPI: $problem."
        show_line "Install it yourself from https://smapi.io (run \"$SMAPI_OWN_INSTALLER\")."
        return 1
    fi
    show_good "SMAPI is installed. Back to the $MOD_NAME installer."
    return 0
}


#########
## Steam launch options
#########
# Steam's per-account settings files that have a launch option starting SMAPI. A Mac or Linux doesn't
# need one (SMAPI takes the place of the game's launcher instead), but one may have been set by hand.
find_smapi_launch_configs() {
    local root config
    while IFS= read -r root; do
        [ -n "$root" ] || continue
        for config in "$root"/userdata/*/config/localconfig.vdf; do
            [ -f "$config" ] || continue
            if grep -q -E '"LaunchOptions"[[:space:]]+"([^"\\]|\\.)*StardewModdingAPI' "$config" 2> /dev/null; then
                printf '%s\n' "$config"
            fi
        done
    done <<< "$(steam_roots)"
}

show_launch_steps() {
    local game=$1
    if launcher_is_smapi "$game"; then
        if [ "$MAC" = 1 ]; then
            show_line 'To play with mods, start the game the way you always do (Steam, GOG Galaxy or the app).'
        else
            show_line 'To play with mods, start the game the way you always do (Steam, or however you start it).'
        fi
        show_line 'A terminal window opens next to the game: that is SMAPI. Leave it open while you play.'
    else
        show_line "To play with mods, start the game with $game/StardewModdingAPI"
        if [ "$MAC" = 1 ]; then
            show_line '(double-click it in Finder; a terminal window opens next to the game).'
        else
            show_line '(run it from a terminal, or from your file manager if that runs programs).'
        fi
    fi
    show_line "$UNINSTALL_NAME puts everything back."
}


#########
## Install
#########
install_mod() {
    local source="$SCRIPT_DIR/$MOD_FOLDER_NAME" version mods game_version smapi_version smapi_ready=1
    local all existing renamed target extra old addon addon_version verb=installed number own
    if [ ! -f "$source/manifest.json" ]; then
        stop_setup "The mod's files aren't next to the installer ($source). If you opened the zip, unzip it first and run $INSTALL_NAME from the unzipped folder."
    fi
    version=$(manifest_field "$source/manifest.json" Version)
    show_line "$MOD_NAME $version installer"
    show_line

    resolve_game_folder
    mods="$GAME/Mods"
    own=$(lower "$SCRIPT_DIR/")
    if [ "${own#"$(lower "$mods/")"}" != "$own" ]; then
        stop_setup "This installer is inside the game's Mods folder, where SMAPI would load it as a second copy of the mod. Move the installer's folder somewhere else (like Downloads) and run it again."
    fi
    wait_game_closed

    game_version=$(file_version "$GAME/$GAME_DLL")
    if [ -n "$game_version" ] && [ "${game_version#1.6.}" = "$game_version" ] && [ "$game_version" != 1.6 ]; then
        show_warning "This is game version $game_version, but the mod was made for $BUILT_FOR_GAME. It may not work."
    fi

    # SMAPI, the mod loader.
    if [ ! -f "$GAME/$SMAPI_DLL" ]; then
        install_smapi "$GAME" "SMAPI, the mod loader, isn't installed yet. The mod needs it." || smapi_ready=0
    else
        smapi_version=$(file_version "$GAME/$SMAPI_DLL")
        if [ -n "$smapi_version" ] && [ "${smapi_version%%.*}" -lt "$MIN_SMAPI_MAJOR" ]; then
            install_smapi "$GAME" "SMAPI $smapi_version is too old for the mod, which needs $MIN_SMAPI_MAJOR.0.0 or later." || smapi_ready=0
        elif [ -n "$smapi_version" ]; then
            show_line "SMAPI $smapi_version is installed."
        else
            show_line 'SMAPI is installed.'
        fi
    fi
    show_line

    # Reuse the folder of an existing install, wherever it is in Mods, so its settings carry over.
    all=$(installed_mods "$mods")
    existing=$(mod_folders "$all" "$MOD_ID")
    target="$mods/$MOD_FOLDER_NAME"
    number=0
    while IFS= read -r extra; do
        [ -n "$extra" ] || continue
        number=$((number + 1))
        if [ "$number" -eq 1 ]; then
            target=$extra
        else
            remove_path "$extra"
            show_line "Removed a second copy at $extra (SMAPI won't load two)."
        fi
    done <<< "$existing"
    # The mod under its old name, Stardew Assist: its settings are saved for the new folder, then it goes.
    renamed=$(mod_folders "$all" "$RENAMED_FROM_ID")
    while IFS= read -r old; do
        [ -n "$old" ] || continue
        if [ -z "$CARRIED" ] && [ -f "$old/config.json" ]; then
            CARRIED=$(mktemp "${TMPDIR:-/tmp}/Junimotone-config.XXXXXXXX") || fail "couldn't make a temporary file"
            cp "$old/config.json" "$CARRIED" || fail "couldn't read $old/config.json"
        fi
        remove_path "$old"
        show_line "$RENAMED_FROM_NAME is now called $MOD_NAME. Removed the old copy at $old."
    done <<< "$renamed"
    while IFS= read -r old; do
        [ -n "$old" ] || continue
        remove_path "$old"
        show_line "Removed the older Perfect Fishing mod at $old. Its auto-fishing is part of $MOD_NAME."
    done <<< "$(mod_folders "$all" "$OLD_FISHING_ID")"

    # Replace the mod's files, keeping config.json (your settings).
    if [ -d "$target" ]; then
        find "$target" -mindepth 1 -maxdepth 1 ! -name config.json -exec rm -rf {} + || fail "couldn't clear $target"
    else
        mkdir -p "$target" || fail "couldn't create $target"
    fi
    cp -R "$source/." "$target/" || fail "couldn't copy the mod into $target"
    if [ -n "$CARRIED" ] && [ ! -e "$target/config.json" ]; then
        cp "$CARRIED" "$target/config.json" || fail "couldn't write $target/config.json"
    fi
    if command -v xattr > /dev/null 2>&1; then xattr -r -d com.apple.quarantine "$target" 2> /dev/null; fi

    if [ -n "$existing$renamed" ]; then verb=updated; fi
    show_good "$MOD_NAME $version is $verb in $target"
    [ -f "$target/config.json" ] && show_line 'Your settings were kept.'
    # The add-on is updated by hand. Say so if the one that's installed is from another version.
    while IFS= read -r addon; do
        [ -n "$addon" ] || continue
        addon_version=$(manifest_field "$addon/manifest.json" Version)
        if [ "$addon_version" != "$version" ]; then
            show_warning "The $ADDON_NAME add-on in $addon is version $addon_version. Update it to $version as well (unzip the new one over it), or delete that folder if you don't use the test save."
        fi
    done <<< "$(mod_folders "$all" "$ADDON_ID")"
    show_line 'In the game, F8 turns auto-fishing on and off, and F9 does the same for combat assist.'
    if [ "$MAC" = 1 ]; then
        show_line "On a Mac laptop's keyboard, hold fn while you press them (unless you've set the F keys to act as standard function keys)."
    fi
    show_line
    if [ "$smapi_ready" = 1 ]; then
        show_launch_steps "$GAME"
    else
        show_warning "The mod is in place, but it won't load until SMAPI is installed. Run this installer again afterwards to finish setting up."
    fi
}


#########
## Uninstall
#########
uninstall_mod() {
    local mods data logs_dir all ours bundled others smapi_paths smapi_installed=0 remove_smapi=0
    local logs='' smapi_data='' launch_configs='' launcher_stuck=0 folder id name path names
    show_line "$MOD_NAME uninstaller"
    show_line

    resolve_game_folder
    wait_game_closed

    mods="$GAME/Mods"
    data=$(game_data_folder)
    logs_dir="$data/ErrorLogs"
    all=$(installed_mods "$mods")
    ours=$(filter_mods with "$all" "$MOD_ID" "$RENAMED_FROM_ID" "$OLD_FISHING_ID" "$ADDON_ID")
    # shellcheck disable=SC2086
    bundled=$(filter_mods with "$all" $SMAPI_BUNDLED_IDS)
    # shellcheck disable=SC2086
    others=$(filter_mods without "$all" "$MOD_ID" "$RENAMED_FROM_ID" "$OLD_FISHING_ID" "$ADDON_ID" $SMAPI_BUNDLED_IDS)
    smapi_paths=$(smapi_game_paths "$GAME")
    if [ -n "$smapi_paths$bundled" ] || [ -f "$GAME/$LAUNCHER_BACKUP" ]; then smapi_installed=1; fi

    # SMAPI goes too, unless other mods still need it (then it's your call).
    if [ "$smapi_installed" = 1 ] && [ "$KEEP_SMAPI" = 0 ]; then
        if [ -z "$others" ]; then
            remove_smapi=1
        else
            show_line 'These other mods also need SMAPI:'
            while IFS=$'\t' read -r folder id name; do
                [ -n "$folder" ] && show_line "  $name"
            done <<< "$others"
            if confirm "Remove SMAPI anyway? Those mods stay in the Mods folder, but won't load." n; then remove_smapi=1; fi
            show_line
        fi
    fi

    # Once SMAPI is gone, also clear what it left outside the game folder. Its data folder is only removed
    # when no other mods are left, since they may keep their settings there.
    if [ "$remove_smapi" = 1 ] || [ "$smapi_installed" = 0 ]; then
        if [ -d "$logs_dir" ]; then
            logs=$(find "$logs_dir" -mindepth 1 -maxdepth 1 -type f -name 'SMAPI-*' 2> /dev/null)
        fi
        if [ -z "$others" ]; then
            for folder in "$data/.smapi" "$data/Saves/.smapi"; do
                if [ -e "$folder" ]; then smapi_data="$smapi_data$folder"$'\n'; fi
            done
        fi
        # A launch option still pointing at SMAPI would stop the game from starting.
        launch_configs=$(find_smapi_launch_configs)
    fi

    if [ -z "$ours" ] && [ "$remove_smapi" = 0 ] && [ -z "$logs$smapi_data" ]; then
        show_line "Nothing from $MOD_NAME is installed in $GAME, so there's nothing to remove."
        [ "$smapi_installed" = 1 ] && show_line 'SMAPI is installed and was left alone.'
        [ -n "$launch_configs" ] && show_launch_option_warning
        return
    fi

    show_line 'This removes:'
    while IFS=$'\t' read -r folder id name; do
        [ -n "$folder" ] && show_line "  The $name mod: $folder"
    done <<< "$ours"
    if [ "$remove_smapi" = 1 ]; then
        names=''
        while IFS= read -r path; do
            [ -n "$path" ] || continue
            names="$names${names:+, }$(basename "$path")"
        done <<< "$smapi_paths"
        [ -n "$names" ] && show_line "  SMAPI, the mod loader, from the game folder: $names"
        [ -f "$GAME/$LAUNCHER_BACKUP" ] && show_line "  SMAPI's launcher: the game's own one comes back in its place"
        while IFS=$'\t' read -r folder id name; do
            [ -n "$folder" ] || continue
            show_line "  SMAPI's built-in mod $name: $folder"
            [ "$id" = smapi.savebackup ] && show_line '    (with the spare copies of your saves it kept; your saves themselves stay)'
        done <<< "$bundled"
    fi
    [ -n "$logs" ] && show_line "  SMAPI's log files in $logs_dir"
    while IFS= read -r folder; do
        [ -n "$folder" ] && show_line "  SMAPI's data folder: $folder"
    done <<< "$smapi_data"
    [ "$remove_smapi" = 1 ] && show_line '  The Mods folder, if nothing else is left in it'
    show_line "Your saves and the game itself aren't touched."
    show_line
    confirm 'Remove all of this?' y || stop_setup 'Cancelled. Nothing was removed.' 0

    while IFS=$'\t' read -r folder id name; do
        [ -n "$folder" ] && remove_path "$folder"
    done <<< "$ours"
    if [ "$remove_smapi" = 1 ]; then
        while IFS=$'\t' read -r folder id name; do
            [ -n "$folder" ] && remove_path "$folder"
        done <<< "$bundled"
        # The game's own launcher goes back before SMAPI's files go, so the game is never left without one.
        if [ -f "$GAME/$LAUNCHER_BACKUP" ]; then
            rm -f "$GAME/$LAUNCHER" || fail "couldn't remove SMAPI's launcher"
            mv "$GAME/$LAUNCHER_BACKUP" "$GAME/$LAUNCHER" || fail "couldn't put the game's own launcher back"
            chmod +x "$GAME/$LAUNCHER"
        elif launcher_is_smapi "$GAME"; then
            launcher_stuck=1
        fi
        while IFS= read -r path; do
            [ -n "$path" ] && remove_path "$path"
        done <<< "$smapi_paths"
        if empty_folder "$mods"; then remove_empty_folder "$mods"; fi
    fi
    while IFS= read -r path; do
        [ -n "$path" ] && remove_path "$path"
    done <<< "$logs"$'\n'"$smapi_data"
    if [ -n "$logs" ] && empty_folder "$logs_dir"; then remove_empty_folder "$logs_dir"; fi

    show_line
    if [ "$remove_smapi" = 1 ] || [ "$smapi_installed" = 0 ]; then
        show_good "$MOD_NAME and SMAPI are removed."
    else
        show_good "$MOD_NAME is removed."
        if [ "$KEEP_SMAPI" = 1 ]; then
            show_line 'SMAPI was left installed, as asked.'
        else
            show_line "SMAPI was left installed for your other mods. Run $UNINSTALL_NAME again and answer y to remove it too."
        fi
    fi
    if [ "$launcher_stuck" = 1 ]; then
        show_warning "One thing is left for you: the game's own launcher wasn't where SMAPI keeps it, so the game still"
        show_warning 'tries to start SMAPI, which is gone. In Steam, right-click Stardew Valley > Properties >'
        show_warning 'Installed Files > Verify integrity of game files, and Steam puts the launcher back.'
    fi
    [ -n "$launch_configs" ] && show_launch_option_warning
}

show_launch_option_warning() {
    show_warning 'One thing is left for you: in Steam, right-click Stardew Valley > Properties > General and clear'
    show_warning "Launch Options. Until then Steam tries to start SMAPI, which is gone, so the game won't open."
}


#########
## Main
#########
while [ $# -gt 0 ]; do
    case "$1" in
        --uninstall) UNINSTALL=1 ;;
        --keep-smapi) KEEP_SMAPI=1 ;;
        --yes | -y) YES=1 ;;
        --game-path)
            [ $# -ge 2 ] || stop_setup '--game-path needs the game folder after it.'
            GAME_PATH=$2
            shift
            ;;
        --game-path=*) GAME_PATH=${1#*=} ;;
        --steam-path)
            [ $# -ge 2 ] || stop_setup "--steam-path needs Steam's folder after it."
            STEAM_PATH=$2
            shift
            ;;
        --steam-path=*) STEAM_PATH=${1#*=} ;;
        -h | --help)
            sed -n '2,10p' "$0" | sed -e 's/^# \{0,1\}//'
            exit 0
            ;;
        *) stop_setup "Unknown option: $1 (the options are --uninstall, --game-path, --steam-path, --keep-smapi and --yes)" ;;
    esac
    shift
done

if [ "$UNINSTALL" = 1 ]; then uninstall_mod; else install_mod; fi
exit 0
