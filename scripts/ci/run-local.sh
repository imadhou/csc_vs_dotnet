#!/usr/bin/env bash
# Run the whole CI on this machine, in the same order as GitHub Actions:
#   1. build + test         (test.sh)
#   2. for each API: build the image, then smoke-test it   (docker-build.sh, smoke-test.sh)
#
# Usage:  bash scripts/ci/run-local.sh [--skip-docker]
# Needs:  .NET 10 SDK, Docker, GITHUB_USERNAME + GITHUB_TOKEN
set -euo pipefail
cd "$(dirname "$0")/../.."
scripts=scripts/ci

skip_docker=false
[ "${1:-}" = "--skip-docker" ] && skip_docker=true

echo "=== Build & test"
bash "$scripts/test.sh"

if [ "$skip_docker" = true ]; then
  echo "=== Docker skipped"
  exit 0
fi

run_api() {
  local api=$1 expected=$2 port=$3
  local image
  image="$(echo "$api" | tr '[:upper:]' '[:lower:]'):ci"

  echo "=== Docker: $api"
  bash "$scripts/docker-build.sh" "$api" "$image"
  bash "$scripts/smoke-test.sh" "$image" "$expected" "$port"
}

# Same list as the matrix in .github/workflows/docker.yml.
# Different host ports so a leftover container never blocks the next one.
#       api               expected prefix          host port
run_api Csnet.PublicApi  "Hello World from LibC" 8081
run_api Csnet.PrivateApi "Hello World from LibB" 8082

echo "=== CI passed"
