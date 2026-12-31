#!/usr/bin/env bash
# Prepare the local development environment for the OrderFlow API.
# - checks the required tools (.NET 8 SDK, Docker with Compose v2)
# - creates .env from .env.example when missing (local placeholder values only)
# - starts the SQL Server container (and the Redis container with --with-redis)
# - waits until SQL Server accepts connections, then prints the next commands
#
# Usage: scripts/setup-local.sh [--with-redis]
set -euo pipefail

usage() {
  sed -n '2,10p' "$0"
  exit 0
}

WITH_REDIS=false
while [ $# -gt 0 ]; do
  case "$1" in
    --with-redis) WITH_REDIS=true ;;
    -h|--help) usage ;;
    *) echo "Unknown option: $1" >&2; exit 1 ;;
  esac
  shift
done

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT_DIR="$(cd "${SCRIPT_DIR}/.." && pwd)"
cd "$ROOT_DIR"

command -v dotnet >/dev/null 2>&1 || { echo "Missing .NET SDK 8: https://dotnet.microsoft.com/download/dotnet/8.0" >&2; exit 2; }
dotnet --list-sdks | grep -q '^8\.' || { echo "The .NET 8 SDK is required (dotnet --list-sdks shows no 8.x)." >&2; exit 2; }
command -v docker >/dev/null 2>&1 || { echo "Missing Docker Desktop or Docker Engine." >&2; exit 2; }
docker compose version >/dev/null 2>&1 || { echo "Docker Compose v2 is required (docker compose version failed)." >&2; exit 2; }

if [ ! -f .env ]; then
  cp .env.example .env
  echo "Created .env from .env.example (local placeholder values only; .env is git-ignored)."
else
  echo ".env already exists; keeping it."
fi

SQL_SA_PASSWORD_LOCAL="$(grep '^SQL_SA_PASSWORD=' .env | cut -d= -f2-)"

echo "==> Starting the SQL Server container"
if [ "$WITH_REDIS" = true ]; then
  docker compose --profile redis up -d sql cache
else
  docker compose up -d sql
fi

echo "==> Waiting for SQL Server to accept connections (up to 60 seconds)"
sql_ready=false
for attempt in $(seq 1 30); do
  if docker compose exec -T sql /opt/mssql-tools18/bin/sqlcmd \
      -S localhost -U sa -P "${SQL_SA_PASSWORD_LOCAL}" -C -Q 'SELECT 1' -b -o /dev/null >/dev/null 2>&1; then
    sql_ready=true
    break
  fi
  sleep 2
done
if [ "$sql_ready" != true ]; then
  echo "SQL Server did not become ready in time. Inspect logs with: docker compose logs sql" >&2
  exit 1
fi
echo "SQL Server is ready."

cat <<'EOF'

Next steps:
  dotnet run --project src/OrderFlow.Api
    API base:   http://localhost:5190
    Swagger UI: http://localhost:5190/swagger
    Health:     http://localhost:5190/health/ready

  dotnet test tests/OrderFlow.Tests/OrderFlow.Tests.csproj

Demo accounts are seeded in Development (see the Seed section of appsettings.Development.json):
  usernames: admin (Administrator), manager (Manager), customer1 (Customer)
EOF
if [ "$WITH_REDIS" = true ]; then
  echo "Redis is running: set Cache__RedisEnabled=true (already set in docker-compose for the api service)."
fi
