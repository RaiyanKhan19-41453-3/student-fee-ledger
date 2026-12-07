#!/usr/bin/env bash
# Restore a backup produced by scripts/backup.sh.
# Usage: scripts/restore.sh backups/ledger-<timestamp>.dump
set -euo pipefail
cd "$(dirname "$0")/.."

FILE="${1:?usage: scripts/restore.sh <backup.dump>}"
[ -f "$FILE" ] || { echo "No such file: $FILE" >&2; exit 1; }

echo "Stopping the backend so nothing writes during the restore..."
docker compose stop backend

docker compose exec -T db pg_restore -U postgres -d ledger --clean --if-exists < "$FILE"

docker compose start backend
echo "Restored from $FILE"
