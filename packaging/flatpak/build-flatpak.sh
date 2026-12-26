#!/bin/sh
set -eu

# Builds a single-file .flatpak bundle from a published Linux binary.
# Usage: ./packaging/flatpak/build-flatpak.sh <version> <path-to-binary> <output-dir>

VERSION="${1:?Version required (e.g. 1.3.0)}"
BINARY="${2:?Path to AudiobookDownload-linux-x64 required}"
OUT_DIR="${3:?Output directory required}"
SCRIPT_DIR="$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)"
APP_ID="io.github.swarup.audiobookdownloader"

if ! command -v flatpak-builder >/dev/null 2>&1 || ! command -v flatpak >/dev/null 2>&1; then
    echo "Error: flatpak and flatpak-builder are required." >&2
    exit 1
fi

WORK_DIR="$(mktemp -d)"
trap 'rm -rf "$WORK_DIR"' EXIT

STAGE="$WORK_DIR/stage"
BUILD_DIR="$WORK_DIR/build"
REPO_DIR="$WORK_DIR/repo"
mkdir -p "$STAGE" "$OUT_DIR"

cp "$BINARY" "$STAGE/AudiobookDownload-linux-x64"
cp "$SCRIPT_DIR/$APP_ID.desktop" "$STAGE/$APP_ID.desktop"
RELEASE_DATE="$(date -u +%Y-%m-%d)"
sed "s/version=\"[^\"]*\" date=\"[^\"]*\"/version=\"${VERSION}\" date=\"${RELEASE_DATE}\"/" \
    "$SCRIPT_DIR/$APP_ID.metainfo.xml" > "$STAGE/$APP_ID.metainfo.xml"
cp "$SCRIPT_DIR/$APP_ID.svg" "$STAGE/$APP_ID.svg"
cp "$SCRIPT_DIR/$APP_ID.png" "$STAGE/$APP_ID.png"
cp "$SCRIPT_DIR/$APP_ID.yml" "$STAGE/$APP_ID.yml"

STATE_DIR="$WORK_DIR/state"
flatpak-builder --force-clean --state-dir="$STATE_DIR" --repo="$REPO_DIR" "$BUILD_DIR" "$STAGE/$APP_ID.yml"

OUT_BUNDLE="$OUT_DIR/audiobook-downloader-${VERSION}-x86_64.flatpak"
flatpak build-bundle "$REPO_DIR" "$OUT_BUNDLE" "$APP_ID" \
    --runtime-repo=https://flathub.org/repo/flathub.flatpakrepo

echo "Built Flatpak bundle: $OUT_BUNDLE"
