#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
archive_path="${1:-}"

if [[ -z "$archive_path" ]]; then
  archive_path="$(find "$repo_root/artifacts/linux-package" -maxdepth 1 -name 'albion-statistics-analysis-*-linux-x64.tar.gz' -type f 2>/dev/null | sort | tail -n 1 || true)"
fi

if [[ -z "$archive_path" || ! -f "$archive_path" ]]; then
  echo "Usage: $0 <path-to-albion-statistics-analysis-*-linux-x64.tar.gz>" >&2
  exit 2
fi

archive_path="$(realpath "$archive_path")"
archive_dir="$(dirname "$archive_path")"
archive_name="$(basename "$archive_path")"
sha_path="${archive_path}.sha256"
[[ -f "$sha_path" ]] || { echo "Missing SHA-256 sidecar: $sha_path" >&2; exit 2; }

command -v podman >/dev/null || { echo "podman is required." >&2; exit 3; }

run_distro_test() {
  local distro_label="$1"
  local image="$2"
  local install_deps_cmd="$3"

  echo "==> [$distro_label] Testing $archive_name in $image"
  podman run --rm \
    --cap-add=NET_RAW \
    --cap-add=NET_ADMIN \
    -v "$archive_dir:/pkg:ro,z" \
    "$image" \
    bash -euo pipefail -c "
      $install_deps_cmd
      work_dir=\$(mktemp -d /tmp/sat-distro-test.XXXXXX)
      cd \"\$work_dir\"
      cp /pkg/$archive_name /pkg/${archive_name}.sha256 .
      sha256sum --check --strict ${archive_name}.sha256
      tar -xzf $archive_name
      bundle_dir=\$(find . -maxdepth 1 -mindepth 1 -type d -name 'albion-statistics-analysis-*' | head -n 1)
      bundle_dir=\$(realpath \"\$bundle_dir\")
      base_version=\$(tr -d '\r\n' < \"\$bundle_dir/VERSION\")

      # Prepare a second version for upgrade/rollback verification
      upgrade_dir=\"\$work_dir/upgrade-bundle\"
      cp -a \"\$bundle_dir\" \"\$upgrade_dir\"
      upgrade_version=\"\${base_version}.u2\"
      printf '%s\n' \"\$upgrade_version\" > \"\$upgrade_dir/VERSION\"
      (cd \"\$upgrade_dir\" && find . -type f ! -name SHA256SUMS -printf '%P\n' | LC_ALL=C sort | xargs sha256sum > SHA256SUMS)

      echo '  [1/5] Clean install (--no-start)'
      \"\$bundle_dir/install.sh\" --no-start

      helper_bin=/usr/local/libexec/albion-statistics-analysis/StatisticsAnalysisTool.LinuxProbe
      desktop_bin=/usr/local/lib/albion-statistics-analysis/current/desktop/StatisticsAnalysisTool.LinuxDesktop
      [[ -x \"\$helper_bin\" ]]
      [[ -x \"\$desktop_bin\" ]]

      echo '  [2/5] Verify capabilities, libpcap symlink & dynamic linker'
      helper_caps=\$(getcap \"\$helper_bin\")
      desktop_caps=\$(getcap \"\$desktop_bin\")
      echo \"    helper caps: \$helper_caps\"
      [[ \"\$helper_caps\" == *cap_net_admin* && \"\$helper_caps\" == *cap_net_raw* ]]
      [[ -z \"\$desktop_caps\" ]]
      ! grep -q 'not found' < <(ldd \"\$helper_bin\")
      ! grep -q 'not found' < <(ldd \"\$desktop_bin\")

      echo '  [3/5] Execute installed self-contained helper --list-devices (zero .NET SDK)'
      \"\$helper_bin\" --list-devices | head -n 8

      echo '  [4/5] Upgrade -> Rollback'
      \"\$upgrade_dir/install.sh\" --no-start
      [[ \$(< /usr/local/lib/albion-statistics-analysis/current/VERSION) == \"\$upgrade_version\" ]]
      [[ \$(< /usr/local/lib/albion-statistics-analysis/previous/VERSION) == \"\$base_version\" ]]
      /usr/local/bin/albion-statistics-analysis-rollback --no-start
      [[ \$(< /usr/local/lib/albion-statistics-analysis/current/VERSION) == \"\$base_version\" ]]
      [[ \$(< /usr/local/lib/albion-statistics-analysis/previous/VERSION) == \"\$upgrade_version\" ]]

      echo '  [5/5] Uninstall & verify clean /usr/local'
      /usr/local/bin/albion-statistics-analysis-uninstall --no-start
      [[ ! -e /usr/local/lib/albion-statistics-analysis ]]
      [[ ! -e /usr/local/libexec/albion-statistics-analysis ]]
      [[ ! -e /usr/local/bin/albion-statistics-analysis ]]
      [[ ! -e /usr/local/lib/systemd/user/albion-statistics-analysis-capture.service ]]
      echo '  [$distro_label] PASSED'
    "
}

run_distro_test "Ubuntu 24.04 LTS" "docker.io/library/ubuntu:24.04" \
  "export DEBIAN_FRONTEND=noninteractive && apt-get update -qq && apt-get install -y -qq --no-install-recommends libpcap0.8t64 libicu74 libcap2-bin ca-certificates >/dev/null"

run_distro_test "Debian 12 Bookworm" "docker.io/library/debian:12-slim" \
  "export DEBIAN_FRONTEND=noninteractive && apt-get update -qq && apt-get install -y -qq --no-install-recommends libpcap0.8 libicu72 libcap2-bin ca-certificates >/dev/null"

run_distro_test "Fedora 44" "registry.fedoraproject.org/fedora:44" \
  "dnf -q -y install libpcap libicu libcap findutils >/dev/null"

echo "==> All 3 clean-distro container package lifecycles passed."
