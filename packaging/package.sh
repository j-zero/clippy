#!/bin/sh
# Builds the packages and the update information for them. Usage: package.sh VERSION OUTPUT_DIR
set -eu
version=$1 out=$2
root=$(cd "$(dirname "$0")/.." && pwd)
echo "$version" | grep -Eq '^[0-9]+\.[0-9]+\.[0-9]+$' || { echo "Version bitte als 1.2.3 angeben." >&2; exit 1; }
name=clippy-$version-linux-x64
setup=clippy-$version-windows-x64-setup.exe
mkdir -p "$out"
rm -rf "${out:?}/$name"
dotnet publish "$root/src/Clippy.App" -c Release -r linux-x64 --self-contained -p:Version="$version" -p:DebugType=none -o "$out/$name/app"
cp "$root/LICENSE" "$root/packaging/install.sh" "$root"/packaging/org.clippy.App.* "$out/$name/"
tar -C "$out" --owner=0 --group=0 --sort=name -czf "$out/$name.tar.gz" "$name"
rm -rf "${out:?}/$name"
"$root/packaging/windows/build.sh" "$version" "$out/$setup"

entry() { printf '    "%s": { "name": "%s", "sha256": "%s", "size": %s }' "$1" "$2" "$(sha256sum "$out/$2" | cut -d' ' -f1)" "$(stat -c %s "$out/$2")"; }
cat > "$out/update.json" <<JSON
{
  "product": "clippy",
  "version": "$version",
  "files": {
$(entry linux-x64 "$name.tar.gz"),
$(entry win-x64 "$setup")
  }
}
JSON
