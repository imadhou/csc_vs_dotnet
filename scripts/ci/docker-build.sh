#!/usr/bin/env bash
# Build the Docker image of one API. Same command locally and in CI.
#
# Usage:  bash scripts/ci/docker-build.sh <api> [image]
#           api    Csnet.PublicApi | Csnet.PrivateApi   (folder name under src/Apis/)
#           image  default: <api in lower case>:ci      (e.g. csnet.publicapi:ci)
# Needs:  Docker (BuildKit), GITHUB_USERNAME + GITHUB_TOKEN
#         They are passed as build secrets: only mounted during "dotnet restore",
#         never stored in the image (see the Dockerfile).
set -euo pipefail
cd "$(dirname "$0")/../.."

api="${1:?usage: $0 <Csnet.PublicApi|Csnet.PrivateApi> [image]}"
image="${2:-$(echo "$api" | tr '[:upper:]' '[:lower:]'):ci}"
dockerfile="src/Apis/$api/Dockerfile"

[ -f "$dockerfile" ] || { echo "error: no Dockerfile at $dockerfile" >&2; exit 1; }
: "${GITHUB_USERNAME:?GITHUB_USERNAME must be set (GitHub user that can read the NuGet feed)}"
: "${GITHUB_TOKEN:?GITHUB_TOKEN must be set (token with read:packages)}"

# Build context = repo root (the Dockerfile copies NuGet.config and src/Libs/...).
DOCKER_BUILDKIT=1 docker build \
  -f "$dockerfile" \
  --secret id=GITHUB_USERNAME,env=GITHUB_USERNAME \
  --secret id=GITHUB_TOKEN,env=GITHUB_TOKEN \
  -t "$image" \
  .

echo "Built $image"
