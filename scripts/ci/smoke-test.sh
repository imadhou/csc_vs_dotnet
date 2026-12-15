#!/usr/bin/env bash
# Start an API image and check that "GET /" answers with the expected message.
# The tests check the code; this checks the image (Dockerfile, ENTRYPOINT, port).
#
# Usage:  bash scripts/ci/smoke-test.sh <image> <expected-prefix> [host-port]
#           image            e.g. csnet.publicapi:ci
#           expected-prefix  the response must start with it, e.g. "Hello World from LibC"
#           host-port        default 8080 (the container always listens on 8080)
set -euo pipefail

image="${1:?usage: $0 <image> <expected-prefix> [host-port]}"
expected="${2:?usage: $0 <image> <expected-prefix> [host-port]}"
port="${3:-8080}"
container="smoke-$$"
timeout_seconds=30

# Always remove the container; print its logs if the test failed.
cleanup() {
  local status=$?
  if [ "$status" -ne 0 ]; then
    echo "--- container logs ($container)" >&2
    docker logs "$container" >&2 2>&1 || true
  fi
  docker rm -f "$container" >/dev/null 2>&1 || true
  exit "$status"
}
trap cleanup EXIT

docker run -d --name "$container" -p "$port:8080" "$image" >/dev/null
echo "Started $image on http://localhost:$port/"

for _ in $(seq 1 "$timeout_seconds"); do
  if body=$(curl -fsS "http://localhost:$port/" 2>/dev/null); then
    echo "Response: $body"
    case "$body" in
      "$expected"*) echo "OK"; exit 0 ;;
      *) echo "error: expected a response starting with: $expected" >&2; exit 1 ;;
    esac
  fi
  sleep 1
done

echo "error: no answer on port $port after ${timeout_seconds}s" >&2
exit 1
