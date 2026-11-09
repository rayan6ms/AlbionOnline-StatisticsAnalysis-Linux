# Linux Installation & Usage

This unofficial Linux port provides an unprivileged Avalonia desktop application
(`StatisticsAnalysisTool.LinuxDesktop`) paired with a separate `libpcap` packet-capture
helper (`StatisticsAnalysisTool.LinuxProbe`) communicating over a private per-user
Unix domain socket (`$XDG_RUNTIME_DIR/albion-statistics-analysis/capture-v2.sock`).

> **Note:** Please report Linux-specific issues on this fork's issue tracker rather
> than the upstream Windows repository.

## Prerequisites

- **x86-64 Linux** with a graphical desktop session (X11 or Wayland/XWayland), `systemd --user`, `libpcap`, and `libicu`:
  - **Fedora:** `sudo dnf install libpcap libicu libcap`
  - **Ubuntu 24.04+:** `sudo apt install libpcap0.8t64 libicu74 libcap2-bin`
  - **Debian 12 / Ubuntu 22.04:** `sudo apt install libpcap0.8 libicu72 libcap2-bin`
- **Albion Online** installed locally (native Linux Steam client, standalone client, or Proton/Wine).

## Install From a Release Archive

1. Download `albion-statistics-analysis-<version>-linux-x64.tar.gz` and its `.sha256` file from this fork's **Releases** page.
2. Verify and extract the archive:

```bash
sha256sum --check albion-statistics-analysis-<version>-linux-x64.tar.gz.sha256
tar -xzf albion-statistics-analysis-<version>-linux-x64.tar.gz
cd albion-statistics-analysis-<version>-linux-x64
./install.sh
```

The installer verifies every bundled file before requesting `sudo`, installs immutable
root-owned release files under `/usr/local/lib/albion-statistics-analysis`, grants
`cap_net_raw,cap_net_admin=ep` **only** to the capture helper binary (never to the
desktop GUI), registers `albion-statistics-analysis-capture.service` under
`systemd --user` (started on demand when the desktop app opens and stopped when it closes),
and registers the desktop application launcher.

Launch the app from your desktop menu or run:

```bash
albion-statistics-analysis
```

## Upgrade, Rollback & Uninstall

- **Upgrade:** extract a newer release bundle and run `./install.sh`. The previous version is kept automatically for rollback.
- **Rollback:**
  ```bash
  albion-statistics-analysis-rollback
  ```
- **Uninstall** (removes all system files, capabilities, and the systemd unit while preserving user settings and data under `~/.config/albion-statistics-analysis`, `~/.local/share/albion-statistics-analysis`, and `~/.local/state/albion-statistics-analysis`):
  ```bash
  albion-statistics-analysis-uninstall
  ```

## Building From Source

Requires the **.NET 10 SDK** (`dotnet`).

```bash
# Build a self-contained x86-64 tar bundle under artifacts/linux-package/
scripts/linux-package-build.sh

# Run full cross-build, tests, and staged lifecycle smoke checks
scripts/linux-v10-acceptance-smoke.sh
```

For quick development runs without installing system-wide:

```bash
# Terminal 1: elevated capture helper (asks for sudo only for the probe)
scripts/linux-capture-service.sh 1 any

# Terminal 2: unprivileged Avalonia desktop
scripts/linux-desktop.sh
```

## Security & Privilege Boundary

- The Avalonia desktop (`StatisticsAnalysisTool.LinuxDesktop`) runs completely unprivileged with zero Linux capabilities.
- Only the root-owned capture helper (`StatisticsAnalysisTool.LinuxProbe`) holds `CAP_NET_RAW` and `CAP_NET_ADMIN` to read Albion Online UDP traffic via `libpcap`.
- The IPC v2 socket lives in `$XDG_RUNTIME_DIR/albion-statistics-analysis` (mode `0700`) and verifies peer UIDs using Linux `SO_PEERCRED`.
- User settings, caches, and per-server data files are written atomically with mode `0600`.
