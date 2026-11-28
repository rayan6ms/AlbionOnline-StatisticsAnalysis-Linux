> **Unofficial Linux Version (GPLv3 Community Fork)**
>
> This repository is an **unofficial, community-maintained Linux port** of
> [Triky313/AlbionOnline-StatisticsAnalysis](https://github.com/Triky313/AlbionOnline-StatisticsAnalysis)
> (based on upstream `v10.0.6`), licensed under **GNU GPLv3** (`LICENSE`).
>
> - **Looking for Windows?** Please download the official Windows version from the original repository: **[Triky313/AlbionOnline-StatisticsAnalysis](https://github.com/Triky313/AlbionOnline-StatisticsAnalysis/releases/latest)**. This fork publishes **Linux releases only**.
> - **All credit for the original application, design, protocol research, and Windows implementation belongs to [Triky313](https://github.com/Triky313) and the upstream contributors.** All in-app credits, Thanks, and Donation links remain pointed directly to Triky313.
> - **Please do NOT report Linux issues or ask for Linux support on Triky313's repository or Discord.** Report any Linux bugs or packaging issues on [this fork's issue tracker](https://github.com/rayan6ms/AlbionOnline-StatisticsAnalysis-Linux/issues) instead.

# AlbionOnline - Statistics Analysis (Linux Version)

[![Latest Linux Release](https://img.shields.io/github/v/release/rayan6ms/AlbionOnline-StatisticsAnalysis-Linux?style=for-the-badge&label=Linux%20Release&labelColor=1E2126&color=0C637F)](https://github.com/rayan6ms/AlbionOnline-StatisticsAnalysis-Linux/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/rayan6ms/AlbionOnline-StatisticsAnalysis-Linux/total?style=for-the-badge&labelColor=1E2126&color=EF476F)](https://github.com/rayan6ms/AlbionOnline-StatisticsAnalysis-Linux/releases)
[![Linux CI](https://img.shields.io/github/actions/workflow/status/rayan6ms/AlbionOnline-StatisticsAnalysis-Linux/linux-build-and-test.yml?style=for-the-badge&label=Linux%20Build%20%2B%20Tests&labelColor=1E2126&color=09C3A5)](https://github.com/rayan6ms/AlbionOnline-StatisticsAnalysis-Linux/actions/workflows/linux-build-and-test.yml)
[![GitHub Issues](https://img.shields.io/github/issues/rayan6ms/AlbionOnline-StatisticsAnalysis-Linux?style=for-the-badge&labelColor=1E2126&color=FBAF69)](https://github.com/rayan6ms/AlbionOnline-StatisticsAnalysis-Linux/issues)
[![Donate PayPal (Triky313)](https://img.shields.io/badge/paypal-support%20Triky313-1e477a?style=for-the-badge&labelColor=1E2126&color=1e477a)](https://www.paypal.com/donate/?hosted_button_id=N6T3CWXYNGHKC)
[![Support Triky313 on Patreon](https://img.shields.io/endpoint.svg?url=https%3A%2F%2Fshieldsio-patreon.vercel.app%2Fapi%3Fusername%3DTriky313%26type%3Dpatrons&style=for-the-badge)](https://patreon.com/Triky313)

A native Linux port of AlbionOnline - Statistics Analysis for live session tracking, dashboard charts, loot logging, damage meter, dungeon tracking, gathering & trade monitoring, crafting & Black Market calculator, guild/storage/map history, and player information.

<p align="center">
  <img src="https://user-images.githubusercontent.com/14247773/147143464-c36d0cba-dddb-4b34-bd2e-11e3f65e3289.png" data-canonical-src="https://user-images.githubusercontent.com/14247773/147143464-c36d0cba-dddb-4b34-bd2e-11e3f65e3289.png" width="360" height="360" alt="AlbionOnline Statistics Analysis Tool" />
</p>

## Getting Started (Linux)

All Linux packages are **self-contained** — **no `.NET` SDK or runtime installation is required**.

Download the latest Linux release from [**Releases**](https://github.com/rayan6ms/AlbionOnline-StatisticsAnalysis-Linux/releases/latest):

### Debian / Ubuntu / Linux Mint / Pop!_OS (`.deb`)
```bash
sudo apt install ./albion-statistics-analysis_*_amd64.deb
```
Dependencies (`libpcap`, `libicu`, `libcap2-bin`, `systemd`) and capture capabilities are configured automatically.

### Fedora / RHEL / openSUSE / Nobara (`.rpm`)
```bash
sudo dnf install ./albion-statistics-analysis-*.x86_64.rpm
```
Dependencies (`libpcap`, `libicu`, `libcap`, `systemd`) and capture capabilities are configured automatically.

### Universal Linux (`.AppImage`)
```bash
chmod +x AlbionOnline-StatisticsAnalysis-*-x86_64.AppImage
./AlbionOnline-StatisticsAnalysis-*-x86_64.AppImage
```
On first launch, the AppImage prompts once (`pkexec`/`sudo`) to install only the tiny capability-bearing `LinuxProbe` helper and its `systemd --user` service. You can also manage the helper explicitly with `--install-capture-service` or `--uninstall-capture-service`.

### Arch Linux / CachyOS / EndeavourOS (`PKGBUILD`)
Download `PKGBUILD` and `albion-statistics-analysis.install` from the release assets and run:
```bash
makepkg -si
```

### Portable Tarball (`.tar.gz`)
Requires `libpcap`, `libicu`, and `libcap`:
```bash
tar -xzf albion-statistics-analysis-*-linux-x64.tar.gz
cd albion-statistics-analysis-*-linux-x64
./install.sh
```

For full security boundaries, rollback/uninstall commands, and building from source, see [docs/linux-installation.md](docs/linux-installation.md).

### How Packet Capture Works on Linux
- The desktop GUI (`StatisticsAnalysisTool.LinuxDesktop`) runs **completely unprivileged**.
- Only the separate lightweight helper (`StatisticsAnalysisTool.LinuxProbe`) holds minimal Linux file capabilities (`cap_net_raw,cap_net_admin=ep`) to passively read Albion Online UDP traffic via `libpcap`.
- The helper runs as a `systemd --user` service that starts automatically when you open the app and stops cleanly when you close it.

## Is This Allowed
[Debate](https://forum.albiononline.com/index.php/Thread/124819-Regarding-3rd-Party-Software-and-Network-Traffic-aka-do-not-cheat-Update-16-45-U/) (Original link), [Clarified](https://forum.albiononline.com/index.php/Thread/153238-DPS-METER/#:~:text=As%20noted%20on%20the%20GitHub,to%20use%20it%20without%20concern.) (2023 short CM answer)

✅ Only monitors passive network traffic

✅ Does not modify the game client

✅ Does not track players outside your client's view

✅ Does not inject an overlay into the game

## FAQ

### Which operating systems are supported?
✅ **x86-64 Linux with `systemd`** (tested on Ubuntu 24.04 LTS, Debian 12, Fedora 44/45; compatible with Linux Mint, Pop!_OS, Arch, CachyOS, EndeavourOS, openSUSE, and other modern glibc + systemd distros)

🪟 **Windows:** Use the original upstream repository — **[Triky313/AlbionOnline-StatisticsAnalysis](https://github.com/Triky313/AlbionOnline-StatisticsAnalysis)**

❌ **macOS** is not supported

### Which Albion Online Linux clients are supported?
Native Linux **Steam**, **Flatpak Steam**, and the official **Standalone Linux Launcher**.

### Can I use the tool with GeForce Now?
No, unfortunately this is not technically possible because the game traffic runs remotely.

### Can I use the tool with a VPN?
Yes, `libpcap` captures on the `any` interface, which works with standard Linux VPN interfaces.

### Can I use the tool even if the game is not running?
Yes, most offline views (Item Search, Crafting, history) work without the game open. Set your default server in Settings so the tool knows which server's data to load.

## Upstream Wiki & Website
More documentation about how the tool's features work can be found on Triky313's original [Wiki](https://github.com/Triky313/AlbionOnline-StatisticsAnalysis/wiki) and [website](https://triky313.github.io/AlbionOnline-StatisticsAnalysis/).

## Support the Original Creator (Triky313)
All original design, features, and ongoing game-protocol work come from **Triky313**. Please support them directly:

[Patreon - Triky313](https://www.patreon.com/triky313)

<img src="https://user-images.githubusercontent.com/14247773/166248069-3211a206-b475-4e83-860b-e5c51b9554bf.png" data-canonical-src="https://www.patreon.com/triky313" width="40" height="40" alt="Patreon" />

[PayPal - Triky313](https://www.paypal.com/donate/?hosted_button_id=N6T3CWXYNGHKC)

<img src="https://user-images.githubusercontent.com/14247773/201472890-33a0ed70-7ef8-4804-aa84-46f0a84f3168.png" width="100" height="100" alt="PayPal QR" />

## Upstream Contributors
<!-- readme: contributors -start -->
<table>
<tr>
    <td align="center">
        <a href="https://github.com/Triky313">
            <img src="https://avatars.githubusercontent.com/u/14247773?v=4" width="50;" alt="Triky313"/>
            <br />
            <sub><b>Aaron Schultz</b></sub>
        </a>
    </td>
    <td align="center">
        <a href="https://github.com/arabinos">
            <img src="https://avatars.githubusercontent.com/u/115917138?v=4" width="50;" alt="arabinos"/>
            <br />
            <sub><b>Marcin Wieczorek</b></sub>
        </a>
    </td>
    <td align="center">
        <a href="https://github.com/bluenyx">
            <img src="https://avatars.githubusercontent.com/u/96876?v=4" width="50;" alt="bluenyx"/>
            <br />
            <sub><b>SeoheeKhang</b></sub>
        </a>
    </td>
    <td align="center">
        <a href="https://github.com/isnullibi">
            <img src="https://avatars.githubusercontent.com/u/100205074?v=4" width="50;" alt="isnullibi"/>
            <br />
            <sub><b>Null</b></sub>
        </a>
    </td>
    <td align="center">
        <a href="https://github.com/ewersonmssilva">
            <img src="https://avatars.githubusercontent.com/u/26557729?v=4" width="50;" alt="ewersonmssilva"/>
            <br />
            <sub><b>Ewerson</b></sub>
        </a>
    </td>
    <td align="center">
        <a href="https://github.com/NuberuSH">
            <img src="https://avatars.githubusercontent.com/u/45773746?v=4" width="50;" alt="NuberuSH"/>
            <br />
            <sub><b>Dani Tallón</b></sub>
        </a>
    </td></tr>
<tr>
    <td align="center">
        <a href="https://github.com/kkkingim">
            <img src="https://avatars.githubusercontent.com/u/22095496?v=4" width="50;" alt="kkkingim"/>
            <br />
            <sub><b>Vagitus</b></sub>
        </a>
    </td>
    <td align="center">
        <a href="https://github.com/Faeeth">
            <img src="https://avatars.githubusercontent.com/u/37340968?v=4" width="50;" alt="Faeeth"/>
            <br />
            <sub><b>Faeeth</b></sub>
        </a>
    </td>
    <td align="center">
        <a href="https://github.com/Me1onSeed">
            <img src="https://avatars.githubusercontent.com/u/81557800?v=4" width="50;" alt="Me1onSeed"/>
            <br />
            <sub><b>瓜子</b></sub>
        </a>
    </td>
    <td align="center">
        <a href="https://github.com/PurpleGale">
            <img src="https://avatars.githubusercontent.com/u/90148755?v=4" width="50;" alt="PurpleGale"/>
            <br />
            <sub><b>Null</b></sub>
        </a>
    </td>
    <td align="center">
        <a href="https://github.com/taco0603">
            <img src="https://avatars.githubusercontent.com/u/19679024?v=4" width="50;" alt="taco0603"/>
            <br />
            <sub><b>Null</b></sub>
        </a>
    </td>
    <td align="center">
        <a href="https://github.com/1027603857">
            <img src="https://avatars.githubusercontent.com/u/38471268?v=4" width="50;" alt="1027603857"/>
            <br />
            <sub><b>Null</b></sub>
        </a>
    </td></tr>
<tr>
    <td align="center">
        <a href="https://github.com/acelan">
            <img src="https://avatars.githubusercontent.com/u/71646?v=4" width="50;" alt="acelan"/>
            <br />
            <sub><b>AceLan Kao</b></sub>
        </a>
    </td>
    <td align="center">
        <a href="https://github.com/ivanmaxlogiudice">
            <img src="https://avatars.githubusercontent.com/u/3275920?v=4" width="50;" alt="ivanmaxlogiudice"/>
            <br />
            <sub><b>Iván Máximiliano, Lo Giudice</b></sub>
        </a>
    </td>
    <td align="center">
        <a href="https://github.com/devsurimlee">
            <img src="https://avatars.githubusercontent.com/u/53467957?v=4" width="50;" alt="devsurimlee"/>
            <br />
            <sub><b>Surim Lee</b></sub>
        </a>
    </td>
    <td align="center">
        <a href="https://github.com/lx78WyY0J5">
            <img src="https://avatars.githubusercontent.com/u/84735589?v=4" width="50;" alt="lx78WyY0J5"/>
            <br />
            <sub><b>Null</b></sub>
        </a>
    </td>
    <td align="center">
        <a href="https://github.com/rdayltx">
            <img src="https://avatars.githubusercontent.com/u/82792422?v=4" width="50;" alt="rdayltx"/>
            <br />
            <sub><b>DayLight</b></sub>
        </a>
    </td>
    <td align="center">
        <a href="https://github.com/zenion">
            <img src="https://avatars.githubusercontent.com/u/4081449?v=4" width="50;" alt="zenion"/>
            <br />
            <sub><b>Josh Stout</b></sub>
        </a>
    </td></tr>
<tr>
    <td align="center">
        <a href="https://github.com/Kukkimonsuta">
            <img src="https://avatars.githubusercontent.com/u/737093?v=4" width="50;" alt="Kukkimonsuta"/>
            <br />
            <sub><b>Lukáš Novotný</b></sub>
        </a>
    </td>
    <td align="center">
        <a href="https://github.com/Dibort">
            <img src="https://avatars.githubusercontent.com/u/7732931?v=4" width="50;" alt="Dibort"/>
            <br />
            <sub><b>Null</b></sub>
        </a>
    </td>
    <td align="center">
        <a href="https://github.com/dyj0816">
            <img src="https://avatars.githubusercontent.com/u/40786887?v=4" width="50;" alt="dyj0816"/>
            <br />
            <sub><b>Redmeier</b></sub>
        </a>
    </td>
    <td align="center">
        <a href="https://github.com/mleen4">
            <img src="https://avatars.githubusercontent.com/u/63968148?v=4" width="50;" alt="mleen4"/>
            <br />
            <sub><b>Michael</b></sub>
        </a>
    </td></tr>
</table>
<!-- readme: contributors -end -->
