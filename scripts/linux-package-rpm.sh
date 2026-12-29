#!/usr/bin/env bash
set -euo pipefail

bundle_dir=""
output_dir=""

usage() {
  echo "Usage: scripts/linux-package-rpm.sh --bundle <dir> --output <dir>"
  echo
  echo "Builds an x86_64 Fedora/RHEL/openSUSE .rpm package from a built Linux bundle."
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

command -v rpmbuild >/dev/null || { echo "Required command missing: rpmbuild" >&2; exit 1; }

raw_version="$(tr -d '\r\n' < "$bundle_dir/VERSION")"
rpm_version="${raw_version#[vV]}"
rpm_release="1"
if [[ "$rpm_version" == *-* ]]; then
  base_part="${rpm_version%%-*}"
  pre_part="${rpm_version#*-}"
  pre_part_dot="${pre_part//-/.}"
  rpm_version="${base_part}"
  if [[ "$pre_part" =~ ^linux(\.[0-9]+)?$ ]]; then
    rpm_release="1.${pre_part_dot}"
  else
    rpm_release="0.${pre_part_dot}"
  fi
fi
rpm_version="${rpm_version//[^A-Za-z0-9.]/}"
rpm_release="${rpm_release//[^A-Za-z0-9._]/}"
[[ -n "$rpm_version" ]] || rpm_version="0.0.0"

work_dir="$(mktemp -d "${TMPDIR:-/tmp}/albion-rpm-build.XXXXXX")"
trap 'rm -rf -- "$work_dir"' EXIT

mkdir -p "$work_dir"/{BUILD,RPMS,SOURCES,SPECS,SRPMS}
cp -a "$bundle_dir" "$work_dir/SOURCES/bundle"

rpm_libpcap_requires=""
rpm_libpcap_install_dir=""
if [[ -f "$bundle_dir/payload/capture/StatisticsAnalysisTool.LinuxProbe.dll" ]]; then
  rpm_libpcap_requires=$'Requires:       libpcap\n'
  rpm_libpcap_install_dir=$'mkdir -p %{buildroot}/usr/libexec/albion-statistics-analysis/runtimes/linux-x64/lib/net7.0\n'
fi

spec_file="$work_dir/SPECS/albion-statistics-analysis.spec"
cat > "$spec_file" <<EOF
%global debug_package %{nil}
%global __brp_strip %{nil}
%global __brp_strip_comment_note %{nil}
%global __brp_strip_static_archive %{nil}
%global __brp_check_rpaths %{nil}

Name:           albion-statistics-analysis
Version:        ${rpm_version}
Release:        ${rpm_release}
Summary:        Statistics and session analysis tool for Albion Online (Linux)
License:        GPL-3.0-only
URL:            https://github.com/rayan6ms/AlbionOnline-StatisticsAnalysis-Linux
AutoReqProv:    no
${rpm_libpcap_requires}Requires:       libicu
Requires:       libcap
Requires:       systemd

%description
Unofficial Linux port of AlbionOnline-StatisticsAnalysis (originally made by
Triky313, licensed under GNU GPLv3). Provides live session statistics,
dashboard charts, loot/combat/economy/gathering/crafting analytics, and a
least-privilege systemd user packet capture helper.

%install
mkdir -p %{buildroot}/usr/lib/albion-statistics-analysis/desktop
mkdir -p %{buildroot}/usr/libexec/albion-statistics-analysis
${rpm_libpcap_install_dir}mkdir -p %{buildroot}/usr/bin
mkdir -p %{buildroot}/usr/lib/systemd/user
mkdir -p %{buildroot}/usr/share/applications
mkdir -p %{buildroot}/usr/share/icons/hicolor/128x128/apps
mkdir -p %{buildroot}/usr/share/pixmaps
mkdir -p %{buildroot}/usr/share/licenses/albion-statistics-analysis

cp -a "%{_sourcedir}/bundle/payload/desktop/." %{buildroot}/usr/lib/albion-statistics-analysis/desktop/
cp -a "%{_sourcedir}/bundle/payload/capture/." %{buildroot}/usr/libexec/albion-statistics-analysis/
rm -f %{buildroot}/usr/libexec/albion-statistics-analysis/libpcap.so
rm -f %{buildroot}/usr/libexec/albion-statistics-analysis/runtimes/linux-x64/lib/net7.0/libpcap.so

find %{buildroot}/usr/lib/albion-statistics-analysis %{buildroot}/usr/libexec/albion-statistics-analysis -type d -exec chmod 0755 {} +
find %{buildroot}/usr/lib/albion-statistics-analysis %{buildroot}/usr/libexec/albion-statistics-analysis -type f -exec chmod 0644 {} +
chmod 0755 %{buildroot}/usr/lib/albion-statistics-analysis/desktop/StatisticsAnalysisTool.LinuxDesktop
chmod 0755 %{buildroot}/usr/libexec/albion-statistics-analysis/StatisticsAnalysisTool.LinuxProbe

ln -s ../lib/albion-statistics-analysis/desktop/StatisticsAnalysisTool.LinuxDesktop %{buildroot}/usr/bin/albion-statistics-analysis

sed 's|/usr/local/libexec/albion-statistics-analysis/|/usr/libexec/albion-statistics-analysis/|g' \
  "%{_sourcedir}/bundle/systemd/albion-statistics-analysis-capture.service" \
  > %{buildroot}/usr/lib/systemd/user/albion-statistics-analysis-capture.service
chmod 0644 %{buildroot}/usr/lib/systemd/user/albion-statistics-analysis-capture.service

sed 's|^Exec=.*|Exec=/usr/bin/albion-statistics-analysis|' \
  "%{_sourcedir}/bundle/applications/albion-statistics-analysis.desktop" \
  > %{buildroot}/usr/share/applications/albion-statistics-analysis.desktop
chmod 0644 %{buildroot}/usr/share/applications/albion-statistics-analysis.desktop

install -m 0644 "%{_sourcedir}/bundle/icons/albion-statistics-analysis.png" %{buildroot}/usr/share/icons/hicolor/128x128/apps/albion-statistics-analysis.png
install -m 0644 "%{_sourcedir}/bundle/icons/albion-statistics-analysis.png" %{buildroot}/usr/share/pixmaps/albion-statistics-analysis.png
install -m 0644 "%{_sourcedir}/bundle/LICENSE" %{buildroot}/usr/share/licenses/albion-statistics-analysis/LICENSE

%post
PROBE_DIR="/usr/libexec/albion-statistics-analysis"
PROBE_BIN="\$PROBE_DIR/StatisticsAnalysisTool.LinuxProbe"

if command -v setcap >/dev/null 2>&1 && [ -x "\$PROBE_BIN" ]; then
  setcap cap_net_raw,cap_net_admin=ep "\$PROBE_BIN" \
    || echo "Warning: could not set capture capabilities on \$PROBE_BIN" >&2
fi

if command -v update-desktop-database >/dev/null 2>&1; then
  update-desktop-database /usr/share/applications >/dev/null 2>&1 || true
fi
if command -v gtk-update-icon-cache >/dev/null 2>&1; then
  gtk-update-icon-cache -f -t /usr/share/icons/hicolor >/dev/null 2>&1 || true
fi

%posttrans
PROBE_DIR="/usr/libexec/albion-statistics-analysis"
if [ -f "\$PROBE_DIR/StatisticsAnalysisTool.LinuxProbe.dll" ]; then
  SYSTEM_LIBPCAP="\$(ldconfig -p 2>/dev/null | awk '\$1 ~ /^libpcap\.so\.[0-9]/ && !found { found = \$NF } END { if (found) print found }')"
  if [ -z "\$SYSTEM_LIBPCAP" ]; then
    for candidate in /usr/lib64/libpcap.so.1 /lib64/libpcap.so.1 /usr/lib/x86_64-linux-gnu/libpcap.so.0.8; do
      if [ -e "\$candidate" ]; then
        SYSTEM_LIBPCAP="\$candidate"
        break
      fi
    done
  fi

  if [ -n "\$SYSTEM_LIBPCAP" ]; then
    mkdir -p "\$PROBE_DIR/runtimes/linux-x64/lib/net7.0"
    ln -sf "\$SYSTEM_LIBPCAP" "\$PROBE_DIR/libpcap.so"
    ln -sf "\$SYSTEM_LIBPCAP" "\$PROBE_DIR/runtimes/linux-x64/lib/net7.0/libpcap.so"
  fi
else
  rm -f "\$PROBE_DIR/libpcap.so" "\$PROBE_DIR/runtimes/linux-x64/lib/net7.0/libpcap.so"
  rmdir -p "\$PROBE_DIR/runtimes/linux-x64/lib/net7.0" 2>/dev/null || true
fi

%preun
if [ "\$1" -eq 0 ]; then
  rm -f /usr/libexec/albion-statistics-analysis/libpcap.so
  rm -f /usr/libexec/albion-statistics-analysis/runtimes/linux-x64/lib/net7.0/libpcap.so
fi

%files
%license /usr/share/licenses/albion-statistics-analysis/LICENSE
/usr/bin/albion-statistics-analysis
/usr/lib/albion-statistics-analysis
/usr/libexec/albion-statistics-analysis
/usr/lib/systemd/user/albion-statistics-analysis-capture.service
/usr/share/applications/albion-statistics-analysis.desktop
/usr/share/icons/hicolor/128x128/apps/albion-statistics-analysis.png
/usr/share/pixmaps/albion-statistics-analysis.png

%changelog
* $(LC_ALL=C date '+%a %b %d %Y') rayan6ms <https://github.com/rayan6ms/AlbionOnline-StatisticsAnalysis-Linux> - ${rpm_version}-${rpm_release}
- Unofficial Linux package build for AlbionOnline-StatisticsAnalysis
EOF

rpmbuild --quiet --define "_topdir $work_dir" --target x86_64 -bb "$spec_file"

built_rpm="$(find "$work_dir/RPMS/x86_64" -maxdepth 1 -name '*.rpm' -print -quit)"
[[ -n "$built_rpm" && -f "$built_rpm" ]] || { echo "RPM build did not produce an .rpm file." >&2; exit 1; }

mkdir -p "$output_dir"
final_rpm="$output_dir/$(basename "$built_rpm")"
mv -f -- "$built_rpm" "$final_rpm"

echo "RPM package: $final_rpm"
