#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
output_dir="$repo_root/artifacts/linux-releases"
version_id=""
build_deb=true
build_rpm=true
build_appimage=true
build_arch=true

usage() {
  echo "Usage: scripts/linux-package-formats.sh [options]"
  echo
  echo "Builds all Linux distribution formats (.tar.gz, .deb, .rpm, .AppImage, Arch PKGBUILD)"
  echo "from a single self-contained publish pass."
  echo
  echo "Options:"
  echo "  --output <path>       Output directory (default: artifacts/linux-releases)."
  echo "  --version <id>        Release identifier (default: git describe)."
  echo "  --no-deb              Skip .deb generation."
  echo "  --no-rpm              Skip .rpm generation."
  echo "  --no-appimage         Skip .AppImage generation."
  echo "  --no-arch             Skip Arch PKGBUILD generation."
}

while (($# > 0)); do
  case "$1" in
    --output)
      (($# >= 2)) && [[ -n "$2" ]] || { echo "--output requires a path." >&2; exit 2; }
      output_dir="$(realpath -m "$2")"
      shift 2
      ;;
    --version)
      (($# >= 2)) && [[ -n "$2" ]] || { echo "--version requires a value." >&2; exit 2; }
      version_id="$2"
      shift 2
      ;;
    --no-deb) build_deb=false; shift ;;
    --no-rpm) build_rpm=false; shift ;;
    --no-appimage) build_appimage=false; shift ;;
    --no-arch) build_arch=false; shift ;;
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

if [[ -z "$version_id" ]]; then
  version_id="$(git -C "$repo_root" describe --tags --always --dirty)"
fi

mkdir -p "$output_dir"
bundle_dir="$output_dir/albion-statistics-analysis-${version_id}-linux-x64"
archive_path="${bundle_dir}.tar.gz"

"$repo_root/scripts/linux-package-build.sh" --version "$version_id" --output "$output_dir"

if [[ "$build_deb" == true ]]; then
  "$repo_root/scripts/linux-package-deb.sh" --bundle "$bundle_dir" --output "$output_dir"
fi

if [[ "$build_rpm" == true ]]; then
  "$repo_root/scripts/linux-package-rpm.sh" --bundle "$bundle_dir" --output "$output_dir"
fi

if [[ "$build_appimage" == true ]]; then
  "$repo_root/scripts/linux-package-appimage.sh" --bundle "$bundle_dir" --output "$output_dir"
fi

if [[ "$build_arch" == true ]]; then
  "$repo_root/scripts/linux-package-arch.sh" --archive "$archive_path" --version "$version_id" --output "$output_dir"
fi

(
  cd "$output_dir"
  rm -f SHA256SUMS
  find . -maxdepth 1 -type f \( -name '*.tar.gz' -o -name '*.deb' -o -name '*.rpm' -o -name '*.AppImage' \) -printf '%f\n' \
    | sort \
    | xargs -r sha256sum > SHA256SUMS
)

echo
echo "Built Linux release artifacts in $output_dir:"
cat "$output_dir/SHA256SUMS"
