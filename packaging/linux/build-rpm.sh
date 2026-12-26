#!/bin/sh
set -eu

# Builds a Fedora/RHEL (.rpm) package for install via dnf.
# Usage: ./packaging/linux/build-rpm.sh <version> <path-to-binary> <output-dir>

VERSION="${1:?Version required (e.g. 1.3.0)}"
BINARY="${2:?Path to AudiobookDownload-linux-x64 required}"
OUT_DIR="${3:?Output directory required}"
SCRIPT_DIR="$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)"

if ! command -v rpmbuild >/dev/null 2>&1; then
    echo "Error: rpmbuild is required to build an .rpm package." >&2
    exit 1
fi

WORK_DIR="$(mktemp -d)"
trap 'rm -rf "$WORK_DIR"' EXIT

RPM_TOP="$WORK_DIR/rpmbuild"
mkdir -p "$RPM_TOP/BUILD" "$RPM_TOP/RPMS" "$RPM_TOP/SOURCES" "$RPM_TOP/SPECS" "$RPM_TOP/SRPMS"

cp "$BINARY" "$RPM_TOP/SOURCES/audiobook-downloader"
cp "$SCRIPT_DIR/audiobook-downloader.desktop" "$RPM_TOP/SOURCES/audiobook-downloader.desktop"

cat > "$RPM_TOP/SPECS/audiobook-downloader.spec" <<EOF
Name:           audiobook-downloader
Version:        ${VERSION}
Release:        1%{?dist}
Summary:        Download and play audiobooks with keyboard and Orca support
License:        GPL-3.0-or-later
URL:            https://github.com/swarup-developer/audiobook-downloader
BuildArch:      x86_64
AutoReqProv:    no
Requires:       gtk4
Recommends:     ffmpeg-free, libnotify, zenity, pipewire-utils

%define __strip /bin/true
%define debug_package %{nil}

%description
Audiobook Downloader backs up Audible books you own and searches free
public-domain books from LibriVox, the Internet Archive, and Project
Gutenberg. Built with GTK 4 for keyboard and Orca screen-reader users.

%install
mkdir -p %{buildroot}/usr/bin
mkdir -p %{buildroot}/usr/share/applications
install -m 0755 %{_sourcedir}/audiobook-downloader %{buildroot}/usr/bin/audiobook-downloader
install -m 0644 %{_sourcedir}/audiobook-downloader.desktop %{buildroot}/usr/share/applications/audiobook-downloader.desktop

%files
/usr/bin/audiobook-downloader
/usr/share/applications/audiobook-downloader.desktop
EOF

rpmbuild --define "_topdir $RPM_TOP" -bb "$RPM_TOP/SPECS/audiobook-downloader.spec"

mkdir -p "$OUT_DIR"
BUILT_RPM="$(find "$RPM_TOP/RPMS" -name '*.rpm' | head -n 1)"
if [ -z "$BUILT_RPM" ]; then
    echo "Error: rpmbuild did not produce an .rpm file." >&2
    exit 1
fi
OUT_RPM="$OUT_DIR/audiobook-downloader-${VERSION}-1.x86_64.rpm"
cp "$BUILT_RPM" "$OUT_RPM"
echo "Built Fedora RPM package: $OUT_RPM"
