#!/usr/bin/env bash
set -euo pipefail

unit_name="albion-statistics-analysis-capture.service"
package_root="/usr/local/lib/albion-statistics-analysis"

echo "Service unit: $unit_name"
systemctl --user status "$unit_name" --no-pager || true
echo
if [[ -f "$package_root/current/VERSION" ]]; then
  echo "Installed release: $(< "$package_root/current/VERSION")"
  if [[ -f "$package_root/previous/VERSION" ]]; then
    echo "Rollback release:  $(< "$package_root/previous/VERSION")"
  else
    echo "Rollback release:  none"
  fi
  echo
fi
echo "Installed helper capabilities:"
getcap /usr/local/libexec/albion-statistics-analysis/StatisticsAnalysisTool.LinuxProbe || true
