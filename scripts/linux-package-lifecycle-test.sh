#!/usr/bin/env bash
set -euo pipefail

bundle_source="${1:-}"
if [[ -z "$bundle_source" || ! -d "$bundle_source" ]]; then
  echo "Usage: scripts/linux-package-lifecycle-test.sh <bundle-directory>" >&2
  exit 2
fi

bundle_source="$(realpath "$bundle_source")"
work_root="$(mktemp -d "${TMPDIR:-/tmp}/albion-package-lifecycle.XXXXXX")"
cleanup() {
  rm -rf -- "$work_root"
}
trap cleanup EXIT

make_variant() {
  local source="$1"
  local destination="$2"
  local version="$3"
  cp -a "$source" "$destination"
  printf '%s\n' "$version" > "$destination/VERSION"
  printf '%s\n' "$version" > "$destination/payload/desktop/LIFECYCLE_MARKER"
  (
    cd "$destination"
    checksum_file="$work_root/SHA256SUMS-$version"
    find . -type f ! -name SHA256SUMS -print0 \
      | sort -z \
      | xargs -0 sha256sum > "$checksum_file"
    mv -- "$checksum_file" SHA256SUMS
  )
}

version_base="$(tr -d '\r\n' < "$bundle_source/VERSION")"
version_one="$version_base.lifecycle1"
version_two="$version_base.lifecycle2"
bundle_one="$work_root/bundle-one"
bundle_two="$work_root/bundle-two"
tampered_bundle="$work_root/bundle-tampered"
staging_root="$work_root/root"
tampered_root="$work_root/tampered-root"

make_variant "$bundle_source" "$bundle_one" "$version_one"
make_variant "$bundle_source" "$bundle_two" "$version_two"
cp -a "$bundle_one" "$tampered_bundle"
printf 'tampered\n' >> "$tampered_bundle/README.md"

if "$tampered_bundle/install.sh" \
  --staging-root "$tampered_root" \
  --no-start >/dev/null 2>&1; then
  echo "Tampered package was unexpectedly accepted." >&2
  exit 1
fi
[[ ! -e "$tampered_root/usr/local/lib/albion-statistics-analysis" ]]

mkdir -p \
  "$staging_root/home/test/.config/albion-statistics-analysis" \
  "$staging_root/home/test/.local/state/albion-statistics-analysis"
printf 'preserve-config\n' \
  > "$staging_root/home/test/.config/albion-statistics-analysis/settings.json"
printf 'preserve-state\n' \
  > "$staging_root/home/test/.local/state/albion-statistics-analysis/latest-snapshot.json"

"$bundle_one/install.sh" --staging-root "$staging_root" --no-start

package_root="$staging_root/usr/local/lib/albion-statistics-analysis"
[[ "$(readlink "$package_root/current")" == "releases/$version_one" ]]
[[ ! -e "$package_root/previous" ]]
[[ -x "$package_root/current/desktop/StatisticsAnalysisTool.LinuxDesktop" ]]
[[ -x "$package_root/current/capture/StatisticsAnalysisTool.LinuxProbe" ]]
[[ -L "$staging_root/usr/local/bin/albion-statistics-analysis" ]]
[[ -L "$staging_root/usr/local/bin/albion-statistics-analysis-rollback" ]]
[[ -L "$staging_root/usr/local/bin/albion-statistics-analysis-uninstall" ]]
[[ -L "$staging_root/usr/local/libexec/albion-statistics-analysis" ]]
[[ -f "$staging_root/usr/local/share/applications/albion-statistics-analysis.desktop" ]]
[[ -f "$staging_root/usr/local/share/icons/hicolor/128x128/apps/albion-statistics-analysis.png" ]]
[[ -f "$staging_root/usr/local/share/pixmaps/albion-statistics-analysis.png" ]]

"$bundle_two/install.sh" --staging-root "$staging_root" --no-start
[[ "$(readlink "$package_root/current")" == "releases/$version_two" ]]
[[ "$(readlink "$package_root/previous")" == "releases/$version_one" ]]
[[ "$(cat "$package_root/current/desktop/LIFECYCLE_MARKER")" == "$version_two" ]]

"$staging_root/usr/local/bin/albion-statistics-analysis-rollback" \
  --staging-root "$staging_root" \
  --no-start
[[ "$(readlink "$package_root/current")" == "releases/$version_one" ]]
[[ "$(readlink "$package_root/previous")" == "releases/$version_two" ]]
[[ "$(cat "$package_root/current/desktop/LIFECYCLE_MARKER")" == "$version_one" ]]

"$staging_root/usr/local/bin/albion-statistics-analysis-uninstall" \
  --staging-root "$staging_root" \
  --no-start
[[ ! -e "$package_root" ]]
[[ ! -e "$staging_root/usr/local/bin/albion-statistics-analysis" ]]
[[ ! -e "$staging_root/usr/local/bin/albion-statistics-analysis-rollback" ]]
[[ ! -e "$staging_root/usr/local/bin/albion-statistics-analysis-uninstall" ]]
[[ ! -e "$staging_root/usr/local/libexec/albion-statistics-analysis" ]]
[[ "$(cat "$staging_root/home/test/.config/albion-statistics-analysis/settings.json")" == "preserve-config" ]]
[[ "$(cat "$staging_root/home/test/.local/state/albion-statistics-analysis/latest-snapshot.json")" == "preserve-state" ]]

echo "Package lifecycle passed: install -> upgrade -> rollback -> uninstall."
