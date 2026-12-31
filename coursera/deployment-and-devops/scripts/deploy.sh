#!/usr/bin/env bash
# Manual deployment of the OrderFlow API to an existing Azure App Service.
# Fallback for the cd.yml workflow: builds, tests, publishes, zip-deploys to the staging slot,
# runs the smoke test and (with --swap) promotes the build to production.
#
# Usage: scripts/deploy.sh <resource-group> [--swap] [--skip-tests]
#
#   <resource-group>  resource group that contains the App Service named app-orderflow-*
#   --swap            swap the staging slot into production after a successful smoke test
#   --skip-tests      skip the unit test run (not recommended)
#
# Prerequisites: Azure CLI logged in (az login), .NET 8 SDK, zip, curl, jq.
# Smoke credentials (optional): SMOKE_USERNAME / SMOKE_PASSWORD environment variables.
set -euo pipefail

usage() {
  sed -n '2,15p' "$0"
  exit 1
}

RESOURCE_GROUP="${1:-}"
[ -n "$RESOURCE_GROUP" ] || usage
shift

SWAP=false
SKIP_TESTS=false
while [ $# -gt 0 ]; do
  case "$1" in
    --swap) SWAP=true ;;
    --skip-tests) SKIP_TESTS=true ;;
    -h|--help) usage ;;
    *) echo "Unknown option: $1" >&2; usage ;;
  esac
  shift
done

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT_DIR="$(cd "${SCRIPT_DIR}/.." && pwd)"
cd "$ROOT_DIR"

for tool in az dotnet zip curl jq; do
  command -v "$tool" >/dev/null 2>&1 || { echo "Missing required tool: $tool" >&2; exit 2; }
done
az account show >/dev/null 2>&1 || { echo "Azure CLI is not logged in. Run 'az login' first." >&2; exit 2; }

if [ "$SKIP_TESTS" = false ]; then
  echo "==> Running unit tests"
  dotnet test tests/OrderFlow.Tests/OrderFlow.Tests.csproj -c Release --nologo
fi

echo "==> Publishing API"
PUBLISH_DIR="$(mktemp -d)"
trap 'rm -rf "$PUBLISH_DIR" "${PUBLISH_DIR}.zip"' EXIT
dotnet publish src/OrderFlow.Api/OrderFlow.Api.csproj -c Release -o "${PUBLISH_DIR}/app" /p:UseAppHost=false --nologo
(cd "${PUBLISH_DIR}/app" && zip -rq "${PUBLISH_DIR}.zip" .)

WEBAPP_NAME="$(az webapp list --resource-group "$RESOURCE_GROUP" --query "[?starts_with(name, 'app-orderflow-')].name | [0]" -o tsv)"
[ -n "$WEBAPP_NAME" ] || { echo "No App Service named app-orderflow-* found in resource group ${RESOURCE_GROUP}" >&2; exit 1; }
STAGING_URL="https://${WEBAPP_NAME}-staging.azurewebsites.net"
PRODUCTION_URL="https://${WEBAPP_NAME}.azurewebsites.net"

echo "==> Deploying to the staging slot of ${WEBAPP_NAME}"
az webapp deploy \
  --resource-group "$RESOURCE_GROUP" \
  --name "$WEBAPP_NAME" \
  --slot staging \
  --src-path "${PUBLISH_DIR}.zip" \
  --type zip \
  --output none

echo "==> Smoke testing ${STAGING_URL}"
BASE_URL="$STAGING_URL" bash "${SCRIPT_DIR}/smoke-test.sh"

if [ "$SWAP" = true ]; then
  echo "==> Swapping the staging slot into production"
  az webapp deployment slot swap \
    --resource-group "$RESOURCE_GROUP" \
    --name "$WEBAPP_NAME" \
    --slot staging \
    --target-slot production \
    --output none

  echo "==> Verifying production at ${PRODUCTION_URL}"
  if ! BASE_URL="$PRODUCTION_URL" bash "${SCRIPT_DIR}/smoke-test.sh"; then
    echo "Production verification failed; swapping back to the previous build." >&2
    az webapp deployment slot swap \
      --resource-group "$RESOURCE_GROUP" \
      --name "$WEBAPP_NAME" \
      --slot staging \
      --target-slot production \
      --output none
    exit 1
  fi
  echo "Production now serves the new build."
else
  echo "Staging slot updated. Re-run with --swap to promote this build to production."
fi
