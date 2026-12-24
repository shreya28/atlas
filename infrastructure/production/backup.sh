#!/usr/bin/env bash
# Runs in the backup container. One backup is one encrypted file holding the database and the uploaded files.
#   loop          a backup every day at BACKUP_HOUR_UTC
#   run           a backup now
#   check FILE    restores the database from FILE beside the real one, counts, and removes it again
#   restore FILE  puts FILE in place of the current data, which is kept beside it
# "check" and "restore" read the private key from standard input, so that it need not stay on the server.
set -euo pipefail
umask 077
folder=/backups
recipient=/run/secrets/backup-recipient.txt

work=
# Also when something fails: unpacked data must not be left lying about.
clean() { rm -f /dev/shm/key; [ -z "$work" ] || rm -rf "$work"; }
trap clean EXIT

sql() { psql -X -v ON_ERROR_STOP=1 -qAt "$@"; }

run() {
  local name
  name="atlas-$(date -u +%Y%m%dT%H%M%SZ).tar.age"
  work=$(mktemp -d "$folder/.unfinished-XXXXXX")
  # The database first: a file it names was then there already, and is copied next.
  pg_dump -d atlas -Fc --no-owner --no-privileges -f "$work/database.dump"
  pg_restore --list "$work/database.dump" > /dev/null
  # Files being written or deleted right now make tar say 1, which is no failure.
  tar -C / --exclude='*.part' --exclude='files/.*' -cf "$work/files.tar" files || [ $? -eq 1 ]
  tar -C "$work" -c database.dump files.tar | age -R "$recipient" -o "$work/$name"
  # The operator, who owns the folder, has to be able to copy it.
  chown --reference="$folder" "$work/$name"
  sync "$work/$name"
  mv "$work/$name" "$folder/$name"
  find "$folder" -maxdepth 1 -name 'atlas-*.tar.age' -mtime "+$BACKUP_KEEP_DAYS" -delete
  {
    echo "atlas_backup_last_success_timestamp_seconds $(date +%s)"
    echo "atlas_backup_size_bytes $(stat -c %s "$folder/$name")"
  } > /metrics/backup.prom.new
  chmod 644 /metrics/backup.prom.new
  mv /metrics/backup.prom.new /metrics/backup.prom
  echo "Backup made: $name ($(du -h "$folder/$name" | cut -f1))"
}

unpack() { # FILE FOLDER
  [[ "$1" =~ ^atlas-[0-9TZ]+\.tar\.age$ && -f "$folder/$1" ]] || { echo "No such backup: $1" >&2; exit 2; }
  # Into memory only, never onto the disk.
  local key=/dev/shm/key
  cat > "$key"
  age -d -i "$key" "$folder/$1" | tar -C "$2" -x
  rm -f "$key"
}

load() { # DUMP DATABASE
  dropdb --if-exists --force "$2" 2> /dev/null
  createdb -T template0 "$2"
  pg_restore --exit-on-error --no-owner --no-privileges -d "$2" "$1"
}

check() {
  work=$(mktemp -d "$folder/.unfinished-XXXXXX")
  unpack "$1" "$work"
  load "$work/database.dump" atlas_check
  echo "Backup $1 can be restored: $(sql -d atlas_check -c 'SELECT count(*) FROM identity.users') accounts, $(tar -tf "$work/files.tar" | grep -vc '/$' || true) files"
  dropdb --force atlas_check
}

restore() {
  local stamp
  stamp=$(date -u +%Y%m%d%H%M%S)
  work=$(mktemp -d "$folder/.unfinished-XXXXXX")
  unpack "$1" "$work"
  # Everything that can go wrong goes wrong here, before the current data is touched.
  load "$work/database.dump" atlas_restore
  mkdir "/files/.restore-$stamp"
  tar -C "/files/.restore-$stamp" --strip-components=1 -xf "$work/files.tar"
  sql -d postgres -c "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = 'atlas'" > /dev/null
  sql -d postgres -c "ALTER DATABASE atlas RENAME TO atlas_before_$stamp"
  sql -d postgres -c 'ALTER DATABASE atlas_restore RENAME TO atlas'
  mkdir "/files/.before-$stamp"
  find /files -mindepth 1 -maxdepth 1 ! -name '.*' -exec mv -t "/files/.before-$stamp" {} +
  find "/files/.restore-$stamp" -mindepth 1 -maxdepth 1 -exec mv -t /files {} +
  rmdir "/files/.restore-$stamp"
  echo "Restored $1. What was there before is kept as database atlas_before_$stamp and folder .before-$stamp."
}

loop() {
  while true; do
    now=$(date +%s)
    next=$(date -u -d "today ${BACKUP_HOUR_UTC}:00" +%s)
    [ "$next" -gt "$now" ] || next=$((next + 86400))
    echo "Next backup: $(date -u -d "@$next" '+%Y-%m-%d %H:%M') UTC"
    sleep $((next - now))
    # On its own, so that a failure stops this backup and not the ones after it.
    "$0" run || echo "BACKUP FAILED" >&2
  done
}

case "${1:-}" in
  loop | run) "$1" ;;
  check | restore) "$1" "${2:?which backup?}" ;;
  *) echo "usage: backup loop|run|check FILE|restore FILE" >&2; exit 2 ;;
esac
