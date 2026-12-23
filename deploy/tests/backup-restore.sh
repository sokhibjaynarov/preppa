#!/usr/bin/env bash
# SPEC "Qabul mezonlari": the backup is encrypted and the database can be restored from it. Against a running stack:
#   1. a throwaway age key pair (age-keygen from the API image; the identity stays in a temporary directory)
#   2. `backup` (the deploy command, the same code as NightlyBackup) with only the recipient
#   3. the file is age-encrypted (header, no plaintext table name)
#   4. decrypt with the identity, pg_restore into a fresh PostgreSQL 18 container
#   5. the restored database has the same tables, the same migrations and the same row counts in a few tables
# Usage: deploy/tests/backup-restore.sh <api image> <compose command…>
#   e.g. deploy/tests/backup-restore.sh preppa-api:local docker compose -f deploy/docker-compose.yml
set -euo pipefail

image="$1"
shift
compose=("$@")
work="$(mktemp -d)"
restore="preppa-restore-check-$$"
cleanup() {
  docker rm --force --volumes "$restore" >/dev/null 2>&1 || true
  docker run --rm -v "$work:/work" --entrypoint sh "$image" -c 'rm -rf /work/*' >/dev/null 2>&1 || true
  rm -rf "$work"
}
trap cleanup EXIT
chmod 777 "$work"
mkdir -m 777 "$work/backups"

as_api() { docker run --rm -v "$work:/work" --entrypoint "$1" "$image" "${@:2}"; }

# 1. Key pair.
as_api age-keygen -o /work/identity.txt 2>/dev/null
recipient="$(as_api age-keygen -y /work/identity.txt)"
echo "recipient $recipient"

# 2. Backup through the deploy command, only the recipient on the "server".
"${compose[@]}" run --rm -T --no-deps \
  -e "Backup__AgeRecipient=$recipient" -e Backup__Directory=/backups -v "$work/backups:/backups" \
  api backup --label ci-restore-check
file="$(cd "$work/backups" && ls preppa-predeploy-*-ci-restore-check.dump.age)"
echo "backup $file ($(stat -c %s "$work/backups/$file") bytes, mode $(stat -c %a "$work/backups/$file"))"
test "$(stat -c %a "$work/backups/$file")" = 640

# 3. Encrypted.
# (Mode 640, owned by the API's user: read inside its image.)
as_api sh -c "head -c 21 '/work/backups/$file' | grep -q '^age-encryption.org/v1'" || { echo "not an age file" >&2; exit 1; }
if as_api grep -q --text 'message_templates' "/work/backups/$file"; then echo "plaintext in the backup" >&2; exit 1; fi

# 4. Decrypt and restore into a fresh database.
as_api age --decrypt --identity /work/identity.txt --output /work/restore.dump "/work/backups/$file"
docker run --detach --name "$restore" -e POSTGRES_PASSWORD=restore -e POSTGRES_DB=restored \
  -e POSTGRES_INITDB_ARGS="--encoding=UTF8 --locale-provider=icu --icu-locale=und" \
  -v "$work:/work:ro" postgres:18.7-trixie >/dev/null
for _ in $(seq 1 30); do
  docker exec "$restore" pg_isready --host=127.0.0.1 --username=postgres --dbname=restored >/dev/null 2>&1 && break
  sleep 1
done
docker exec "$restore" pg_restore --username=postgres --dbname=restored --no-owner --no-privileges --exit-on-error /work/restore.dump

# 5. Same tables, same migrations, same rows.
in_source() { "${compose[@]}" exec -T postgres sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -At' <<<"$1"; }
in_restored() { docker exec -i "$restore" psql -U postgres -d restored -At <<<"$1"; }
same() { # <what> <query>
  local source restored
  source="$(in_source "$2")"
  restored="$(in_restored "$2")"
  echo "source:   $1: $source"
  echo "restored: $1: $restored"
  test -n "$source" && test "$source" = "$restored"
}
same "tables" "select count(*) || ' ' || md5(string_agg(oid::regclass::text, ' ' order by oid::regclass::text collate \"C\"))
  from pg_class where relkind in ('r', 'm') and relnamespace::regnamespace::text in ('public', 'hangfire')"
same "migrations" 'select count(*) || '"'"' '"'"' || max(migration_id) from "__EFMigrationsHistory"'
same "texts, settings" "select (select count(*) from message_templates) || ' ' || (select count(*) from settings)"
echo "backup restores ok"
