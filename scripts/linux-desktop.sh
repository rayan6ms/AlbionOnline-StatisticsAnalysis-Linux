#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
snapshot_path="${1:-artifacts/linux-probe/latest-snapshot.json}"

if [[ -n "${XDG_RUNTIME_DIR:-}" ]]; then
  runtime_root="$XDG_RUNTIME_DIR/albion-statistics-analysis"
else
  runtime_root="/tmp/albion-statistics-analysis-${USER:-user}"
fi

ipc_socket="${2:-$runtime_root/capture-v2.sock}"

cd "$repo_root"
dotnet run --project src/StatisticsAnalysisTool.LinuxDesktop -- \
  --snapshot "$snapshot_path" \
  --ipc-socket "$ipc_socket"
