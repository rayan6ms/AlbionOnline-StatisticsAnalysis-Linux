#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
unit_name="albion-statistics-analysis-capture.service"
unit_source="$repo_root/packaging/linux/systemd/$unit_name"
install_root="/usr/local/libexec/albion-statistics-analysis"
system_unit_dir="/usr/local/lib/systemd/user"
state_dir="${XDG_STATE_HOME:-$HOME/.local/state}/albion-statistics-analysis"
staging_root=""
package_root="/usr/local/lib/albion-statistics-analysis"

usage() {
  echo "Usage: scripts/linux-capture-service-install.sh [--staging-root <path>]"
  echo
  echo "Without --staging-root, installs and starts the per-user capture service."
  echo "Staging mode builds and validates the filesystem payload without sudo or systemd changes."
}

while (($# > 0)); do
  case "$1" in
    --staging-root)
      if (($# < 2)) || [[ -z "$2" ]]; then
        echo "--staging-root requires a path." >&2
        exit 2
      fi
      staging_root="$(realpath -m "$2")"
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

if [[ "$(uname -s)" != "Linux" ]]; then
  echo "The capture service installer only supports Linux." >&2
  exit 1
fi

if [[ -z "$staging_root" && -d "$package_root" ]]; then
  echo "The unified Linux desktop package is already installed." >&2
  echo "Use a newer package bundle's install.sh to upgrade it." >&2
  exit 1
fi

if [[ -n "$staging_root" ]]; then
  case "$staging_root" in
    /|"$HOME"|"$repo_root"|/usr|/usr/local|/tmp)
      echo "Refusing unsafe staging root: $staging_root" >&2
      exit 1
      ;;
  esac

  mkdir -p "$staging_root"
  if [[ -n "$(find "$staging_root" -mindepth 1 -maxdepth 1 -print -quit)" ]]; then
    echo "Staging root must be empty: $staging_root" >&2
    exit 1
  fi
fi

case "$(uname -m)" in
  x86_64)
    runtime_id="linux-x64"
    ;;
  *)
    echo "Unsupported architecture: $(uname -m). The current libpcap dependency is validated only on x86_64." >&2
    exit 1
    ;;
esac

for required_command in dotnet realpath; do
  if ! command -v "$required_command" >/dev/null; then
    echo "Required command is missing: $required_command" >&2
    exit 1
  fi
done

# shellcheck source=linux-libpcap-env.sh
source "$repo_root/scripts/linux-libpcap-env.sh"
prepare_linux_libpcap_environment

build_root="$(mktemp -d "${TMPDIR:-/tmp}/albion-capture-install.XXXXXX")"
cleanup() {
  rm -rf -- "$build_root"
}
trap cleanup EXIT

publish_root="$build_root/publish"
dotnet publish \
  "$repo_root/src/StatisticsAnalysisTool.LinuxProbe/StatisticsAnalysisTool.LinuxProbe.csproj" \
  --configuration Release \
  --runtime "$runtime_id" \
  --self-contained true \
  -p:UseAppHost=true \
  -p:PublishSingleFile=false \
  -p:DebugSymbols=false \
  -p:DebugType=None \
  --output "$publish_root"
link_linux_libpcap_output "$publish_root"

helper_path="$publish_root/StatisticsAnalysisTool.LinuxProbe"
if [[ ! -x "$helper_path" ]]; then
  echo "Published capture helper is missing or not executable: $helper_path" >&2
  exit 1
fi

if [[ -n "$staging_root" ]]; then
  staged_install_root="$staging_root$install_root"
  staged_unit_root="$staging_root$system_unit_dir"
  mkdir -p "$staged_install_root" "$staged_unit_root"
  cp -a "$publish_root/." "$staged_install_root/"
  find "$staged_install_root" -type d -exec chmod 0755 {} +
  find "$staged_install_root" -type f -exec chmod 0644 {} +
  chmod 0755 "$staged_install_root/StatisticsAnalysisTool.LinuxProbe"
  install -m 0644 "$unit_source" "$staged_unit_root/$unit_name"
  echo "Staged capture helper payload: $staging_root"
  exit 0
fi

for required_command in sudo setcap getcap systemctl; do
  if ! command -v "$required_command" >/dev/null; then
    echo "Required command is missing: $required_command" >&2
    exit 1
  fi
done

mkdir -p "$state_dir"
chmod 700 "$state_dir"

sudo -v
systemctl --user disable --now "$unit_name" >/dev/null 2>&1 || true

if [[ "$install_root" != "/usr/local/libexec/albion-statistics-analysis" ]]; then
  echo "Refusing unexpected install root: $install_root" >&2
  exit 1
fi

sudo install -d -m 0755 "$install_root"
sudo find "$install_root" -mindepth 1 -maxdepth 1 -exec rm -rf -- {} +
sudo cp -a "$publish_root/." "$install_root/"
sudo chown -R root:root "$install_root"
sudo find "$install_root" -type d -exec chmod 0755 {} +
sudo find "$install_root" -type f -exec chmod 0644 {} +
sudo chmod 0755 "$install_root/StatisticsAnalysisTool.LinuxProbe"
sudo setcap cap_net_raw,cap_net_admin=ep "$install_root/StatisticsAnalysisTool.LinuxProbe"

installed_capabilities="$(getcap "$install_root/StatisticsAnalysisTool.LinuxProbe")"
if [[ "$installed_capabilities" != *"cap_net_admin,cap_net_raw=ep"* \
      && "$installed_capabilities" != *"cap_net_raw,cap_net_admin=ep"* \
      && "$installed_capabilities" != *"cap_net_admin,cap_net_raw+ep"* \
      && "$installed_capabilities" != *"cap_net_raw,cap_net_admin+ep"* ]]; then
  echo "Capture capabilities were not installed as expected: $installed_capabilities" >&2
  exit 1
fi

sudo install -d -m 0755 "$system_unit_dir"
sudo install -o root -g root -m 0644 "$unit_source" "$system_unit_dir/$unit_name"
systemctl --user disable "$unit_name" >/dev/null 2>&1 || true
systemctl --user daemon-reload

echo
echo "Capture service installed (starts on demand when launching the desktop app)."
echo "Manual start: systemctl --user start $unit_name"
echo "Status:       systemctl --user status $unit_name"
echo "Logs:         journalctl --user -u $unit_name"
