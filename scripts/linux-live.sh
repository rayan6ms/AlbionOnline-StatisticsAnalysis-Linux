#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
duration="${1:-60}"
interval="${2:-1}"
device="${3:-any}"
snapshot_path="${4:-artifacts/linux-probe/latest-snapshot.json}"
url="${5:-http://127.0.0.1:5187}"

host_port="${url#http://}"
host_port="${host_port#https://}"
host_port="${host_port%%/*}"
port="${host_port##*:}"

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

dashboard_log="$runtime_root/dashboard.log"
dashboard_pid_file="$runtime_root/dashboard.pid"

cd "$repo_root"

if grep -q LISTEN < <(ss -ltn "sport = :$port"); then
  echo "Dashboard already appears to be running at $url"
else
  echo "Starting dashboard at $url"
  dotnet run --project src/StatisticsAnalysisTool.LinuxDashboard -- \
    --snapshot "$snapshot_path" \
    --urls "$url" >"$dashboard_log" 2>&1 &

  dashboard_pid=$!
  echo "$dashboard_pid" > "$dashboard_pid_file"

  for _ in {1..30}; do
    if curl -fsS "$url/api/health" >/dev/null 2>&1; then
      break
    fi

    if ! kill -0 "$dashboard_pid" >/dev/null 2>&1; then
      echo "Dashboard failed to start. Log:"
      tail -n 80 "$dashboard_log" || true
      exit 1
    fi

    sleep 1
  done

  if ! curl -fsS "$url/api/health" >/dev/null 2>&1; then
    echo "Dashboard did not become ready within 30 seconds. Log:"
    tail -n 80 "$dashboard_log" || true
    exit 1
  fi
fi

echo "Dashboard: $url"
scripts/linux-probe-live.sh "$duration" "$interval" "$device" "$snapshot_path"
