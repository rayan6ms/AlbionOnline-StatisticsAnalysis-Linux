#!/usr/bin/env bash
set -euo pipefail

script_path="$(realpath "${BASH_SOURCE[0]}")"
bundle_root="$(cd "$(dirname "$script_path")" && pwd)"
# shellcheck source=package-common.sh
source "$bundle_root/lib/package-common.sh"

usage() {
  echo "Usage: ./install.sh [options]"
  echo
  echo "Installs or upgrades the versioned desktop and capture-helper bundle."
  usage_common
}

if ! parse_common_options "$@"; then
  usage
  exit 0
fi

for command_name in realpath sha256sum find install; do
  command -v "$command_name" >/dev/null || die "Required command is missing: $command_name"
done

release_id="$(tr -d '\r\n' < "$bundle_root/VERSION")"
validate_release_id "$release_id"

(
  cd "$bundle_root"
  sha256sum --check --strict SHA256SUMS
) >/dev/null || die "Package checksum verification failed."

desktop_source="$bundle_root/payload/desktop/StatisticsAnalysisTool.LinuxDesktop"
helper_source="$bundle_root/payload/capture/StatisticsAnalysisTool.LinuxProbe"
unit_source="$bundle_root/systemd/$unit_name"
desktop_entry_source="$bundle_root/applications/albion-statistics-analysis.desktop"
icon_source="$bundle_root/icons/albion-statistics-analysis.png"
helper_needs_libpcap=false
if [[ -f "$bundle_root/payload/capture/StatisticsAnalysisTool.LinuxProbe.dll" ]]; then
  helper_needs_libpcap=true
  system_libpcap="$(find_system_libpcap)"
fi
require_icu

[[ -x "$desktop_source" ]] || die "Desktop apphost is missing or not executable."
[[ -x "$helper_source" ]] || die "Capture-helper apphost is missing or not executable."
[[ -f "$unit_source" ]] || die "Systemd unit is missing."
[[ -f "$desktop_entry_source" ]] || die "Desktop entry is missing."
[[ -f "$icon_source" ]] || die "Application icon is missing."

rooted_release_root="$(rooted "$release_root")"
rooted_current_link="$(rooted "$current_link")"
rooted_previous_link="$(rooted "$previous_link")"
release_path="$rooted_release_root/$release_id"
temporary_release="$rooted_release_root/.installing-$release_id-$$"

if [[ -e "$release_path" || -L "$release_path" ]]; then
  die "Release is already installed: $release_id"
fi

prepare_system_mutation
if [[ -z "$staging_root" ]]; then
  for command_name in setcap getcap; do
    command -v "$command_name" >/dev/null || die "Required command is missing: $command_name"
  done
fi
service_was_active=false
if can_manage_user_service \
  && systemctl --user is-active --quiet "$unit_name"; then
  service_was_active=true
fi
stop_user_service

installation_complete=false
cleanup_failed_install() {
  set +e
  if [[ -n "${temporary_release:-}" ]]; then
    run_root rm -rf -- "$temporary_release"
  fi
  if [[ "$installation_complete" != true
        && "$service_was_active" == true ]] \
     && can_manage_user_service; then
    systemctl --user daemon-reload
    systemctl --user start "$unit_name"
  fi
}
trap cleanup_failed_install EXIT

run_root install -d -m 0755 "$rooted_release_root"
run_root rm -rf -- "$temporary_release"
run_root install -d -m 0755 \
  "$temporary_release/desktop" \
  "$temporary_release/capture" \
  "$temporary_release/management/lib"
run_root cp -a "$bundle_root/payload/desktop/." "$temporary_release/desktop/"
run_root cp -a "$bundle_root/payload/capture/." "$temporary_release/capture/"
run_root install -m 0755 \
  "$bundle_root/rollback.sh" \
  "$temporary_release/management/rollback.sh"
run_root install -m 0755 \
  "$bundle_root/uninstall.sh" \
  "$temporary_release/management/uninstall.sh"
run_root install -m 0644 \
  "$bundle_root/lib/package-common.sh" \
  "$temporary_release/management/lib/package-common.sh"
run_root install -o root -g root -m 0644 "$bundle_root/VERSION" "$temporary_release/VERSION" 2>/dev/null \
  || run_root install -m 0644 "$bundle_root/VERSION" "$temporary_release/VERSION"
run_root find "$temporary_release" -type d -exec chmod 0755 {} +
run_root find "$temporary_release" -type f -exec chmod 0644 {} +
run_root chmod 0755 \
  "$temporary_release/desktop/StatisticsAnalysisTool.LinuxDesktop" \
  "$temporary_release/capture/StatisticsAnalysisTool.LinuxProbe" \
  "$temporary_release/management/rollback.sh" \
  "$temporary_release/management/uninstall.sh"
if [[ "$helper_needs_libpcap" == true ]]; then
  run_root install -d -m 0755 \
    "$temporary_release/capture/runtimes/linux-x64/lib/net7.0"
  run_root ln -s "$system_libpcap" "$temporary_release/capture/libpcap.so"
  run_root ln -s \
    "$system_libpcap" \
    "$temporary_release/capture/runtimes/linux-x64/lib/net7.0/libpcap.so"
fi

if [[ -z "$staging_root" ]]; then
  run_root chown -R root:root "$temporary_release"
  run_root setcap cap_net_raw,cap_net_admin=ep \
    "$temporary_release/capture/StatisticsAnalysisTool.LinuxProbe"
  installed_capabilities="$(getcap "$temporary_release/capture/StatisticsAnalysisTool.LinuxProbe")"
  if [[ "$installed_capabilities" != *"cap_net_admin,cap_net_raw=ep"* \
        && "$installed_capabilities" != *"cap_net_raw,cap_net_admin=ep"* \
        && "$installed_capabilities" != *"cap_net_admin,cap_net_raw+ep"* \
        && "$installed_capabilities" != *"cap_net_raw,cap_net_admin+ep"* ]]; then
    die "Capture capabilities were not installed as expected: $installed_capabilities"
  fi
fi

run_root mv -- "$temporary_release" "$release_path"
temporary_release=""

old_current=""
if [[ -L "$rooted_current_link" ]]; then
  old_current="$(readlink "$rooted_current_link")"
  validate_release_target "$old_current"
fi

if [[ -n "$old_current" ]]; then
  atomic_symlink "$old_current" "$rooted_previous_link"
fi
atomic_symlink "releases/$release_id" "$rooted_current_link"

rooted_helper_link="$(rooted "$helper_link")"
rooted_desktop_link="$(rooted "$desktop_link")"
if [[ -e "$rooted_helper_link" && ! -L "$rooted_helper_link" ]]; then
  [[ "$helper_link" == "/usr/local/libexec/albion-statistics-analysis" ]] \
    || die "Refusing unexpected helper compatibility path."
  run_root rm -rf -- "$rooted_helper_link"
fi
atomic_symlink "../lib/albion-statistics-analysis/current/capture" "$rooted_helper_link"
atomic_symlink \
  "../lib/albion-statistics-analysis/current/desktop/StatisticsAnalysisTool.LinuxDesktop" \
  "$rooted_desktop_link"
atomic_symlink \
  "../lib/albion-statistics-analysis/current/management/rollback.sh" \
  "$(rooted "$rollback_link")"
atomic_symlink \
  "../lib/albion-statistics-analysis/current/management/uninstall.sh" \
  "$(rooted "$uninstall_link")"

run_root install -d -m 0755 \
  "$(dirname "$(rooted "$unit_path")")" \
  "$(dirname "$(rooted "$desktop_entry_path")")" \
  "$(dirname "$(rooted "$icon_path")")" \
  "$(dirname "$(rooted "$pixmap_icon_path")")"
run_root install -m 0644 "$unit_source" "$(rooted "$unit_path")"
run_root install -m 0644 "$desktop_entry_source" "$(rooted "$desktop_entry_path")"
run_root install -m 0644 "$icon_source" "$(rooted "$icon_path")"
run_root install -m 0644 "$icon_source" "$(rooted "$pixmap_icon_path")"
run_root rm -f -- "$(rooted "$legacy_icon_path")"
refresh_desktop_caches

reload_and_start_user_service "$service_was_active"
installation_complete=true
trap - EXIT

echo "Installed AlbionOnline StatisticsAnalysisTool release $release_id."
if [[ -n "$old_current" ]]; then
  echo "Rollback target: ${old_current#releases/}"
fi
echo "Desktop command: $desktop_link"
echo "Rollback command: $rollback_link"
echo "Uninstall command: $uninstall_link"
echo "Capture service: $unit_name"
