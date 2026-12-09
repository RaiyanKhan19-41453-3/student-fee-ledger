#!/usr/bin/env bash
# Dump the ledger database to a compressed custom-format file.
# Usage: scripts/backup.sh   (BACKUP_DIR can override the destination)
# The dump is written to a temp file, verified readable with pg_restore --list,
# and only then moved into place - a failed backup never leaves a plausible-
# looking but corrupt .dump behind.
set -euo pipefail
cd "$(dirname "$0")/.."

OUT_DIR="${BACKUP_DIR:-backups}"
STAMP="$(date -u +%Y%m%dT%H%M%SZ)"
FILE="$OUT_DIR/ledger-$STAMP.dump"
TMP="$FILE.tmp"
mkdir -p "$OUT_DIR"

if ! docker compose exec -T db pg_dump -U postgres -d ledger -Fc > "$TMP"; then
  echo "pg_dump failed; backup aborted (temp file removed)" >&2
  rm -f "$TMP"
  exit 1
fi
if ! docker compose exec -T db pg_restore --list < "$TMP" > /dev/null; then
  echo "Dump verification failed (pg_restore --list); backup aborted" >&2
  rm -f "$TMP"
  exit 1
fi
mv "$TMP" "$FILE"
echo "Backup written and verified: $FILE"
