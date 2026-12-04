#!/bin/sh
# Nightly logical backup of the PlayHub database with daily + weekly rotation.
# Runs inside the postgres image (has pg_dump). Files land in ./backups on the host.
set -eu
mkdir -p /backups/daily /backups/weekly

run_backup() {
  stamp=$(date -u +%Y%m%dT%H%M%SZ)
  file="/backups/daily/playhub-$stamp.dump"
  echo "[backup] starting $file"
  if ! pg_dump --format=custom --no-owner --file="$file.tmp"; then
    rm -f "$file.tmp"; echo "[backup] FAILED: pg_dump error"; return 1
  fi
  # Sanity check: the archive must be readable by pg_restore, otherwise it is not kept.
  if ! pg_restore --list "$file.tmp" > /dev/null; then
    rm -f "$file.tmp"; echo "[backup] FAILED: archive unreadable"; return 1
  fi
  mv "$file.tmp" "$file"
  echo "[backup] done $file ($(du -h "$file" | cut -f1))"
  if [ "$(date -u +%u)" = "7" ]; then cp "$file" /backups/weekly/; fi
  # Rotation: keep the newest N files of each kind.
  ls -1t /backups/daily/*.dump 2>/dev/null | tail -n +$((BACKUP_KEEP_DAILY + 1)) | xargs -r rm -f
  ls -1t /backups/weekly/*.dump 2>/dev/null | tail -n +$((BACKUP_KEEP_WEEKLY + 1)) | xargs -r rm -f
}

run_backup || echo "[backup] initial backup FAILED"
while true; do
  now=$(date -u +%s)
  next=$(date -u -d "@$(( (now / 86400 + 1) * 86400 + BACKUP_HOUR_UTC * 3600 ))" +%s 2>/dev/null || echo $((now + 86400)))
  [ "$next" -le "$now" ] && next=$((next + 86400))
  sleep $((next - now))
  run_backup || echo "[backup] FAILED at $(date -u)"
done
