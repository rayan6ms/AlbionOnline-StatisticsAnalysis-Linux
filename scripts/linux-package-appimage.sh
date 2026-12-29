#!/usr/bin/env bash
set -euo pipefail

bundle_dir=""
output_dir=""
appimagetool_bin=""

usage() {
  echo "Usage: scripts/linux-package-appimage.sh --bundle <dir> --output <dir> [--appimagetool <path>]"
  echo
  echo "Builds a portable x86_64 AppImage from a built Linux bundle."
}

while (($# > 0)); do
  case "$1" in
    --bundle)
      (($# >= 2)) && [[ -n "$2" ]] || { echo "--bundle requires a directory." >&2; exit 2; }
      bundle_dir="$(realpath "$2")"
      shift 2
      ;;
    --output)
      (($# >= 2)) && [[ -n "$2" ]] || { echo "--output requires a directory." >&2; exit 2; }
      output_dir="$(realpath -m "$2")"
      shift 2
      ;;
    --appimagetool)
      (($# >= 2)) && [[ -n "$2" ]] || { echo "--appimagetool requires a path." >&2; exit 2; }
      appimagetool_bin="$(realpath "$2")"
      shift 2
      ;;
    --help|-h)
      usage
      exit 0
      ;;
    *)
      echo "Unknown argument: $1" >&2
      usage >&2
      exit 2
      ;;
  esac
done

[[ -n "$bundle_dir" && -d "$bundle_dir/payload/desktop" && -d "$bundle_dir/payload/capture" ]] \
  || { echo "Valid --bundle directory is required." >&2; exit 2; }
[[ -n "$output_dir" ]] || { echo "--output directory is required." >&2; exit 2; }

resolve_appimagetool() {
  if [[ -n "$appimagetool_bin" && -x "$appimagetool_bin" ]]; then
    printf '%s\n' "$appimagetool_bin"
    return 0
  fi

  if command -v appimagetool >/dev/null 2>&1; then
    command -v appimagetool
    return 0
  fi

  local cache_dir="${XDG_CACHE_HOME:-$HOME/.cache}/albion-statistics-analysis-packaging"
  local cached_tool="$cache_dir/appimagetool-x86_64.AppImage"
  if [[ -x "$cached_tool" ]]; then
    printf '%s\n' "$cached_tool"
    return 0
  fi

  mkdir -p "$cache_dir"
  local url="https://github.com/AppImage/appimagetool/releases/download/continuous/appimagetool-x86_64.AppImage"
  local tmp_tool="$cache_dir/appimagetool-x86_64.AppImage.tmp.$$"
  if command -v curl >/dev/null 2>&1; then
    curl -fsSL --retry 3 -o "$tmp_tool" "$url"
  elif command -v wget >/dev/null 2>&1; then
    wget -qO "$tmp_tool" "$url"
  else
    echo "Neither appimagetool nor curl/wget is available to build AppImage." >&2
    return 1
  fi
  chmod 0755 "$tmp_tool"
  mv -f -- "$tmp_tool" "$cached_tool"
  printf '%s\n' "$cached_tool"
}

tool_path="$(resolve_appimagetool)"
raw_version="$(tr -d '\r\n' < "$bundle_dir/VERSION")"

work_dir="$(mktemp -d "${TMPDIR:-/tmp}/albion-appimage-build.XXXXXX")"
trap 'rm -rf -- "$work_dir"' EXIT

appdir="$work_dir/AlbionOnline-StatisticsAnalysis.AppDir"
mkdir -p \
  "$appdir/usr/lib/albion-statistics-analysis/desktop" \
  "$appdir/usr/libexec/albion-statistics-analysis" \
  "$appdir/usr/lib/systemd/user" \
  "$appdir/usr/share/applications" \
  "$appdir/usr/share/icons/hicolor/128x128/apps" \
  "$appdir/usr/bin"

cp -a "$bundle_dir/payload/desktop/." "$appdir/usr/lib/albion-statistics-analysis/desktop/"
cp -a "$bundle_dir/payload/capture/." "$appdir/usr/libexec/albion-statistics-analysis/"
rm -f \
  "$appdir/usr/libexec/albion-statistics-analysis/libpcap.so" \
  "$appdir/usr/libexec/albion-statistics-analysis/runtimes/linux-x64/lib/net7.0/libpcap.so"

install -m 0644 "$bundle_dir/systemd/albion-statistics-analysis-capture.service" \
  "$appdir/usr/lib/systemd/user/albion-statistics-analysis-capture.service"
install -m 0644 "$bundle_dir/icons/albion-statistics-analysis.png" \
  "$appdir/albion-statistics-analysis.png"
install -m 0644 "$bundle_dir/icons/albion-statistics-analysis.png" \
  "$appdir/usr/share/icons/hicolor/128x128/apps/albion-statistics-analysis.png"
ln -sf albion-statistics-analysis.png "$appdir/.DirIcon"
install -m 0644 "$bundle_dir/VERSION" "$appdir/VERSION"
install -m 0644 "$bundle_dir/LICENSE" "$appdir/LICENSE"

sed 's|^Exec=.*|Exec=albion-statistics-analysis|' \
  "$bundle_dir/applications/albion-statistics-analysis.desktop" \
  > "$appdir/albion-statistics-analysis.desktop"
cp -f "$appdir/albion-statistics-analysis.desktop" \
  "$appdir/usr/share/applications/albion-statistics-analysis.desktop"

cat > "$appdir/usr/bin/install-capture-helper.sh" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail

mode="${1:-install}"
src_capture="${2:-}"
src_unit="${3:-}"

dest_capture="/usr/local/libexec/albion-statistics-analysis"
dest_unit="/usr/local/lib/systemd/user/albion-statistics-analysis-capture.service"

if [[ "$mode" == "uninstall" ]]; then
  rm -rf -- "$dest_capture"
  rm -f -- "$dest_unit"
  exit 0
fi

[[ -d "$src_capture" && -f "$src_unit" ]] || { echo "Missing capture helper payload." >&2; exit 1; }

helper_needs_libpcap=false
system_libpcap=""
if [[ -f "$src_capture/StatisticsAnalysisTool.LinuxProbe.dll" ]]; then
  helper_needs_libpcap=true
  system_libpcap="$(ldconfig -p 2>/dev/null | awk '$1 ~ /^libpcap\.so\.[0-9]/ && !found { found = $NF } END { if (found) print found }')"
  if [[ -z "$system_libpcap" ]]; then
    for candidate in /usr/lib64/libpcap.so.1 /lib64/libpcap.so.1 /usr/lib/x86_64-linux-gnu/libpcap.so.0.8; do
      if [[ -e "$candidate" ]]; then
        system_libpcap="$candidate"
        break
      fi
    done
  fi
  [[ -n "$system_libpcap" ]] || { echo "libpcap was not found on this system." >&2; exit 1; }
fi

tmp_dir="/usr/local/libexec/.albion-capture-install.$$"
trap 'rm -rf -- "$tmp_dir"' EXIT
rm -rf -- "$tmp_dir"
install -d -m 0755 "$tmp_dir"
cp -a "$src_capture/." "$tmp_dir/"
find "$tmp_dir" -type d -exec chmod 0755 {} +
find "$tmp_dir" -type f -exec chmod 0644 {} +
chmod 0755 "$tmp_dir/StatisticsAnalysisTool.LinuxProbe"
if [[ "$helper_needs_libpcap" == true ]]; then
  install -d -m 0755 "$tmp_dir/runtimes/linux-x64/lib/net7.0"
  ln -sf "$system_libpcap" "$tmp_dir/libpcap.so"
  ln -sf "$system_libpcap" "$tmp_dir/runtimes/linux-x64/lib/net7.0/libpcap.so"
fi
chown -R root:root "$tmp_dir"
setcap cap_net_raw,cap_net_admin=ep "$tmp_dir/StatisticsAnalysisTool.LinuxProbe"

rm -rf -- "$dest_capture"
mv -- "$tmp_dir" "$dest_capture"
trap - EXIT
install -d -m 0755 "$(dirname "$dest_unit")"
install -m 0644 "$src_unit" "$dest_unit"
EOF
chmod 0755 "$appdir/usr/bin/install-capture-helper.sh"

cat > "$appdir/AppRun" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DESKTOP_BIN="$HERE/usr/lib/albion-statistics-analysis/desktop/StatisticsAnalysisTool.LinuxDesktop"
HELPER_INSTALLER="$HERE/usr/bin/install-capture-helper.sh"
SRC_CAPTURE="$HERE/usr/libexec/albion-statistics-analysis"
SRC_UNIT="$HERE/usr/lib/systemd/user/albion-statistics-analysis-capture.service"
UNIT_NAME="albion-statistics-analysis-capture.service"

run_privileged() {
  if ((EUID == 0)); then
    "$@"
  elif command -v pkexec >/dev/null 2>&1 && [[ -n "${DISPLAY:-}${WAYLAND_DISPLAY:-}" ]]; then
    pkexec "$@"
  elif command -v sudo >/dev/null 2>&1; then
    sudo "$@"
  else
    return 1
  fi
}

# Stage payload outside the user FUSE mount ($HERE) because Linux FUSE denies
# even root (EACCES) access to another user's mount without allow_root.
run_staged_helper_installer() {
  local action="$1"
  local stage_dir
  stage_dir="$(mktemp -d "${TMPDIR:-/tmp}/albion-sat-appimage-helper.XXXXXX")"
  chmod 0755 "$stage_dir"
  local rc=0
  cp -a "$HELPER_INSTALLER" "$stage_dir/install-capture-helper.sh"
  chmod 0755 "$stage_dir/install-capture-helper.sh"
  if [[ "$action" == "install" ]]; then
    cp -a "$SRC_CAPTURE" "$stage_dir/capture"
    cp -a "$SRC_UNIT" "$stage_dir/$UNIT_NAME"
    chmod -R a+rX "$stage_dir"
    run_privileged "$stage_dir/install-capture-helper.sh" install "$stage_dir/capture" "$stage_dir/$UNIT_NAME" || rc=$?
  else
    run_privileged "$stage_dir/install-capture-helper.sh" uninstall || rc=$?
  fi
  rm -rf -- "$stage_dir"
  return "$rc"
}

has_ready_capture_helper() {
  local probe
  local bundled_probe="$SRC_CAPTURE/StatisticsAnalysisTool.LinuxProbe"
  local bundled_is_native=false
  if [[ ! -f "$SRC_CAPTURE/StatisticsAnalysisTool.LinuxProbe.dll" ]]; then
    bundled_is_native=true
  fi
  if [[ ! -f "/usr/lib/systemd/user/$UNIT_NAME" && ! -f "/usr/local/lib/systemd/user/$UNIT_NAME" ]]; then
    return 1
  fi
  for probe in \
    /usr/libexec/albion-statistics-analysis/StatisticsAnalysisTool.LinuxProbe \
    /usr/local/libexec/albion-statistics-analysis/StatisticsAnalysisTool.LinuxProbe; do
    if [[ -x "$probe" ]] && command -v getcap >/dev/null 2>&1; then
      if [[ "$bundled_is_native" == true && -f "$(dirname "$probe")/StatisticsAnalysisTool.LinuxProbe.dll" ]]; then
        continue
      fi
      # If managed in /usr/local/libexec (AppImage-installed), refresh when binary differs.
      if [[ "$probe" == "/usr/local/libexec/albion-statistics-analysis/StatisticsAnalysisTool.LinuxProbe" ]] \
        && [[ ! -L "/usr/local/libexec/albion-statistics-analysis" ]] \
        && command -v sha256sum >/dev/null 2>&1 \
        && [[ -f "$bundled_probe" ]]; then
        local installed_sha bundled_sha
        installed_sha="$(sha256sum "$probe" | awk '{print $1}')"
        bundled_sha="$(sha256sum "$bundled_probe" | awk '{print $1}')"
        if [[ "$installed_sha" != "$bundled_sha" ]]; then
          continue
        fi
      fi
      local caps
      caps="$(getcap "$probe" 2>/dev/null || true)"
      if [[ "$caps" == *"cap_net_raw"* && "$caps" == *"cap_net_admin"* ]]; then
        return 0
      fi
    fi
  done
  return 1
}

install_helper_with_service_refresh() {
  local was_active=false
  if systemctl --user is-active --quiet "$UNIT_NAME" 2>/dev/null; then
    was_active=true
    systemctl --user stop "$UNIT_NAME" >/dev/null 2>&1 || true
  fi
  if run_staged_helper_installer install; then
    systemctl --user daemon-reload >/dev/null 2>&1 || true
    if [[ "$was_active" == true ]]; then
      systemctl --user start "$UNIT_NAME" >/dev/null 2>&1 || true
    fi
    return 0
  fi
  if [[ "$was_active" == true ]]; then
    systemctl --user start "$UNIT_NAME" >/dev/null 2>&1 || true
  fi
  return 1
}

case "${1:-}" in
  --install-capture-service)
    install_helper_with_service_refresh
    echo "Installed AlbionOnline StatisticsAnalysisTool capture service."
    exit 0
    ;;
  --uninstall-capture-service)
    systemctl --user stop "$UNIT_NAME" >/dev/null 2>&1 || true
    run_staged_helper_installer uninstall
    systemctl --user daemon-reload >/dev/null 2>&1 || true
    echo "Removed AlbionOnline StatisticsAnalysisTool capture service."
    exit 0
    ;;
esac

if ! has_ready_capture_helper; then
  install_helper_with_service_refresh || true
fi

exec "$DESKTOP_BIN" "$@"
EOF
chmod 0755 "$appdir/AppRun"

mkdir -p "$output_dir"
appimage_path="$output_dir/AlbionOnline-StatisticsAnalysis-${raw_version}-x86_64.AppImage"
rm -f -- "$appimage_path"

ARCH=x86_64 APPIMAGE_EXTRACT_AND_RUN=1 "$tool_path" --no-appstream "$appdir" "$appimage_path" >/dev/null
chmod 0755 "$appimage_path"

echo "AppImage: $appimage_path"
