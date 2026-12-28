#!/bin/sh
# Raises the version in Clippy.App.csproj and prints it. Usage: next-version.sh test|release
# The last number is odd for test builds and even for releases, so every package has a version of its own.
set -eu
case "${1:-}" in test) odd=1 ;; release) odd=0 ;; *) echo "Aufruf: next-version.sh test|release" >&2; exit 1 ;; esac
project=$(cd "$(dirname "$0")/.." && pwd)/src/Clippy.App/Clippy.App.csproj
current=$(sed -n 's|.*<Version>\([0-9]*\.[0-9]*\.[0-9]*\)</Version>.*|\1|p' "$project")
[ -n "$current" ] || { echo "Keine Version in $project gefunden." >&2; exit 1; }
patch=$((${current##*.} + 1))
[ $((patch % 2)) -eq "$odd" ] || patch=$((patch + 1))
next=${current%.*}.$patch
sed -i "s|<Version>$current</Version>|<Version>$next</Version>|" "$project"
echo "$next"
