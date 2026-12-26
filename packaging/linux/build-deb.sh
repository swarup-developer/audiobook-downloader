#!/bin/sh
set -eu

# Builds a Debian/Ubuntu/Linux Mint (.deb) package for install via apt.
# Usage: ./packaging/linux/build-deb.sh <version> <path-to-binary> <output-dir>

VERSION="${1:?Version required (e.g. 1.3.0)}"
BINARY="${2:?Path to AudiobookDownload-linux-x64 required}"
OUT_DIR="${3:?Output directory required}"
SCRIPT_DIR="$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)"

if ! command -v dpkg-deb >/dev/null 2>&1; then
    echo "Error: dpkg-deb is required to build a .deb package." >&2
    exit 1
fi

WORK_DIR="$(mktemp -d)"
trap 'rm -rf "$WORK_DIR"' EXIT

PKG_ROOT="$WORK_DIR/audiobook-downloader_${VERSION}_amd64"
mkdir -p "$PKG_ROOT/DEBIAN" "$PKG_ROOT/usr/bin" "$PKG_ROOT/usr/share/applications"

install -m 0755 "$BINARY" "$PKG_ROOT/usr/bin/audiobook-downloader"
install -m 0644 "$SCRIPT_DIR/audiobook-downloader.desktop" "$PKG_ROOT/usr/share/applications/audiobook-downloader.desktop"

cat > "$PKG_ROOT/DEBIAN/control" <<EOF
Package: audiobook-downloader
Version: ${VERSION}
Section: sound
Priority: optional
Architecture: amd64
Maintainer: Audiobook Downloader Maintainers <https://github.com/swarup-developer/audiobook-downloader>
Depends: libgtk-4-1
Recommends: ffmpeg, libnotify-bin, zenity, pipewire-bin | pulseaudio-utils | alsa-utils
Description: Download and play audiobooks with keyboard and Orca support
 Audiobook Downloader backs up Audible books you own and searches free
 public-domain books from LibriVox, the Internet Archive, and Project
 Gutenberg. Built with GTK 4 for keyboard and Orca screen-reader users.
EOF

mkdir -p "$OUT_DIR"
OUT_DEB="$OUT_DIR/audiobook-downloader_${VERSION}_amd64.deb"
dpkg-deb --build --root-owner-group "$PKG_ROOT" "$OUT_DEB"
echo "Built Debian package: $OUT_DEB"
