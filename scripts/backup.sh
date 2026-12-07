#!/usr/bin/env bash
# Dump the ledger database to a compressed custom-format file.
# Usage: scripts/backup.sh   (BACKUP_DIR can override the destination)
set -euo pipefail
cd "$(dirname "$0")/.."

OUT_DIR="${BACKUP_DIR:-backups}"
STAMP="$(date -u +%Y%m%dT%H%M%SZ)"
FILE="$OUT_DIR/ledger-$STAMP.dump"
mkdir -p "$OUT_DIR"

docker compose exec -T db pg_dump -U postgres -d ledger -Fc > "$FILE"
echo "Backup written: $FILE"
