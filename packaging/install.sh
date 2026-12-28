#!/bin/sh
# Installs Clippy for the current user below ~/.local, from a release package or by building the source code.
# The previous version is kept as lib/clippy.old.
set -eu
here=$(cd "$(dirname "$0")" && pwd)
prefix=${PREFIX:-$HOME/.local}
lib=$prefix/lib/clippy

# GNOME does not let background programs access the Wayland clipboard, there Clippy goes through X11.
case ":${XDG_CURRENT_DESKTOP:-}:" in *:GNOME:*) tool=xclip package=xclip ;; *) tool=wl-paste package=wl-clipboard ;; esac
command -v "$tool" >/dev/null || echo "Hinweis: Bitte das Paket $package installieren." >&2
mkdir -p "$prefix/lib" "$prefix/bin" "$prefix/share/applications"
rm -rf "$lib.new"
if [ -d "$here/app" ]; then cp -R "$here/app" "$lib.new"
else dotnet publish "$here/../src/Clippy.App" -c Release -o "$lib.new"
fi
# Never replace a working version by one that does not even start.
if ! "$lib.new/clippy" --version; then
    rm -rf "$lib.new"
    echo "Die neue Version startet auf diesem System nicht." >&2
    exit 1
fi
touch "$lib.new/.self-update"
if [ -d "$lib" ]; then rm -rf "$lib.old"; mv "$lib" "$lib.old"; fi
mv "$lib.new" "$lib"

ln -sf "$lib/clippy" "$prefix/bin/clippy"
install -Dm644 "$here/org.clippy.App.png" "$prefix/share/icons/hicolor/256x256/apps/org.clippy.App.png"
install -Dm644 "$here/org.clippy.App.svg" "$prefix/share/icons/hicolor/scalable/apps/org.clippy.App.svg"
# Absolute path, because ~/.local/bin is not in the PATH of every desktop session.
sed "s|^Exec=clippy|Exec=\"$prefix/bin/clippy\"|" "$here/org.clippy.App.desktop" > "$prefix/share/applications/org.clippy.App.desktop"
echo "Installiert nach $prefix. Start: $prefix/bin/clippy (eine laufende Version bitte neu starten)"
