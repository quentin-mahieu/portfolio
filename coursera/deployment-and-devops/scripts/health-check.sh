#!/usr/bin/env bash
# One-shot health check used by the nightly workflow and by operators.
#
# Usage: BASE_URL=https://app-orderflow-dev.azurewebsites.net scripts/health-check.sh
#
# Exits non-zero when the API is unreachable or not ready. Requires curl and jq.
set -euo pipefail

BASE_URL="${BASE_URL:-http://localhost:5190}"
BASE_URL="${BASE_URL%/}"

for tool in curl jq; do
  command -v "$tool" >/dev/null 2>&1 || { echo "Missing required tool: $tool" >&2; exit 2; }
done

echo "Health check: ${BASE_URL}"

live_code="$(curl --silent --output /dev/null --write-out '%{http_code}' --max-time 15 "${BASE_URL}/health/live" || true)"
[ -n "$live_code" ] || live_code="000"

ready_file="$(mktemp)"
trap 'rm -f "$ready_file"' EXIT
ready_code="$(curl --silent --output "$ready_file" --write-out '%{http_code}' --max-time 15 "${BASE_URL}/health/ready" || true)"
[ -n "$ready_code" ] || ready_code="000"

echo "/health/live  -> HTTP ${live_code}"
echo "/health/ready -> HTTP ${ready_code}"
if [ -s "$ready_file" ]; then
  jq -r '.checks[]? | "  - \(.name): \(.status) (\(.durationMs) ms)"' "$ready_file" 2>/dev/null || cat "$ready_file"
fi

if [ "$live_code" != "200" ]; then
  echo "FAIL: liveness endpoint returned ${live_code}" >&2
  exit 1
fi
if [ "$ready_code" != "200" ]; then
  echo "FAIL: readiness endpoint returned ${ready_code}" >&2
  exit 1
fi

echo "OK: API is live and ready."
