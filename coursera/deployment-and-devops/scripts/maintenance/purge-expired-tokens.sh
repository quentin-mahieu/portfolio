#!/usr/bin/env bash
# Data-retention job: asks the OrderFlow API to delete expired refresh tokens and audit
# entries older than the configured retention window (admin-only maintenance endpoints).
#
# Usage:
#   BASE_URL=https://app-orderflow-dev.azurewebsites.net \
#   ADMIN_USERNAME=ops-admin ADMIN_PASSWORD=... \
#   scripts/maintenance/purge-expired-tokens.sh
#
# Credentials are read from the environment (GitHub secrets in the nightly workflow);
# they are never stored in this file and never printed.
# Requires: curl, jq.
set -euo pipefail

BASE_URL="${BASE_URL:-http://localhost:5190}"
BASE_URL="${BASE_URL%/}"
: "${ADMIN_USERNAME:?ADMIN_USERNAME must be set (Administrator account)}"
: "${ADMIN_PASSWORD:?ADMIN_PASSWORD must be set}"

for tool in curl jq; do
  command -v "$tool" >/dev/null 2>&1 || { echo "Missing required tool: $tool" >&2; exit 2; }
done

fail() { echo "MAINTENANCE FAILED: $*" >&2; exit 1; }

login_payload="$(jq -n --arg u "$ADMIN_USERNAME" --arg p "$ADMIN_PASSWORD" '{username: $u, password: $p}')"
login_body="$(curl --silent --show-error --fail-with-body --max-time 20 \
  -X POST "${BASE_URL}/api/auth/login" \
  -H 'Content-Type: application/json' \
  -d "$login_payload")" || fail "login failed for ${ADMIN_USERNAME}"
access_token="$(jq -r '.accessToken // empty' <<<"$login_body")"
[ -n "$access_token" ] || fail "login returned no accessToken"

me_body="$(curl --silent --show-error --fail-with-body --max-time 20 \
  -H "Authorization: Bearer ${access_token}" "${BASE_URL}/api/auth/me")" || fail "GET /api/auth/me failed"
role="$(jq -r '.role // empty' <<<"$me_body")"
[ "$role" = "Administrator" ] || fail "account ${ADMIN_USERNAME} has role '${role}'; Administrator is required"

call_maintenance_endpoint() {
  local path="$1"
  local response
  response="$(curl --silent --show-error --fail-with-body --max-time 120 \
    -X POST -H "Authorization: Bearer ${access_token}" "${BASE_URL}${path}")" \
    || fail "POST ${path} failed"
  echo "  ${path} -> ${response}"
}

echo "Retention job against ${BASE_URL}"
call_maintenance_endpoint /api/maintenance/purge-expired-refresh-tokens
call_maintenance_endpoint /api/maintenance/purge-old-audit-logs
echo "Retention job finished."
