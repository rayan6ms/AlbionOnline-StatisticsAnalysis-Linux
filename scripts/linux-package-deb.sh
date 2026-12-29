#!/usr/bin/env bash
set -euo pipefail

bundle_dir=""
output_dir=""

usage() {
  echo "Usage: scripts/linux-package-deb.sh --bundle <dir> --output <dir>"
  echo
  echo "Builds an amd64 Debian/Ubuntu .deb package from a built Linux bundle."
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

for cmd in ar tar xz gzip md5sum du sed find install; do
  command -v "$cmd" >/dev/null || { echo "Required command missing: $cmd" >&2; exit 1; }
done

raw_version="$(tr -d '\r\n' < "$bundle_dir/VERSION")"
# Normalize to Debian policy version: strip leading 'v'/'V'; use '+' for stable '-linux.*'
# fork suffixes so prereleases ('~rc', '~alpha', '~beta') always sort strictly lower.
deb_version="${raw_version#[vV]}"
if [[ "$deb_version" == *-* ]]; then
  upstream_base="${deb_version%%-*}"
  suffix_part="${deb_version#*-}"
  if [[ "$suffix_part" =~ ^linux\.([0-9]+)-(.+)$ ]]; then
    pre_part="${BASH_REMATCH[2]//-/.}"
    deb_version="${upstream_base}+linux.${BASH_REMATCH[1]}~${pre_part}"
  elif [[ "$suffix_part" =~ ^linux(\.[0-9]+)?$ ]]; then
    deb_version="${upstream_base}+${suffix_part}"
  else
    prerelease_part="${suffix_part//-/.}"
    deb_version="${upstream_base}~${prerelease_part}"
  fi
fi
deb_version="${deb_version//[^A-Za-z0-9.+~]/.}"
[[ "$deb_version" =~ ^[0-9] ]] || deb_version="0.0.0~${deb_version}"

work_dir="$(mktemp -d "${TMPDIR:-/tmp}/albion-deb-build.XXXXXX")"
trap 'rm -rf -- "$work_dir"' EXIT

helper_needs_libpcap=false
deb_libpcap_depends=""
if [[ -f "$bundle_dir/payload/capture/StatisticsAnalysisTool.LinuxProbe.dll" ]]; then
  helper_needs_libpcap=true
  deb_libpcap_depends="libpcap0.8t64 | libpcap0.8, "
fi

data_root="$work_dir/data"
ctrl_root="$work_dir/control"
mkdir -p \
  "$data_root/usr/lib/albion-statistics-analysis/desktop" \
  "$data_root/usr/libexec/albion-statistics-analysis" \
  "$data_root/usr/bin" \
  "$data_root/usr/lib/systemd/user" \
  "$data_root/usr/share/applications" \
  "$data_root/usr/share/icons/hicolor/128x128/apps" \
  "$data_root/usr/share/pixmaps" \
  "$data_root/usr/share/doc/albion-statistics-analysis" \
  "$ctrl_root"
if [[ "$helper_needs_libpcap" == true ]]; then
  mkdir -p "$data_root/usr/libexec/albion-statistics-analysis/runtimes/linux-x64/lib/net7.0"
fi

cp -a "$bundle_dir/payload/desktop/." "$data_root/usr/lib/albion-statistics-analysis/desktop/"
cp -a "$bundle_dir/payload/capture/." "$data_root/usr/libexec/albion-statistics-analysis/"
rm -f \
  "$data_root/usr/libexec/albion-statistics-analysis/libpcap.so" \
  "$data_root/usr/libexec/albion-statistics-analysis/runtimes/linux-x64/lib/net7.0/libpcap.so"

find "$data_root/usr/lib/albion-statistics-analysis" "$data_root/usr/libexec/albion-statistics-analysis" -type d -exec chmod 0755 {} +
find "$data_root/usr/lib/albion-statistics-analysis" "$data_root/usr/libexec/albion-statistics-analysis" -type f -exec chmod 0644 {} +
chmod 0755 \
  "$data_root/usr/lib/albion-statistics-analysis/desktop/StatisticsAnalysisTool.LinuxDesktop" \
  "$data_root/usr/libexec/albion-statistics-analysis/StatisticsAnalysisTool.LinuxProbe"

ln -s ../lib/albion-statistics-analysis/desktop/StatisticsAnalysisTool.LinuxDesktop \
  "$data_root/usr/bin/albion-statistics-analysis"

sed 's|/usr/local/libexec/albion-statistics-analysis/|/usr/libexec/albion-statistics-analysis/|g' \
  "$bundle_dir/systemd/albion-statistics-analysis-capture.service" \
  > "$data_root/usr/lib/systemd/user/albion-statistics-analysis-capture.service"
chmod 0644 "$data_root/usr/lib/systemd/user/albion-statistics-analysis-capture.service"

sed 's|^Exec=.*|Exec=/usr/bin/albion-statistics-analysis|' \
  "$bundle_dir/applications/albion-statistics-analysis.desktop" \
  > "$data_root/usr/share/applications/albion-statistics-analysis.desktop"
chmod 0644 "$data_root/usr/share/applications/albion-statistics-analysis.desktop"

install -m 0644 "$bundle_dir/icons/albion-statistics-analysis.png" \
  "$data_root/usr/share/icons/hicolor/128x128/apps/albion-statistics-analysis.png"
install -m 0644 "$bundle_dir/icons/albion-statistics-analysis.png" \
  "$data_root/usr/share/pixmaps/albion-statistics-analysis.png"
install -m 0644 "$bundle_dir/LICENSE" \
  "$data_root/usr/share/doc/albion-statistics-analysis/copyright"

installed_size="$(du -sk "$data_root" | awk '{print $1}')"

cat > "$ctrl_root/control" <<EOF
Package: albion-statistics-analysis
Version: ${deb_version}
Section: games
Priority: optional
Architecture: amd64
Installed-Size: ${installed_size}
Depends: ${deb_libpcap_depends}libicu78 | libicu77 | libicu76 | libicu75 | libicu74 | libicu73 | libicu72 | libicu71 | libicu70, libcap2-bin, systemd
Maintainer: rayan6ms <https://github.com/rayan6ms/AlbionOnline-StatisticsAnalysis-Linux>
Homepage: https://github.com/rayan6ms/AlbionOnline-StatisticsAnalysis-Linux
Description: Statistics and session analysis tool for Albion Online (Linux)
 Unofficial Linux port of AlbionOnline-StatisticsAnalysis (originally made by
 Triky313, licensed under GNU GPLv3). Provides live session statistics,
 dashboard charts, loot/combat/economy/gathering/crafting analytics, and a
 least-privilege systemd user packet capture helper.
EOF

cat > "$ctrl_root/postinst" <<'EOF'
#!/bin/sh
set -e

PROBE_DIR="/usr/libexec/albion-statistics-analysis"
PROBE_BIN="$PROBE_DIR/StatisticsAnalysisTool.LinuxProbe"

if [ "$1" = "configure" ]; then
  if [ -f "$PROBE_DIR/StatisticsAnalysisTool.LinuxProbe.dll" ]; then
    SYSTEM_LIBPCAP="$(ldconfig -p 2>/dev/null | awk '$1 ~ /^libpcap\.so\.[0-9]/ && !found { found = $NF } END { if (found) print found }')"
    if [ -z "$SYSTEM_LIBPCAP" ]; then
      for candidate in /usr/lib/x86_64-linux-gnu/libpcap.so.0.8 /lib/x86_64-linux-gnu/libpcap.so.0.8 /usr/lib64/libpcap.so.1; do
        if [ -e "$candidate" ]; then
          SYSTEM_LIBPCAP="$candidate"
          break
        fi
      done
    fi

    if [ -n "$SYSTEM_LIBPCAP" ]; then
      mkdir -p "$PROBE_DIR/runtimes/linux-x64/lib/net7.0"
      ln -sf "$SYSTEM_LIBPCAP" "$PROBE_DIR/libpcap.so"
      ln -sf "$SYSTEM_LIBPCAP" "$PROBE_DIR/runtimes/linux-x64/lib/net7.0/libpcap.so"
    fi
  else
    rm -f "$PROBE_DIR/libpcap.so" "$PROBE_DIR/runtimes/linux-x64/lib/net7.0/libpcap.so"
    rmdir -p "$PROBE_DIR/runtimes/linux-x64/lib/net7.0" 2>/dev/null || true
  fi

  if command -v setcap >/dev/null 2>&1 && [ -x "$PROBE_BIN" ]; then
    setcap cap_net_raw,cap_net_admin=ep "$PROBE_BIN" \
      || echo "Warning: could not set capture capabilities on $PROBE_BIN" >&2
  fi

  if command -v update-desktop-database >/dev/null 2>&1; then
    update-desktop-database /usr/share/applications >/dev/null 2>&1 || true
  fi
  if command -v gtk-update-icon-cache >/dev/null 2>&1; then
    gtk-update-icon-cache -f -t /usr/share/icons/hicolor >/dev/null 2>&1 || true
  fi
fi

exit 0
EOF
chmod 0755 "$ctrl_root/postinst"

cat > "$ctrl_root/prerm" <<'EOF'
#!/bin/sh
set -e

PROBE_DIR="/usr/libexec/albion-statistics-analysis"
if [ "$1" = "remove" ] || [ "$1" = "purge" ]; then
  rm -f "$PROBE_DIR/libpcap.so" "$PROBE_DIR/runtimes/linux-x64/lib/net7.0/libpcap.so"
fi

exit 0
EOF
chmod 0755 "$ctrl_root/prerm"

(
  cd "$data_root"
  find . -type f -print0 | sort -z | xargs -0 md5sum | sed 's|  \./|  |' > "$ctrl_root/md5sums"
)
chmod 0644 "$ctrl_root/control" "$ctrl_root/md5sums"

printf '2.0\n' > "$work_dir/debian-binary"
tar --owner=0 --group=0 -czf "$work_dir/control.tar.gz" -C "$ctrl_root" ./control ./postinst ./prerm ./md5sums
tar --owner=0 --group=0 -cJf "$work_dir/data.tar.xz" -C "$data_root" ./usr

mkdir -p "$output_dir"
deb_path="$output_dir/albion-statistics-analysis_${deb_version}_amd64.deb"
rm -f -- "$deb_path"
ar rcs "$deb_path" "$work_dir/debian-binary" "$work_dir/control.tar.gz" "$work_dir/data.tar.xz"

echo "Debian package: $deb_path"
