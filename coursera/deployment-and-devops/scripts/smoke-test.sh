#!/usr/bin/env bash
# Smoke test an OrderFlow API deployment (staging slot or production).
# Read-only: never creates or modifies business data.
#
# Usage:
#   BASE_URL=https://app-orderflow-dev-staging.azurewebsites.net scripts/smoke-test.sh
#   BASE_URL=http://localhost:5190 SMOKE_USERNAME=customer1 SMOKE_PASSWORD=... scripts/smoke-test.sh
#
# Environment:
#   BASE_URL             API root (default http://localhost:5190)
#   SMOKE_USERNAME       optional account for the authenticated checks
#   SMOKE_PASSWORD       password of SMOKE_USERNAME (never hard-coded in this file)
#   MAX_ATTEMPTS         readiness retries (default 20)
#   RETRY_DELAY_SECONDS  delay between readiness retries (default 6)
#
# Requires: curl (>= 7.76 for --fail-with-body), jq.
set -euo pipefail

BASE_URL="${BASE_URL:-http://localhost:5190}"
BASE_URL="${BASE_URL%/}"
MAX_ATTEMPTS="${MAX_ATTEMPTS:-20}"
RETRY_DELAY_SECONDS="${RETRY_DELAY_SECONDS:-6}"

for tool in curl jq; do
  command -v "$tool" >/dev/null 2>&1 || { echo "Missing required tool: $tool" >&2; exit 2; }
done

fail() { echo "SMOKE TEST FAILED: $*" >&2; exit 1; }
pass() { echo "  ok  $*"; }

request() { # method path [curl args...] -> response body on stdout, fails on HTTP >= 400
  local method="$1" path="$2"
  shift 2
  curl --silent --show-error --fail-with-body --max-time 20 -X "$method" "${BASE_URL}${path}" "$@"
}

echo "Smoke test against ${BASE_URL}"

# 1. Liveness probe: the process is running.
request GET /health/live >/dev/null || fail "GET /health/live did not return 2xx"
pass "GET /health/live"

# 2. Readiness probe: SQL Server and the cache are reachable. A freshly deployed slot may need
#    a few seconds to warm up, so the probe is retried.
ready_body=""
for attempt in $(seq 1 "$MAX_ATTEMPTS"); do
  if ready_body="$(curl --silent --show-error --fail-with-body --max-time 15 "${BASE_URL}/health/ready" 2>/dev/null)"; then
    break
  fi
  ready_body=""
  if [ "$attempt" -eq "$MAX_ATTEMPTS" ]; then
    fail "GET /health/ready still failing after ${MAX_ATTEMPTS} attempts"
  fi
  echo "  ..  waiting for readiness (attempt ${attempt}/${MAX_ATTEMPTS})"
  sleep "$RETRY_DELAY_SECONDS"
done

ready_status="$(jq -r '.status // empty' <<<"$ready_body" 2>/dev/null || true)"
if [ "$ready_status" != "Healthy" ] && [ "$ready_status" != "Degraded" ]; then
  fail "Unexpected readiness payload: ${ready_body}"
fi
unhealthy="$(jq -r '[.checks[]? | select(.status != "Healthy" and .status != "Degraded") | .name] | join(",")' <<<"$ready_body")"
[ -z "$unhealthy" ] || fail "Unhealthy dependencies reported: ${unhealthy}"
pass "GET /health/ready (${ready_status})"

# 3. Anonymous catalogue read: paginated payload and cache headers.
catalog_headers="$(mktemp)"
trap 'rm -f "$catalog_headers"' EXIT
catalog_body="$(curl --silent --show-error --fail-with-body --max-time 15 -D "$catalog_headers" "${BASE_URL}/api/products?page=1&pageSize=5")" \
  || fail "GET /api/products did not return 2xx"
jq -e '.items | type == "array"' >/dev/null <<<"$catalog_body" || fail "GET /api/products: items array missing"
jq -e '.page == 1 and .pageSize == 5 and (.totalCount | type == "number")' >/dev/null <<<"$catalog_body" \
  || fail "GET /api/products: pagination metadata missing"
pass "GET /api/products (anonymous, paginated)"
if grep -qi '^cache-control:' "$catalog_headers"; then
  echo "  ..  $(grep -i '^cache-control:' "$catalog_headers" | tr -d '\r')"
fi

# 4. A protected endpoint must reject anonymous callers.
anon_status="$(curl --silent --output /dev/null --write-out '%{http_code}' --max-time 15 "${BASE_URL}/api/orders")"
[ "$anon_status" = "401" ] || fail "GET /api/orders without a token returned ${anon_status}, expected 401"
pass "GET /api/orders without token -> 401"

# 5. Authenticated checks (optional, only when smoke credentials are configured).
if [ -n "${SMOKE_USERNAME:-}" ] && [ -n "${SMOKE_PASSWORD:-}" ]; then
  login_payload="$(jq -n --arg u "$SMOKE_USERNAME" --arg p "$SMOKE_PASSWORD" '{username: $u, password: $p}')"
  login_body="$(request POST /api/auth/login -H 'Content-Type: application/json' -d "$login_payload")" \
    || fail "POST /api/auth/login failed for user ${SMOKE_USERNAME}"
  access_token="$(jq -r '.accessToken // empty' <<<"$login_body")"
  [ -n "$access_token" ] || fail "POST /api/auth/login returned no accessToken"
  pass "POST /api/auth/login (${SMOKE_USERNAME})"

  me_body="$(request GET /api/auth/me -H "Authorization: Bearer ${access_token}")" || fail "GET /api/auth/me failed"
  me_username="$(jq -r '.username // empty' <<<"$me_body")"
  me_role="$(jq -r '.role // "?"' <<<"$me_body")"
  [ "$me_username" = "$SMOKE_USERNAME" ] || fail "GET /api/auth/me returned unexpected username '${me_username}'"
  pass "GET /api/auth/me (${me_username}, role ${me_role})"

  orders_status="$(curl --silent --output /dev/null --write-out '%{http_code}' --max-time 15 \
    -H "Authorization: Bearer ${access_token}" "${BASE_URL}/api/orders?page=1&pageSize=5")"
  [ "$orders_status" = "200" ] || fail "GET /api/orders with a valid token returned ${orders_status}, expected 200"
  pass "GET /api/orders with token -> 200"
else
  echo "  --  authenticated checks skipped (SMOKE_USERNAME / SMOKE_PASSWORD not set)"
fi

echo "Smoke test passed."
