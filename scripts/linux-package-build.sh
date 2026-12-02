#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
output_root="$repo_root/artifacts/linux-package"
release_id=""
runtime_id=""
create_archive=true

usage() {
  echo "Usage: scripts/linux-package-build.sh [options]"
  echo
  echo "Builds a self-contained Linux desktop/capture-helper bundle."
  echo
  echo "Options:"
  echo "  --output <path>       Output directory (default: artifacts/linux-package)."
  echo "  --version <id>        Package release identifier (default: git describe)."
  echo "  --no-archive          Keep only the installable bundle directory."
}

while (($# > 0)); do
  case "$1" in
    --output)
      (($# >= 2)) && [[ -n "$2" ]] || { echo "--output requires a path." >&2; exit 2; }
      output_root="$(realpath -m "$2")"
      shift 2
      ;;
    --version)
      (($# >= 2)) && [[ -n "$2" ]] || { echo "--version requires a value." >&2; exit 2; }
      release_id="$2"
      shift 2
      ;;
    --no-archive)
      create_archive=false
      shift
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

[[ "$(uname -s)" == "Linux" ]] || { echo "Linux package builds require Linux." >&2; exit 1; }

case "$(uname -m)" in
  x86_64) runtime_id="linux-x64" ;;
  *) echo "Unsupported architecture: $(uname -m)" >&2; exit 1 ;;
esac

for command_name in dotnet realpath sha256sum tar gzip git; do
  command -v "$command_name" >/dev/null \
    || { echo "Required command is missing: $command_name" >&2; exit 1; }
done

if [[ -z "$release_id" ]]; then
  release_id="$(git -C "$repo_root" describe --tags --always --dirty)"
fi
[[ "$release_id" =~ ^[A-Za-z0-9][A-Za-z0-9._+-]{0,127}$ ]] \
  || { echo "Invalid release identifier: $release_id" >&2; exit 1; }

output_root="$(realpath -m "$output_root")"
case "$output_root" in
  /|"$repo_root"|/usr|/usr/local|/tmp)
    echo "Refusing unsafe output directory: $output_root" >&2
    exit 1
    ;;
esac

bundle_name="albion-statistics-analysis-$release_id-$runtime_id"
final_bundle="$output_root/$bundle_name"
[[ ! -e "$final_bundle" ]] || { echo "Output already exists: $final_bundle" >&2; exit 1; }

build_root="$(mktemp -d "${TMPDIR:-/tmp}/albion-linux-package.XXXXXX")"
cleanup() {
  rm -rf -- "$build_root"
}
trap cleanup EXIT

desktop_publish="$build_root/desktop"
capture_publish="$build_root/capture"
informational_version="${release_id#v}"
informational_version="${informational_version#V}"
dotnet publish \
  "$repo_root/src/StatisticsAnalysisTool.LinuxDesktop/StatisticsAnalysisTool.LinuxDesktop.csproj" \
  --configuration Release \
  --runtime "$runtime_id" \
  --self-contained true \
  -p:UseAppHost=true \
  -p:PublishSingleFile=false \
  -p:DebugSymbols=false \
  -p:DebugType=None \
  -p:InformationalVersion="$informational_version" \
  -p:IncludeSourceRevisionInInformationalVersion=false \
  --output "$desktop_publish"
mkdir -p "$capture_publish"
if command -v cargo >/dev/null 2>&1 && [[ "$runtime_id" == "linux-x64" ]]; then
  cargo build \
    --release \
    --manifest-path "$repo_root/src/albion-capture-helper/Cargo.toml"
  install -m 0755 \
    "$repo_root/src/albion-capture-helper/target/release/albion-capture-helper" \
    "$capture_publish/StatisticsAnalysisTool.LinuxProbe"
else
  dotnet publish \
    "$repo_root/src/StatisticsAnalysisTool.LinuxProbe/StatisticsAnalysisTool.LinuxProbe.csproj" \
    --configuration Release \
    --runtime "$runtime_id" \
    --self-contained true \
    -p:UseAppHost=true \
    -p:PublishSingleFile=false \
    -p:DebugSymbols=false \
    -p:DebugType=None \
    --output "$capture_publish"
  rm -f \
    "$capture_publish/libpcap.so" \
    "$capture_publish/runtimes/linux-x64/lib/net7.0/libpcap.so"
fi

[[ -x "$desktop_publish/StatisticsAnalysisTool.LinuxDesktop" ]] \
  || { echo "Published desktop apphost is missing." >&2; exit 1; }
[[ -x "$capture_publish/StatisticsAnalysisTool.LinuxProbe" ]] \
  || { echo "Published capture-helper apphost is missing." >&2; exit 1; }

bundle_root="$build_root/$bundle_name"
mkdir -p \
  "$bundle_root/payload/desktop" \
  "$bundle_root/payload/capture" \
  "$bundle_root/systemd" \
  "$bundle_root/applications" \
  "$bundle_root/icons" \
  "$bundle_root/lib"
cp -a "$desktop_publish/." "$bundle_root/payload/desktop/"
cp -a "$capture_publish/." "$bundle_root/payload/capture/"
find "$bundle_root/payload" -type d -exec chmod 0755 {} +
find "$bundle_root/payload" -type f -exec chmod 0644 {} +
chmod 0755 \
  "$bundle_root/payload/desktop/StatisticsAnalysisTool.LinuxDesktop" \
  "$bundle_root/payload/capture/StatisticsAnalysisTool.LinuxProbe"
install -m 0644 \
  "$repo_root/packaging/linux/systemd/albion-statistics-analysis-capture.service" \
  "$bundle_root/systemd/albion-statistics-analysis-capture.service"
install -m 0644 \
  "$repo_root/packaging/linux/albion-statistics-analysis.desktop" \
  "$bundle_root/applications/albion-statistics-analysis.desktop"
install -m 0644 \
  "$repo_root/src/StatisticsAnalysisTool/Assets/sat-icon.png" \
  "$bundle_root/icons/albion-statistics-analysis.png"
install -m 0644 "$repo_root/LICENSE" "$bundle_root/LICENSE"
install -m 0644 "$repo_root/packaging/linux/README.md" "$bundle_root/README.md"
install -m 0755 "$repo_root/packaging/linux/bundle/install.sh" "$bundle_root/install.sh"
install -m 0755 "$repo_root/packaging/linux/bundle/rollback.sh" "$bundle_root/rollback.sh"
install -m 0755 "$repo_root/packaging/linux/bundle/uninstall.sh" "$bundle_root/uninstall.sh"
install -m 0644 \
  "$repo_root/packaging/linux/bundle/package-common.sh" \
  "$bundle_root/lib/package-common.sh"
printf '%s\n' "$release_id" > "$bundle_root/VERSION"

(
  cd "$bundle_root"
  checksum_file="$build_root/SHA256SUMS"
  find . -type f ! -name SHA256SUMS -print0 \
    | sort -z \
    | xargs -0 sha256sum > "$checksum_file"
  mv -- "$checksum_file" SHA256SUMS
)

mkdir -p "$output_root"
mv -- "$bundle_root" "$final_bundle"

if [[ "$create_archive" == true ]]; then
  archive_path="$output_root/$bundle_name.tar.gz"
  source_date_epoch="$(git -C "$repo_root" log -1 --format=%ct)"
  tar \
    --sort=name \
    --mtime="@$source_date_epoch" \
    --owner=0 \
    --group=0 \
    --numeric-owner \
    -C "$output_root" \
    -cf - "$bundle_name" \
    | gzip -n > "$archive_path"
  (
    cd "$output_root"
    sha256sum "$(basename "$archive_path")" > "$(basename "$archive_path").sha256"
  )
fi

echo "Linux package bundle: $final_bundle"
if [[ "$create_archive" == true ]]; then
  echo "Archive: $output_root/$bundle_name.tar.gz"
fi
