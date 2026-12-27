#!/bin/sh
# Builds the Linux package and the update information for it. Usage: package.sh VERSION OUTPUT_DIR
set -eu
version=$1 out=$2
root=$(cd "$(dirname "$0")/.." && pwd)
echo "$version" | grep -Eq '^[0-9]+\.[0-9]+\.[0-9]+$' || { echo "Version bitte als 1.2.3 angeben." >&2; exit 1; }
name=clippy-$version-linux-x64
mkdir -p "$out"
rm -rf "${out:?}/$name"
dotnet publish "$root/src/Clippy.App" -c Release -r linux-x64 --self-contained -p:Version="$version" -p:DebugType=none -o "$out/$name/app"
cp "$root/LICENSE" "$root/packaging/install.sh" "$root"/packaging/org.clippy.App.* "$out/$name/"
tar -C "$out" --owner=0 --group=0 --sort=name -czf "$out/$name.tar.gz" "$name"
rm -rf "${out:?}/$name"
cat > "$out/update.json" <<JSON
{
  "product": "clippy",
  "version": "$version",
  "files": {
    "linux-x64": {
      "name": "$name.tar.gz",
      "sha256": "$(sha256sum "$out/$name.tar.gz" | cut -d' ' -f1)",
      "size": $(stat -c %s "$out/$name.tar.gz")
    }
  }
}
JSON
