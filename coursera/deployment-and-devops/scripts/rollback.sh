#!/usr/bin/env bash
# Roll back the OrderFlow API to the previous production build.
# App Service slot swaps are reversible: after a swap the staging slot holds the previous
# production build, so swapping again restores it.
#
# Usage: scripts/rollback.sh <resource-group> [--yes]
#   <resource-group>  resource group that contains the App Service named app-orderflow-*
#   --yes             skip the interactive confirmation (for scripted use)
#
# Prerequisites: Azure CLI logged in (az login), curl, jq.
set -euo pipefail

usage() {
  sed -n '2,10p' "$0"
  exit 1
}

RESOURCE_GROUP="${1:-}"
[ -n "$RESOURCE_GROUP" ] || usage
shift

CONFIRM=true
while [ $# -gt 0 ]; do
  case "$1" in
    --yes) CONFIRM=false ;;
    -h|--help) usage ;;
    *) echo "Unknown option: $1" >&2; usage ;;
  esac
  shift
done

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

for tool in az curl jq; do
  command -v "$tool" >/dev/null 2>&1 || { echo "Missing required tool: $tool" >&2; exit 2; }
done
az account show >/dev/null 2>&1 || { echo "Azure CLI is not logged in. Run 'az login' first." >&2; exit 2; }

WEBAPP_NAME="$(az webapp list --resource-group "$RESOURCE_GROUP" --query "[?starts_with(name, 'app-orderflow-')].name | [0]" -o tsv)"
[ -n "$WEBAPP_NAME" ] || { echo "No App Service named app-orderflow-* found in resource group ${RESOURCE_GROUP}" >&2; exit 1; }

if [ "$CONFIRM" = true ]; then
  read -r -p "Swap the staging slot (previous production build) back into production for ${WEBAPP_NAME}? [y/N] " answer
  case "$answer" in
    y|Y|yes|YES) ;;
    *) echo "Aborted."; exit 1 ;;
  esac
fi

echo "==> Swapping staging back into production"
az webapp deployment slot swap \
  --resource-group "$RESOURCE_GROUP" \
  --name "$WEBAPP_NAME" \
  --slot staging \
  --target-slot production \
  --output none

echo "==> Verifying production"
BASE_URL="https://${WEBAPP_NAME}.azurewebsites.net" bash "${SCRIPT_DIR}/health-check.sh"
echo "Rollback complete: the previous production build is active again."
