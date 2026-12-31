#!/usr/bin/env bash
# Backup restore drill for Azure SQL Database.
# Restores a point-in-time backup of the OrderFlow database into a temporary database on
# the same logical server, checks that the restored database is online, then deletes the
# temporary database. A backup that cannot be restored is not a backup.
#
# Usage:
#   RESOURCE_GROUP=rg-orderflow-dev SQL_SERVER=sql-orderflow-dev SQL_DATABASE=sqldb-orderflow \
#   scripts/maintenance/backup-verify.sh
#
# Optional:
#   RESTORE_TIME  UTC restore point in ISO-8601 (default: 5 minutes ago)
#   KEEP_RESTORED  set to "true" to keep the temporary database for manual inspection
#
# Prerequisites: Azure CLI logged in (az login) with permission to restore and delete databases.
set -euo pipefail

: "${RESOURCE_GROUP:?RESOURCE_GROUP must be set}"
: "${SQL_SERVER:?SQL_SERVER must be set}"
: "${SQL_DATABASE:?SQL_DATABASE must be set}"

command -v az >/dev/null 2>&1 || { echo "Missing required tool: az (Azure CLI)" >&2; exit 2; }
az account show >/dev/null 2>&1 || { echo "Azure CLI is not logged in. Run 'az login' first." >&2; exit 2; }

SUFFIX="$(date -u +%Y%m%d%H%M%S)"
RESTORE_DB="${SQL_DATABASE}-verify-${SUFFIX}"
if [ -z "${RESTORE_TIME:-}" ]; then
  # GNU date (Linux runners) first, BSD date (macOS) as fallback.
  RESTORE_TIME="$(date -u -d '-5 minutes' +%Y-%m-%dT%H:%M:%SZ 2>/dev/null || date -u -v-5M +%Y-%m-%dT%H:%M:%SZ)"
fi
KEEP_RESTORED="${KEEP_RESTORED:-false}"

cleanup() {
  if [ "$KEEP_RESTORED" = "true" ]; then
    echo "KEEP_RESTORED=true: keeping ${RESTORE_DB} for manual inspection."
    return
  fi
  echo "==> Deleting temporary database ${RESTORE_DB}"
  if ! az sql db delete \
      --resource-group "$RESOURCE_GROUP" \
      --server "$SQL_SERVER" \
      --name "$RESTORE_DB" \
      --yes \
      --output none >/dev/null 2>&1; then
    echo "Warning: could not delete ${RESTORE_DB}; delete it manually to avoid extra cost." >&2
  fi
}
trap cleanup EXIT

echo "==> Restoring ${SQL_DATABASE} to ${RESTORE_DB} at ${RESTORE_TIME} (point-in-time restore)"
az sql db restore \
  --resource-group "$RESOURCE_GROUP" \
  --server "$SQL_SERVER" \
  --name "$SQL_DATABASE" \
  --dest-name "$RESTORE_DB" \
  --time "$RESTORE_TIME" \
  --output none

status="$(az sql db show \
  --resource-group "$RESOURCE_GROUP" \
  --server "$SQL_SERVER" \
  --name "$RESTORE_DB" \
  --query 'status' -o tsv)"
if [ "$status" != "Online" ]; then
  echo "FAIL: restored database ${RESTORE_DB} has status '${status}', expected 'Online'." >&2
  exit 1
fi

echo "OK: ${RESTORE_DB} restored from the point-in-time backup and is Online (restore point ${RESTORE_TIME})."
