#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

source "$repo_root/scripts/linux-libpcap-env.sh"
prepare_linux_libpcap_environment

cd "$repo_root"
exec dotnet run --project src/StatisticsAnalysisTool.LinuxProbe -- "$@"
