#!/bin/bash
# Publish the release that's been built into dist/.
#
# GitHub's machines can't build the mod (they don't have the game), so it's built here:
#     dotnet build Junimotone -c Release
#     dotnet build TestSave -c Release
# This script then sends the five zips to GitHub on a short-lived branch, release-assets/v<version>. The
# Release workflow (.github/workflows/release.yml) runs the tests on Linux, macOS and Windows, and if they
# all pass it checks the zips, makes the release with its tag on the commit they were built from, and
# removes the branch again. Nothing here changes your files or your branch.
#
#   ./publish-release.sh                  publish it
#   ./publish-release.sh --draft          make a draft, to look over and publish by hand on GitHub
#   ./publish-release.sh --notes <file>   use this text as the release's description
#                                         (without it GitHub writes one from the commits)
#
# Written to run on a Mac as it comes (bash 3.2) as well as on Linux.

fail() {
    echo "$1" >&2
    exit 1
}

draft=0
notes=''
while [ $# -gt 0 ]; do
    case "$1" in
        --draft) draft=1 ;;
        --notes)
            [ $# -ge 2 ] || fail '--notes needs a file after it.'
            notes=$2
            shift
            ;;
        -h | --help)
            sed -n '2,15p' "$0" | sed -e 's/^# \{0,1\}//'
            exit 0
            ;;
        *) fail "Unknown option: $1 (the options are --draft and --notes <file>)" ;;
    esac
    shift
done
if [ -n "$notes" ]; then
    [ -f "$notes" ] || fail "There's no file $notes."
    notes=$(cd "$(dirname "$notes")" && pwd -P)/$(basename "$notes")
fi

cd "$(dirname "$0")" || exit 1
version=$(sed -n -E 's/.*"Version"[[:space:]]*:[[:space:]]*"([^"]+)".*/\1/p' Junimotone/manifest.json | head -n 1)
[ -n "$version" ] || fail "Couldn't read the version from Junimotone/manifest.json."
tag="v$version"
branch="release-assets/$tag"

# The zips have to be what's on GitHub's main: built from this commit, with nothing changed since.
[ -z "$(git status --porcelain --untracked-files=no)" ] || fail "There are changes that aren't committed. Commit them (and build again) first."
git fetch --quiet origin main || fail "Couldn't reach GitHub."
git merge-base --is-ancestor HEAD origin/main || fail "This commit isn't on GitHub's main yet. Push it first."
[ -z "$(git ls-remote --tags origin "refs/tags/$tag")" ] || fail "$tag has already been released. Raise the version for a new release."

mod="Junimotone $version.zip"
windows="Junimotone $version installer.zip"
mac="Junimotone $version macOS installer.zip"
linux="Junimotone $version Linux installer.zip"
addon="JunimotoneTestSave $version.zip"
for name in "$mod" "$windows" "$mac" "$linux" "$addon"; do
    [ -f "dist/$name" ] || fail "dist/$name isn't there. Build the release first: dotnet build Junimotone -c Release, then dotnet build TestSave -c Release."
done
inside=$(unzip -p "dist/$mod" 'Junimotone/manifest.json' | sed -n -E 's/.*"Version"[[:space:]]*:[[:space:]]*"([^"]+)".*/\1/p' | head -n 1)
[ "$inside" = "$version" ] || fail "The mod in dist/$mod is version \"$inside\", not $version. Build the release again."
for script in Install.command Uninstall.command files/setup.sh; do
    unzip -Z "dist/$mac" | grep -E -- "^-rwx.* Junimotone $version macOS/$script\$" > /dev/null ||
        fail "In dist/$mac, $script isn't marked as a program (was it built on Windows?). Build the release on a Mac or on Linux."
done
for script in Install.sh Uninstall.sh files/setup.sh; do
    unzip -Z "dist/$linux" | grep -E -- "^-rwx.* Junimotone $version Linux/$script\$" > /dev/null ||
        fail "In dist/$linux, $script isn't marked as a program (was it built on Windows?). Build the release on a Mac or on Linux."
done

# One commit on top of this one that adds a "release" folder, made without touching the files or the
# branch you're working on.
index=$(mktemp "${TMPDIR:-/tmp}/junimotone-release.XXXXXXXX") || fail "Couldn't make a temporary file."
trap 'rm -f "$index"' EXIT
export GIT_INDEX_FILE="$index"
git read-tree HEAD || fail "Couldn't read this commit."
add() {
    local blob
    blob=$(git hash-object -w "$1") || fail "Couldn't read $1."
    git update-index --add --cacheinfo "100644,$blob,release/$2" || fail "Couldn't add $2."
}
for name in "$mod" "$windows" "$mac" "$linux" "$addon"; do
    add "dist/$name" "$name"
done
[ -z "$notes" ] || add "$notes" notes.md
[ "$draft" = 0 ] || add /dev/null DRAFT
tree=$(git write-tree) || fail "Couldn't put the release together."
unset GIT_INDEX_FILE

# (The commit only lives until the workflow has read it. With no name set up for git here, it borrows
# the last commit's.)
if [ -z "$(git config user.email)" ]; then
    GIT_AUTHOR_NAME=$(git log -1 --format=%an)
    GIT_AUTHOR_EMAIL=$(git log -1 --format=%ae)
    GIT_COMMITTER_NAME=$GIT_AUTHOR_NAME
    GIT_COMMITTER_EMAIL=$GIT_AUTHOR_EMAIL
    export GIT_AUTHOR_NAME GIT_AUTHOR_EMAIL GIT_COMMITTER_NAME GIT_COMMITTER_EMAIL
fi
commit=$(git commit-tree "$tree" -p HEAD -m "Release zips for $tag") || fail "Couldn't make the commit that carries the zips."
git push --quiet --force origin "$commit:refs/heads/$branch" || fail "Couldn't send the zips to GitHub."
# (GitHub deletes that branch when it's done with it. This is git's note here that it exists.)
git update-ref -d "refs/remotes/origin/$branch" 2> /dev/null

page=$(git remote get-url origin | sed -E 's#^git@github\.com:#https://github.com/#; s#\.git$##')
echo "Sent. GitHub now runs the tests on Linux, macOS and Windows, which takes a few minutes."
if [ "$draft" = 1 ]; then
    echo "If they all pass it makes a draft of $tag, to look over and publish by hand: $page/releases"
else
    echo "If they all pass it publishes $tag: $page/releases/tag/$tag"
fi
echo "If one fails there's no release, and this page says which: $page/actions"
