#!/usr/bin/env bash
set -euo pipefail

unit_name="albion-statistics-analysis-capture.service"
install_root="/usr/local/libexec/albion-statistics-analysis"
system_unit_dir="/usr/local/lib/systemd/user"
unit_path="$system_unit_dir/$unit_name"
package_root="/usr/local/lib/albion-statistics-analysis"
package_uninstaller="$package_root/current/management/uninstall.sh"

if [[ "$(uname -s)" != "Linux" ]]; then
  echo "The capture service uninstaller only supports Linux." >&2
  exit 1
fi

if [[ -x "$package_uninstaller" ]]; then
  exec "$package_uninstaller" "$@"
fi

if [[ "$install_root" != "/usr/local/libexec/albion-statistics-analysis" ]]; then
  echo "Refusing unexpected install root: $install_root" >&2
  exit 1
fi

sudo -v
systemctl --user disable --now "$unit_name" >/dev/null 2>&1 || true
sudo rm -f -- "$unit_path"
systemctl --user daemon-reload
sudo rm -rf -- "$install_root"

echo "Capture service removed. Diagnostic snapshots in ${XDG_STATE_HOME:-$HOME/.local/state}/albion-statistics-analysis were preserved."
