#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$repo_root"

echo "==> [1/5] Shell syntax & ShellCheck validation"
bash -n scripts/linux-*.sh packaging/linux/bundle/*.sh
if command -v shellcheck >/dev/null 2>&1; then
  shellcheck -x -P packaging/linux/bundle \
    scripts/linux-package-build.sh \
    scripts/linux-package-deb.sh \
    scripts/linux-package-rpm.sh \
    scripts/linux-package-appimage.sh \
    scripts/linux-package-arch.sh \
    scripts/linux-package-formats.sh \
    scripts/linux-package-lifecycle-test.sh \
    scripts/linux-v10-acceptance-smoke.sh \
    packaging/linux/bundle/install.sh \
    packaging/linux/bundle/rollback.sh \
    packaging/linux/bundle/uninstall.sh
fi

echo "==> [2/5] Full 15-project Windows+Linux cross-build"
dotnet build src/StatisticsAnalysisTool.sln \
  --configuration Release \
  -p:EnableWindowsTargeting=true \
  --nologo -v minimal

echo "==> [3/5] Full portable & Avalonia headless test suite"
TMPDIR=/tmp dotnet test \
  src/StatisticsAnalysisTool.Network.Tests/StatisticsAnalysisTool.Network.Tests.csproj \
  --configuration Release \
  --no-build \
  --nologo -v minimal

echo "==> [4/5] Timezone-shifted (America/New_York) timeline/lifecycle suite"
TZ=America/New_York TMPDIR=/tmp dotnet test \
  src/StatisticsAnalysisTool.Network.Tests/StatisticsAnalysisTool.Network.Tests.csproj \
  --configuration Release \
  --no-build \
  --nologo -v minimal \
  --filter "FullyQualifiedName~Gathering|FullyQualifiedName~DashboardSession|FullyQualifiedName~GlobalSave|FullyQualifiedName~ServerUserData"

echo "==> [5/5] Self-contained Linux x64 v10.0.6 package build & staged lifecycle test"
pkg_tmp="$(mktemp -d "${TMPDIR:-/tmp}/sat-v10-acceptance.XXXXXX")"
cleanup() {
  rm -rf -- "$pkg_tmp"
}
trap cleanup EXIT

scripts/linux-package-build.sh --output "$pkg_tmp" --version v10.0.6-rc
bundle_dir="$pkg_tmp/albion-statistics-analysis-v10.0.6-rc-linux-x64"
test -f "$bundle_dir/payload/desktop/Sounds/alert1.wav"
test -f "$bundle_dir/payload/desktop/Sounds/deathalert1.wav"
scripts/linux-package-lifecycle-test.sh "$bundle_dir"

echo "==> All v10.0.6 Linux acceptance smoke checks passed."
