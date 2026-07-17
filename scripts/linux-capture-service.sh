#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
interval="${1:-1}"
device="${2:-any}"
snapshot_path="${3:-artifacts/linux-probe/latest-snapshot.json}"

source "$repo_root/scripts/linux-libpcap-env.sh"
prepare_linux_libpcap_environment

if [[ -n "${XDG_RUNTIME_DIR:-}" ]]; then
  runtime_root="$XDG_RUNTIME_DIR/albion-statistics-analysis"
else
  runtime_root="/tmp/albion-statistics-analysis-${USER:-user}"
fi

if ! mkdir -p "$runtime_root" 2>/dev/null; then
  runtime_root="/tmp/albion-statistics-analysis-${USER:-user}"
  mkdir -p "$runtime_root"
fi
chmod 700 "$runtime_root"

ipc_socket="${4:-$runtime_root/capture-v2.sock}"
if [[ -S "$ipc_socket" ]]; then
  if ss -xlH | grep -F " $ipc_socket " >/dev/null; then
    echo "Capture IPC service is already active: $ipc_socket" >&2
    exit 1
  fi

  unlink "$ipc_socket"
elif [[ -e "$ipc_socket" ]]; then
  echo "Refusing to replace non-socket IPC path: $ipc_socket" >&2
  exit 1
fi

cd "$repo_root"
dotnet restore src/StatisticsAnalysisTool.LinuxProbe/StatisticsAnalysisTool.LinuxProbe.csproj
dotnet_path="$(command -v dotnet)"
dotnet_root="$(dirname "$(readlink -f "$dotnet_path")")"

sudo env \
  "DOTNET_ROOT=$dotnet_root" \
  "LD_LIBRARY_PATH=$LD_LIBRARY_PATH" \
  "$dotnet_path" run --no-restore --project src/StatisticsAnalysisTool.LinuxProbe -- \
  --ipc-service \
  --albion-filter \
  --device "$device" \
  --summary-only \
  --snapshot-json "$snapshot_path" \
  --snapshot-interval "$interval" \
  --ipc-socket "$ipc_socket" \
  --ipc-interval "$interval"
