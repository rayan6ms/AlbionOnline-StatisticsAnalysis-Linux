#!/usr/bin/env bash

package_root="/usr/local/lib/albion-statistics-analysis"
release_root="$package_root/releases"
current_link="$package_root/current"
previous_link="$package_root/previous"
helper_link="/usr/local/libexec/albion-statistics-analysis"
desktop_link="/usr/local/bin/albion-statistics-analysis"
rollback_link="/usr/local/bin/albion-statistics-analysis-rollback"
uninstall_link="/usr/local/bin/albion-statistics-analysis-uninstall"
unit_name="albion-statistics-analysis-capture.service"
unit_path="/usr/local/lib/systemd/user/$unit_name"
desktop_entry_path="/usr/local/share/applications/albion-statistics-analysis.desktop"
icon_path="/usr/local/share/icons/hicolor/128x128/apps/albion-statistics-analysis.png"
pixmap_icon_path="/usr/local/share/pixmaps/albion-statistics-analysis.png"
legacy_icon_path="/usr/local/share/icons/hicolor/80x80/apps/albion-statistics-analysis.png"

staging_root=""
start_service=true

die() {
  echo "$*" >&2
  exit 1
}

usage_common() {
  echo "  --staging-root <path>  Prefix system paths and skip sudo/systemd/capability changes."
  echo "  --no-start             Do not reload or restart the user capture service."
}

parse_common_options() {
  while (($# > 0)); do
    case "$1" in
      --staging-root)
        (($# >= 2)) && [[ -n "$2" ]] || die "--staging-root requires a path."
        staging_root="$(realpath -m "$2")"
        shift 2
        ;;
      --no-start)
        start_service=false
        shift
        ;;
      --help|-h)
        return 2
        ;;
      *)
        die "Unknown argument: $1"
        ;;
    esac
  done

  [[ "$(uname -s)" == "Linux" ]] || die "This package only supports Linux."

  if [[ -n "$staging_root" ]]; then
    case "$staging_root" in
      /|/usr|/usr/local|/tmp)
        die "Refusing unsafe staging root: $staging_root"
        ;;
    esac
    mkdir -p "$staging_root"
  fi
}

rooted() {
  printf '%s%s\n' "$staging_root" "$1"
}

run_root() {
  if [[ -n "$staging_root" ]] || ((EUID == 0)); then
    "$@"
  else
    sudo "$@"
  fi
}

prepare_system_mutation() {
  if [[ -z "$staging_root" ]]; then
    if ((EUID != 0)); then
      command -v sudo >/dev/null || die "Required command is missing: sudo"
      sudo -v
    fi
    if [[ "$start_service" == true ]]; then
      command -v systemctl >/dev/null || die "Required command is missing: systemctl"
    fi
  fi
}

find_system_libpcap() {
  local system_libpcap
  system_libpcap="$(
    ldconfig -p 2>/dev/null \
      | awk '$1 ~ /^libpcap\.so\.[0-9]/ && !found { found = $NF } END { if (found) print found }'
  )"

  if [[ -z "$system_libpcap" ]]; then
    for candidate in \
      /lib64/libpcap.so.1 \
      /usr/lib64/libpcap.so.1 \
      /usr/lib/x86_64-linux-gnu/libpcap.so.0.8; do
      if [[ -e "$candidate" ]]; then
        system_libpcap="$candidate"
        break
      fi
    done
  fi

  [[ -n "$system_libpcap" ]] \
    || die "libpcap was not found. Install libpcap on Fedora or libpcap0.8 on Debian/Ubuntu."
  printf '%s\n' "$system_libpcap"
}

require_icu() {
  if ! ldconfig -p 2>/dev/null | awk '$1 ~ /^libicuuc\.so/ { found = 1 } END { exit !found }'; then
    die "ICU was not found. Install libicu on Fedora or the matching libicu package on Debian/Ubuntu."
  fi
}

validate_release_id() {
  [[ "$1" =~ ^[A-Za-z0-9][A-Za-z0-9._+-]{0,127}$ ]] \
    || die "Invalid release identifier: $1"
}

validate_release_target() {
  [[ "$1" =~ ^releases/([A-Za-z0-9][A-Za-z0-9._+-]{0,127})$ ]] \
    || die "Unsafe release link target: $1"
}

atomic_symlink() {
  local target="$1"
  local destination="$2"
  local destination_root
  local temporary
  destination_root="$(dirname "$destination")"
  temporary="$destination.tmp.$$"

  run_root mkdir -p "$destination_root"
  run_root rm -f -- "$temporary"
  run_root ln -s "$target" "$temporary"
  run_root mv -fT -- "$temporary" "$destination"
}

can_manage_user_service() {
  [[ -z "$staging_root" && "$start_service" == true ]] \
    && ((EUID != 0)) \
    && command -v systemctl >/dev/null \
    && systemctl --user show-environment >/dev/null 2>&1
}

stop_user_service() {
  if can_manage_user_service; then
    systemctl --user stop "$unit_name" >/dev/null 2>&1 || true
  fi
}

reload_and_start_user_service() {
  local restart_active="${1:-false}"
  if ! can_manage_user_service; then
    return 0
  fi

  systemctl --user disable "$unit_name" >/dev/null 2>&1 || true
  systemctl --user daemon-reload
  if [[ "$restart_active" == true ]]; then
    systemctl --user start "$unit_name"
  fi
}

refresh_desktop_caches() {
  [[ -z "$staging_root" ]] || return 0

  if command -v update-desktop-database >/dev/null; then
    run_root update-desktop-database -q /usr/local/share/applications 2>/dev/null || true
  fi
  if command -v gtk-update-icon-cache >/dev/null && [[ -f /usr/local/share/icons/hicolor/index.theme ]]; then
    run_root gtk-update-icon-cache -q -t -f /usr/local/share/icons/hicolor 2>/dev/null || true
  fi
}

preserved_data_message() {
  echo "User configuration, data, and diagnostic state were preserved:"
  echo "  ${XDG_CONFIG_HOME:-$HOME/.config}/albion-statistics-analysis"
  echo "  ${XDG_DATA_HOME:-$HOME/.local/share}/albion-statistics-analysis"
  echo "  ${XDG_STATE_HOME:-$HOME/.local/state}/albion-statistics-analysis"
}
