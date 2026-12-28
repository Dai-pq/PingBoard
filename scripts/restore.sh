#!/usr/bin/env bash
set -euo pipefail

if [ $# -lt 1 ]; then
    echo "Usage: $0 <path-to-backup.dump>" >&2
    exit 1
fi

DUMP_FILE="$1"
DB_CONTAINER="${DB_CONTAINER:-pingboard-db}"
DB_USER="${POSTGRES_USER:-pingboard}"
DB_NAME="${POSTGRES_DB:-pingboard}"

if [ ! -f "$DUMP_FILE" ]; then
    echo "Backup file not found: $DUMP_FILE" >&2
    exit 1
fi

echo "[PingBoard Restore] Stopping app container..."
docker compose stop app

echo "[PingBoard Restore] Restoring ${DUMP_FILE} into ${DB_NAME}..."
docker exec -i "$DB_CONTAINER" pg_restore -U "$DB_USER" -d "$DB_NAME" --clean --if-exists < "$DUMP_FILE"

echo "[PingBoard Restore] Starting app container..."
docker compose start app

echo "[PingBoard Restore] Verifying /health/ready..."
sleep 5
docker exec pingboard-app wget -qO- http://127.0.0.1:8080/health/ready
echo ""
echo "[PingBoard Restore] Completed successfully."
