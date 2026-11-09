# AlbionOnline StatisticsAnalysisTool for Linux

This bundle contains the self-contained Avalonia desktop and the minimal
capability-bearing packet-capture helper. A .NET SDK or repository checkout is
not required on the target machine.

Supported package target: x86-64 Linux with systemd, ICU, and libpcap.

- Fedora: `libicu` and `libpcap`
- Debian/Ubuntu: the distribution's versioned `libicu` package and `libpcap0.8`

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
