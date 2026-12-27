#!/bin/sh
# Builds Clippy and installs it for the current user below ~/.local.
set -eu
root=$(cd "$(dirname "$0")/.." && pwd)
prefix=${PREFIX:-$HOME/.local}

command -v wl-paste >/dev/null || echo "Hinweis: Bitte das Paket wl-clipboard installieren." >&2
dotnet publish "$root/src/Clippy.App" -c Release -o "$prefix/lib/clippy"
mkdir -p "$prefix/bin"
ln -sf "$prefix/lib/clippy/clippy" "$prefix/bin/clippy"
install -Dm644 "$root/packaging/org.clippy.App.png" "$prefix/share/icons/hicolor/256x256/apps/org.clippy.App.png"
install -Dm644 "$root/packaging/org.clippy.App.svg" "$prefix/share/icons/hicolor/scalable/apps/org.clippy.App.svg"
# Absolute path, because ~/.local/bin is not in the PATH of every desktop session.
mkdir -p "$prefix/share/applications"
sed "s|^Exec=clippy|Exec=\"$prefix/bin/clippy\"|" "$root/packaging/org.clippy.App.desktop" > "$prefix/share/applications/org.clippy.App.desktop"
echo "Installiert nach $prefix. Start: $prefix/bin/clippy"
