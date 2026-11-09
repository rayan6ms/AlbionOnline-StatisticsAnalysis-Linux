#!/usr/bin/env bash
set -euo pipefail

script_path="$(realpath "${BASH_SOURCE[0]}")"
bundle_root="$(cd "$(dirname "$script_path")" && pwd)"
# shellcheck source=package-common.sh
source "$bundle_root/lib/package-common.sh"

usage() {
  echo "Usage: ./rollback.sh [options]"
  echo
  echo "Swaps the installed current and previous releases."
  usage_common
}

if ! parse_common_options "$@"; then
  usage
  exit 0
fi

prepare_system_mutation

rooted_current_link="$(rooted "$current_link")"
rooted_previous_link="$(rooted "$previous_link")"
[[ -L "$rooted_current_link" ]] || die "No current release is installed."
[[ -L "$rooted_previous_link" ]] || die "No previous release is available."

current_target="$(readlink "$rooted_current_link")"
previous_target="$(readlink "$rooted_previous_link")"
validate_release_target "$current_target"
validate_release_target "$previous_target"
[[ -d "$(rooted "$package_root")/$current_target" ]] \
  || die "Current release target is missing: $current_target"
[[ -d "$(rooted "$package_root")/$previous_target" ]] \
  || die "Previous release target is missing: $previous_target"

service_was_active=false
if [[ -z "$staging_root" && "$start_service" == true ]] \
  && systemctl --user is-active --quiet "$unit_name"; then
  service_was_active=true
fi
stop_user_service
atomic_symlink "$previous_target" "$rooted_current_link"
atomic_symlink "$current_target" "$rooted_previous_link"
reload_and_start_user_service "$service_was_active"

echo "Rolled back to ${previous_target#releases/}."
echo "Former current release ${current_target#releases/} remains available."
