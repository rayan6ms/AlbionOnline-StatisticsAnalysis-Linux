# AlbionOnline StatisticsAnalysisTool for Linux

This bundle contains the self-contained Avalonia desktop and the minimal
capability-bearing packet-capture helper. A .NET SDK or repository checkout is
not required on the target machine.

Supported package target: x86-64 systemd Linux with ICU, libpcap, and libcap.

- **Debian / Ubuntu / Linux Mint / Pop!_OS (`.deb`):**
  ```bash
  sudo apt install ./albion-statistics-analysis_*_amd64.deb
  ```
- **Fedora / RHEL / openSUSE / Nobara (`.rpm`):**
  ```bash
  sudo dnf install ./albion-statistics-analysis-*.x86_64.rpm
  ```
- **Universal AppImage (`.AppImage`):**
  ```bash
  chmod +x AlbionOnline-StatisticsAnalysis-*-x86_64.AppImage
  ./AlbionOnline-StatisticsAnalysis-*-x86_64.AppImage
  ```
  On first run, the AppImage prompts once (`pkexec`/`sudo`) to install only the
  capability-bearing capture helper (`LinuxProbe`) and systemd user service.
  You can also manage the helper explicitly with `--install-capture-service` or
  `--uninstall-capture-service`.
- **Arch Linux / CachyOS / EndeavourOS (`PKGBUILD`):**
  Build and install using the generated `arch/PKGBUILD` and `arch/albion-statistics-analysis.install`
  with `makepkg -si`.
- **Portable tarball (`.tar.gz`):** Extract and run `./install.sh` below.

All packages are built from a single self-contained publish pass with:

```bash
./scripts/linux-package-formats.sh --version v10.0.6
```

A normal graphical workstation already supplies the display, font, and
standard C++ runtime libraries required by Avalonia. Minimal/container images
may need those desktop libraries separately and are used only for package
lifecycle validation.

## Install or upgrade

Run the installer as your normal desktop user:

```bash
./install.sh
```

The installer verifies the bundle checksums, asks `sudo` only for system-owned
files and capture-helper capabilities, and registers the per-user capture
service (started on demand when the desktop app opens and stopped on exit).
The desktop itself always runs unprivileged.

Launch it from the desktop menu or with:

```bash
albion-statistics-analysis
```

## Roll back

The immediately preceding version remains installed:

```bash
albion-statistics-analysis-rollback
```

Rollback swaps the `current` and `previous` release pointers, so the newer
version remains available if the rollback needs to be reversed.

## Uninstall

```bash
albion-statistics-analysis-uninstall
```

Uninstall removes the application, helper capabilities, systemd unit, desktop
entry, and icons. It deliberately preserves settings and diagnostic snapshots
under the user's XDG configuration and state directories.

`SHA256SUMS` and the archive checksum detect accidental corruption; they do not
authenticate the publisher. A signed repository/package release remains a
release-gate requirement.
