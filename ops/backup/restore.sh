#!/bin/sh
# Restore a backup into the running compose database.
#   ./ops/backup/restore.sh backups/daily/playhub-20261204T030000Z.dump
# WARNING: replaces the current database contents. Stop the app first:
#   docker compose stop app
set -eu
file="${1:?usage: restore.sh <backup.dump>}"
[ -f "$file" ] || { echo "No such file: $file"; exit 1; }
. ./.env
echo "Restoring $file into database '$POSTGRES_DB'..."
docker compose exec -T db pg_restore --clean --if-exists --no-owner -U "$POSTGRES_USER" -d "$POSTGRES_DB" < "$file"
echo "Done. Start the app again: docker compose start app"
