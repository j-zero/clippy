#!/bin/sh
# Builds the Windows setup on Linux. Usage: build.sh VERSION SETUP_FILE
# FAST=1 saves about two minutes of compression for tests.
# Needs curl, 7z and either makensis or wine. Tesseract and NSIS are downloaded once and checked against the sums below.
set -eu
version=$1 out=$(realpath -m "$2")
here=$(cd "$(dirname "$0")" && pwd)
cache=${XDG_CACHE_HOME:-$HOME/.cache}/clippy-release
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
mkdir -p "$cache"

fetch() { # file, sha256, url
    [ -f "$cache/$1" ] || { curl -fsSL -o "$cache/$1.part" "$3"; mv "$cache/$1.part" "$cache/$1"; }
    echo "$2  $cache/$1" | sha256sum -c --quiet || { echo "$cache/$1 hat eine falsche Prüfsumme." >&2; exit 1; }
}

fetch tesseract-5.5.6.exe 094084a2c183be3b2d834ae5e15a942ebb85695ea164b1364e50d650c931d7e8 \
    https://github.com/tesseract-ocr/tesseract/releases/download/5.5.6/tesseract-ocr-w64-setup-5.5.6.20261219.exe
dotnet publish "$here/../../src/Clippy.App" -c Release -r win-x64 --self-contained -p:Version="$version" -p:DebugType=none -o "$work/app"

7z x -y -o"$work/tesseract" "$cache/tesseract-5.5.6.exe" > /dev/null
mkdir "$work/app/tesseract"
# Only the program and the libraries it loads, without the training tools.
for f in tesseract.exe libarchive-13 libb2-1 libbrotlicommon libbrotlidec libbz2-1 libc++ libcurl-4 libdeflate libgif-7 libiconv-2 \
    libidn2-0 libintl-8 libjpeg-8 libleptonica-6 libLerc liblz4 liblzma-5 libopenjp2-7 libpng16-16 libpsl-5 libsharpyuv-0 \
    libssh2-1 libtesseract-5 libtiff-6 libunistring-5 libwebp-7 libwebpmux-3 libz-1 libzstd zlib1 doc/LICENSE doc/sbom.spdx.json; do
    [ -e "$work/tesseract/$f" ] || f=$f.dll
    cp "$work/tesseract/$f" "$work/app/tesseract/"
done
cp "$here/../../LICENSE" "$work/app/"

cd "$here"
set -- -V2 "-DVERSION=$version" ${FAST:+-DFAST}
if command -v makensis > /dev/null; then
    makensis "$@" "-DAPP=$work/app" "-DOUT=$out" setup.nsi
else
    fetch nsis-3.13.zip ba63dffc4410ee89193e1cb5a41989991bd77c61068da17e3156d136b7b0b3d8 \
        https://downloads.sourceforge.net/project/nsis/NSIS%203/3.13/nsis-3.13.zip
    7z x -y -o"$work" "$cache/nsis-3.13.zip" > /dev/null
    # An own Wine folder, so the user's one is not touched.
    export WINEPREFIX="$cache/wine" WINEDEBUG=-all WINEDLLOVERRIDES='mscoree,mshtml='
    wine "$work/nsis-3.13/makensis.exe" "$@" "-DAPP=Z:$(echo "$work/app" | tr / '\\')" "-DOUT=Z:$(echo "$out" | tr / '\\')" setup.nsi
fi
[ -f "$out" ]
