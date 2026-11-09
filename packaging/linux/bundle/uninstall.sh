#!/usr/bin/env bash
set -euo pipefail

script_path="$(realpath "${BASH_SOURCE[0]}")"
bundle_root="$(cd "$(dirname "$script_path")" && pwd)"
# shellcheck source=package-common.sh
source "$bundle_root/lib/package-common.sh"

usage() {
  echo "Usage: ./uninstall.sh [options]"
  echo
  echo "Removes system payloads while preserving per-user configuration and state."
  usage_common
}

if ! parse_common_options "$@"; then
  usage
  exit 0
fi

prepare_system_mutation
stop_user_service

if [[ -z "$staging_root" && "$start_service" == true ]]; then
  systemctl --user disable "$unit_name" >/dev/null 2>&1 || true
fi

[[ "$package_root" == "/usr/local/lib/albion-statistics-analysis" ]] \
  || die "Refusing unexpected package root."
[[ "$helper_link" == "/usr/local/libexec/albion-statistics-analysis" ]] \
  || die "Refusing unexpected helper link."

for installed_path in \
  "$desktop_link" \
  "$rollback_link" \
  "$uninstall_link" \
  "$helper_link" \
  "$unit_path" \
  "$desktop_entry_path" \
  "$icon_path" \
  "$pixmap_icon_path" \
  "$legacy_icon_path"; do
  run_root rm -rf -- "$(rooted "$installed_path")"
done
run_root rm -rf -- "$(rooted "$package_root")"
refresh_desktop_caches

if [[ -z "$staging_root" && "$start_service" == true ]]; then
  systemctl --user daemon-reload
fi

echo "AlbionOnline StatisticsAnalysisTool Linux package removed."
preserved_data_message
