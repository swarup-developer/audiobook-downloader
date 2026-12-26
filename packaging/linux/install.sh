#!/bin/sh
set -eu

# Universal installer for Audiobook Downloader on Linux.
# Supports Debian/Ubuntu/Linux Mint (apt), Fedora/RHEL (dnf), Arch (pacman),
# and openSUSE (zypper). All messages are in English.

SCRIPT_DIR="$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)"
BINARY=""
USER_MODE=0
SKIP_DEPS=0

for arg in "$@"; do
    case "$arg" in
        --user) USER_MODE=1 ;;
        --skip-deps) SKIP_DEPS=1 ;;
        --help|-h)
            echo "Usage: $0 [--user] [--skip-deps] [path-to-AudiobookDownload-linux-x64]"
            echo "  --user       Install into ~/.local/bin without sudo"
            echo "  --skip-deps  Do not install system runtime packages (apt/dnf)"
            exit 0
            ;;
        *) BINARY="$arg" ;;
    esac
done

if [ -z "$BINARY" ]; then
    for candidate in \
        "$SCRIPT_DIR/AudiobookDownload-linux-x64" \
        "$SCRIPT_DIR/audiobook-downloader" \
        "$PWD/AudiobookDownload-linux-x64"; do
        if [ -f "$candidate" ]; then
            BINARY="$candidate"
            break
        fi
    done
fi

if [ -z "$BINARY" ] || [ ! -f "$BINARY" ]; then
    echo "Error: Could not find AudiobookDownload-linux-x64." >&2
    echo "Pass its path as an argument, or place it next to install.sh." >&2
    exit 1
fi

install_deps() {
    if [ "$SKIP_DEPS" -eq 1 ]; then
        echo "Skipping runtime dependency installation (--skip-deps)."
        return 0
    fi

    SUDO=""
    if [ "$(id -u)" -ne 0 ] && command -v sudo >/dev/null 2>&1; then
        SUDO="sudo"
    fi

    if command -v apt-get >/dev/null 2>&1; then
        echo "Detected Debian/Ubuntu/Mint (apt). Installing runtime dependencies..."
        $SUDO apt-get update
        $SUDO apt-get install -y libgtk-4-1 ffmpeg libnotify-bin zenity
    elif command -v dnf >/dev/null 2>&1; then
        echo "Detected Fedora/RHEL (dnf). Installing runtime dependencies..."
        $SUDO dnf install -y gtk4 libnotify zenity
        if ! command -v ffplay >/dev/null 2>&1; then
            echo "Note: Install ffmpeg-free (or RPM Fusion ffmpeg) for built-in audio playback."
            $SUDO dnf install -y ffmpeg-free || true
        fi
    elif command -v pacman >/dev/null 2>&1; then
        echo "Detected Arch Linux (pacman). Installing runtime dependencies..."
        $SUDO pacman -S --needed --noconfirm gtk4 ffmpeg libnotify zenity
    elif command -v zypper >/dev/null 2>&1; then
        echo "Detected openSUSE (zypper). Installing runtime dependencies..."
        $SUDO zypper install -y libgtk-4-1 ffmpeg libnotify-tools zenity
    else
        echo "Warning: No supported package manager (apt/dnf/pacman/zypper) found." >&2
        echo "Make sure GTK 4, ffmpeg, libnotify, and zenity are installed." >&2
    fi
}

install_deps

if [ "$USER_MODE" -eq 1 ]; then
    BIN_DIR="$HOME/.local/bin"
    APP_DIR="$HOME/.local/share/applications"
    mkdir -p "$BIN_DIR" "$APP_DIR"
    install -m 0755 "$BINARY" "$BIN_DIR/audiobook-downloader"
    install -m 0644 "$SCRIPT_DIR/audiobook-downloader.desktop" "$APP_DIR/audiobook-downloader.desktop"
    echo "Installed to $BIN_DIR/audiobook-downloader"
else
    SUDO=""
    if [ "$(id -u)" -ne 0 ] && command -v sudo >/dev/null 2>&1; then
        SUDO="sudo"
    fi
    $SUDO install -d /usr/local/bin /usr/share/applications
    $SUDO install -m 0755 "$BINARY" /usr/local/bin/audiobook-downloader
    $SUDO install -m 0644 "$SCRIPT_DIR/audiobook-downloader.desktop" /usr/share/applications/audiobook-downloader.desktop
    echo "Installed to /usr/local/bin/audiobook-downloader"
fi

echo "Done! Launch 'Audiobook Downloader' from your app menu or run: audiobook-downloader"
