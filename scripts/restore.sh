#!/usr/bin/env bash
# Restore a backup produced by scripts/backup.sh.
# Usage: scripts/restore.sh backups/ledger-<timestamp>.dump
# The dump is verified readable BEFORE the backend is stopped, so a corrupt
# file can never take the service down by itself. If the restore itself fails
# part-way, the backend is restarted (the trap below) and the script exits
# non-zero - treat any partial restore as an incident, not a success.
set -euo pipefail
cd "$(dirname "$0")/.."

FILE="${1:?usage: scripts/restore.sh <backup.dump>}"
[ -f "$FILE" ] || { echo "No such file: $FILE" >&2; exit 1; }

echo "Verifying dump readability (pg_restore --list) before touching anything..."
if ! docker compose exec -T db pg_restore --list < "$FILE" > /dev/null; then
  echo "Dump is unreadable/corrupt; aborting before stopping the backend" >&2
  exit 1
fi

echo "Stopping the backend so nothing writes during the restore..."
docker compose stop backend
trap 'echo "Restore FAILED - restarting backend; database may be partially restored, investigate before reopening traffic" >&2; docker compose start backend' ERR

docker compose exec -T db pg_restore -U postgres -d ledger --clean --if-exists --exit-on-error < "$FILE"

trap - ERR
docker compose start backend
echo "Restored from $FILE"
