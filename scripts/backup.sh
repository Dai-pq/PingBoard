#!/usr/bin/env bash
set -euo pipefail

BACKUP_DIR="${BACKUP_DIR:-/backup}"
DB_CONTAINER="${DB_CONTAINER:-pingboard-db}"
DB_USER="${POSTGRES_USER:-pingboard}"
DB_NAME="${POSTGRES_DB:-pingboard}"
RETENTION_DAYS="${RETENTION_DAYS:-14}"

mkdir -p "$BACKUP_DIR"
STAMP="$(date +%F_%H%M%S)"
OUT_FILE="${BACKUP_DIR}/pingboard_${STAMP}.dump"

echo "[PingBoard Backup] Dumping ${DB_NAME} from ${DB_CONTAINER} -> ${OUT_FILE}..."
docker exec "$DB_CONTAINER" pg_dump -U "$DB_USER" -Fc "$DB_NAME" > "$OUT_FILE"

echo "[PingBoard Backup] Pruning backups older than ${RETENTION_DAYS} days..."
find "$BACKUP_DIR" -name 'pingboard_*.dump' -mtime +"$RETENTION_DAYS" -delete

echo "[PingBoard Backup] Done: $(du -h "$OUT_FILE" | awk '{print $1}')"
