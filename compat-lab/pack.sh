#!/usr/bin/env bash
# Packs the drop-in, the core and the migration command from a commit into a feed folder, together with a
# second drop-in whose maps always throw (<version>-sabotage).
#
#   compat-lab/pack.sh <feed folder> <version> [commit]
#
# Use a version that was never published, such as 3.0.0-lab.1, so nothing can resolve to a public package.
set -euo pipefail

[ $# -ge 2 ] || { sed -n '2,7p' "$0"; exit 2; }
feed="$1" version="$2" commit="${3:-HEAD}"
repo="$(cd "$(dirname "$0")/.." && pwd)"
tree="$(mktemp -d)"
trap 'rm -rf "$tree"' EXIT
mkdir -p "$feed"
feed="$(cd "$feed" && pwd)"
export DOTNET_CLI_TELEMETRY_OPTOUT=1

git -C "$repo" archive "$commit" | tar -x -C "$tree"

pack() {
    dotnet pack "$tree/src/$1/$1.csproj" -c Release -o "$feed" -m:2 -v:q -nologo -p:Version="$2" \
        -p:IncludeSymbols=false -p:EnableSourceControlManagerQueries=false -p:EnableSourceLink=false
}

pack Mapsicle "$version"
pack Mapsicle.Compat "$version"
pack Mapsicle.Migrate "$version"

python3 "$repo/compat-lab/lablib/sabotage.py" "$tree/src/Mapsicle.Compat"
find "$tree/src" -name obj -prune -exec rm -rf {} +
pack Mapsicle "$version-sabotage"
pack Mapsicle.Compat "$version-sabotage"
git -C "$repo" rev-parse "$commit" > "$feed/$version.commit"
ls "$feed"
