#!/usr/bin/env bash
# Restore, build and test the solution. Same commands locally and in CI.
#
# Usage:  bash scripts/ci/test.sh
# Needs:  .NET 10 SDK
#         GITHUB_USERNAME + GITHUB_TOKEN to restore Csnet.Shared from the GitHub feed
#         (read by NuGet.config; not needed if the package is already in ~/.nuget/packages)
# Env:    CONFIGURATION (default Release), RESULTS_DIR (default TestResults)
set -euo pipefail
cd "$(dirname "$0")/../.."

configuration="${CONFIGURATION:-Release}"
results_dir="${RESULTS_DIR:-TestResults}"

if [ -z "${GITHUB_TOKEN:-}" ]; then
  echo "warning: GITHUB_TOKEN is not set, Csnet.Shared can only come from the local NuGet cache" >&2
fi

dotnet restore Csnet.slnx
dotnet build Csnet.slnx -c "$configuration" --no-restore
dotnet test Csnet.slnx -c "$configuration" --no-build \
  --logger trx \
  --results-directory "$results_dir" \
  --logger "console;verbosity=detailed"
