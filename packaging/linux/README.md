# Audiobook Downloader for Linux (GTK 4)

Native GTK 4 port built for keyboard and Orca screen-reader accessibility across Debian/Ubuntu/Linux Mint (`apt`), Fedora (`dnf`), and Flatpak.

## Install

### Flatpak (recommended)
Download `audiobook-downloader-<version>-x86_64.flatpak` from the GitHub Release page:
```bash
flatpak install --user ./audiobook-downloader-<version>-x86_64.flatpak
flatpak run io.github.swarup.audiobookdownloader
```
When a newer GitHub Release is published, the app automatically prompts you on startup, downloads the new `.flatpak` bundle to `~/Downloads`, and installs it with `flatpak-spawn --host flatpak install --user -y --reinstall`. If host Flatpak access is restricted, it shows a one-click **Copy command** button and release page link.

### Debian / Ubuntu / Linux Mint (`apt`)
```bash
sudo apt install ./audiobook-downloader_<version>_amd64.deb
```

### Fedora (`dnf`)
```bash
sudo dnf install ./audiobook-downloader-<version>-1.x86_64.rpm
```

### Portable binary / universal installer
```bash
./install.sh ./AudiobookDownload-linux-x64
```
`install.sh` detects `apt-get`, `dnf`, `pacman`, or `zypper` and installs GTK 4 and recommended tools (`ffmpeg`, `libnotify`, `zenity`). Pass `--user` to install to `~/.local/bin` without `sudo`.

## Cutting a GitHub Release
1. Add a `## [<version>]` section to `CHANGELOG.md`.
2. Push a tag (`git tag v1.3.1 && git push origin v1.3.1`) or run **Actions → Release → Run workflow** on GitHub.
3. GitHub Actions automatically builds, self-tests, and attaches:
   - `audiobook-downloader-<version>-x86_64.flatpak`
   - `audiobook-downloader_<version>_amd64.deb`
   - `audiobook-downloader-<version>-1.x86_64.rpm`
   - `AudiobookDownload-linux-x64`
   - `install.sh`
