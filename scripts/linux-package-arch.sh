#!/usr/bin/env bash
set -euo pipefail

archive_path=""
output_dir=""
version_id=""

usage() {
  echo "Usage: scripts/linux-package-arch.sh --archive <tar.gz> --version <id> --output <dir>"
  echo
  echo "Generates an Arch Linux PKGBUILD and .install script for the built Linux tarball."
}

while (($# > 0)); do
  case "$1" in
    --archive)
      (($# >= 2)) && [[ -n "$2" ]] || { echo "--archive requires a file path." >&2; exit 2; }
      archive_path="$(realpath "$2")"
      shift 2
      ;;
    --version)
      (($# >= 2)) && [[ -n "$2" ]] || { echo "--version requires a value." >&2; exit 2; }
      version_id="$2"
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

[[ -f "$archive_path" ]] || { echo "Valid --archive file is required." >&2; exit 2; }
[[ -n "$version_id" && -n "$output_dir" ]] || { echo "--version and --output are required." >&2; exit 2; }

pkgver="${version_id#v}"
pkgver="${pkgver//-/.}"
archive_name="$(basename "$archive_path")"
bundle_dir_name="${archive_name%.tar.gz}"
archive_sha256="$(sha256sum "$archive_path" | awk '{print $1}')"

arch_out="$output_dir/arch"
mkdir -p "$arch_out"

arch_depends="('icu' 'libcap' 'systemd')"
arch_libpcap_dir_line=""
if grep -q '/payload/capture/StatisticsAnalysisTool\.LinuxProbe\.dll$' < <(tar -tzf "$archive_path"); then
  arch_depends="('libpcap' 'icu' 'libcap' 'systemd')"
  arch_libpcap_dir_line=$'  install -d -m 0755 "${pkgdir}/usr/libexec/albion-statistics-analysis/runtimes/linux-x64/lib/net7.0"\n'
fi

cat > "$arch_out/albion-statistics-analysis.install" <<'EOF'
post_install() {
  local probe_dir="/usr/libexec/albion-statistics-analysis"
  local probe_bin="${probe_dir}/StatisticsAnalysisTool.LinuxProbe"
  local system_libpcap=""

  if [[ -f "${probe_dir}/StatisticsAnalysisTool.LinuxProbe.dll" ]]; then
    system_libpcap="$(ldconfig -p 2>/dev/null | awk '$1 ~ /^libpcap\.so\.[0-9]/ && !found { found = $NF } END { if (found) print found }')"
    if [[ -n "${system_libpcap}" ]]; then
      mkdir -p "${probe_dir}/runtimes/linux-x64/lib/net7.0"
      ln -sf "${system_libpcap}" "${probe_dir}/libpcap.so"
      ln -sf "${system_libpcap}" "${probe_dir}/runtimes/linux-x64/lib/net7.0/libpcap.so"
    fi
  else
    rm -f "${probe_dir}/libpcap.so" "${probe_dir}/runtimes/linux-x64/lib/net7.0/libpcap.so"
    rmdir -p "${probe_dir}/runtimes/linux-x64/lib/net7.0" 2>/dev/null || true
  fi

  if command -v setcap >/dev/null 2>&1 && [[ -x "${probe_bin}" ]]; then
    setcap cap_net_raw,cap_net_admin=ep "${probe_bin}" || true
  fi
}

post_upgrade() {
  post_install
}

pre_remove() {
  rm -f /usr/libexec/albion-statistics-analysis/libpcap.so
  rm -f /usr/libexec/albion-statistics-analysis/runtimes/linux-x64/lib/net7.0/libpcap.so
}
EOF

cat > "$arch_out/PKGBUILD" <<EOF
# Maintainer: rayan6ms <https://github.com/rayan6ms/AlbionOnline-StatisticsAnalysis-Linux>
pkgname=albion-statistics-analysis-bin
pkgver=${pkgver}
pkgrel=1
pkgdesc="Statistics and session analysis tool for Albion Online (unofficial Linux port of Triky313's tool)"
arch=('x86_64')
url="https://github.com/rayan6ms/AlbionOnline-StatisticsAnalysis-Linux"
license=('GPL-3.0-only')
depends=${arch_depends}
provides=('albion-statistics-analysis')
conflicts=('albion-statistics-analysis')
options=('!strip' '!debug')
install=albion-statistics-analysis.install
source=("${archive_name}::https://github.com/rayan6ms/AlbionOnline-StatisticsAnalysis-Linux/releases/download/${version_id}/${archive_name}")
sha256sums=('${archive_sha256}')

package() {
  local src="\${srcdir}/${bundle_dir_name}"

  install -d -m 0755 \
    "\${pkgdir}/usr/lib/albion-statistics-analysis/desktop" \
    "\${pkgdir}/usr/libexec/albion-statistics-analysis" \
    "\${pkgdir}/usr/bin" \
    "\${pkgdir}/usr/lib/systemd/user" \
    "\${pkgdir}/usr/share/applications" \
    "\${pkgdir}/usr/share/icons/hicolor/128x128/apps" \
    "\${pkgdir}/usr/share/pixmaps" \
    "\${pkgdir}/usr/share/licenses/\${pkgname}"
${arch_libpcap_dir_line}

  cp -a "\${src}/payload/desktop/." "\${pkgdir}/usr/lib/albion-statistics-analysis/desktop/"
  cp -a "\${src}/payload/capture/." "\${pkgdir}/usr/libexec/albion-statistics-analysis/"
  rm -f "\${pkgdir}/usr/libexec/albion-statistics-analysis/libpcap.so" \
        "\${pkgdir}/usr/libexec/albion-statistics-analysis/runtimes/linux-x64/lib/net7.0/libpcap.so"

  chmod 0755 \
    "\${pkgdir}/usr/lib/albion-statistics-analysis/desktop/StatisticsAnalysisTool.LinuxDesktop" \
    "\${pkgdir}/usr/libexec/albion-statistics-analysis/StatisticsAnalysisTool.LinuxProbe"

  ln -s ../lib/albion-statistics-analysis/desktop/StatisticsAnalysisTool.LinuxDesktop \
    "\${pkgdir}/usr/bin/albion-statistics-analysis"

  sed 's|/usr/local/libexec/albion-statistics-analysis/|/usr/libexec/albion-statistics-analysis/|g' \
    "\${src}/systemd/albion-statistics-analysis-capture.service" \
    > "\${pkgdir}/usr/lib/systemd/user/albion-statistics-analysis-capture.service"
  chmod 0644 "\${pkgdir}/usr/lib/systemd/user/albion-statistics-analysis-capture.service"

  sed 's|^Exec=.*|Exec=/usr/bin/albion-statistics-analysis|' \
    "\${src}/applications/albion-statistics-analysis.desktop" \
    > "\${pkgdir}/usr/share/applications/albion-statistics-analysis.desktop"
  chmod 0644 "\${pkgdir}/usr/share/applications/albion-statistics-analysis.desktop"

  install -m 0644 "\${src}/icons/albion-statistics-analysis.png" \
    "\${pkgdir}/usr/share/icons/hicolor/128x128/apps/albion-statistics-analysis.png"
  install -m 0644 "\${src}/icons/albion-statistics-analysis.png" \
    "\${pkgdir}/usr/share/pixmaps/albion-statistics-analysis.png"
  install -m 0644 "\${src}/LICENSE" "\${pkgdir}/usr/share/licenses/\${pkgname}/LICENSE"
}
EOF

echo "Arch PKGBUILD: $arch_out/PKGBUILD"
