#!/usr/bin/env bash
# Starts PostgreSQL exactly as deploy/prod/docker-compose.yml describes it (a fresh volume, a project of its own) and
# checks what only a running server shows: it starts with these settings, slow and failed statements are logged without
# the values bound to them (names, phones), and pg_stat_statements answers.
# Usage: deploy/tests/prod-postgres.sh
set -euo pipefail

repo="$(cd "$(dirname "$0")/../.." && pwd)"
work="$(mktemp -d)"
project="preppa-postgres-check-$$"

cat >"$work/.env" <<'ENV'
POSTGRES_DB=preppa
POSTGRES_USER=preppa
POSTGRES_PASSWORD=ci-password
TELEGRAM_TOKEN_ENCRYPTION_KEY=ci
TELEGRAM_PLATFORM_BOT_TOKEN=123:ci
JWT_SIGNING_KEY=ci
BACKUP_AGE_RECIPIENT=age1ql3z7hjy54pw3hyww5ayyfg7zqgvc7w3j2elw8zmrj2kg5sfn9aqmcac8p
API_DOMAIN=api.example.invalid
APP_DOMAIN=app.example.invalid
ADMIN_DOMAIN=admin.example.invalid
LANDING_DOMAIN=example.invalid
CLOUDFLARE_TUNNEL_TOKEN=ci
ENV

compose() {
  IMAGE_TAG=0123456789abcdef0123456789abcdef01234567 docker compose -p "$project" --env-file "$work/.env" \
    -f "$repo/deploy/prod/docker-compose.yml" "$@"
}
cleanup() {
  compose down --volumes >/dev/null 2>&1 || true
  rm -rf "$work"
}
trap cleanup EXIT

psql() { compose exec -T postgres sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -At "$@"' psql "$@"; }

failures=0
check() { # <what> <command…>
  if "${@:2}" >/dev/null 2>&1; then echo "ok   $1"; else echo "FAIL $1" >&2; failures=$((failures + 1)); fi
}
absent() { ! grep -q -- "$1" "$2"; }

compose up -d --wait --wait-timeout 120 postgres >/dev/null
echo "PostgreSQL started with the production settings"

# psql's \bind sends the values apart from the statement, as the API does.
phone=+998901234567
name=Nilufar
psql -v ON_ERROR_STOP=1 >/dev/null <<SQL
CREATE TABLE check_people (phone text UNIQUE, name text);
INSERT INTO check_people VALUES (\$1, \$2) \\bind '$phone' '$name' \\g
SELECT pg_sleep(0.6), * FROM check_people WHERE phone = \$1 AND name = \$2 \\bind '$phone' '$name' \\g
SQL
psql >/dev/null 2>"$work/refused.txt" <<SQL || true
INSERT INTO check_people VALUES (\$1, \$2) \\bind '$phone' '$name' \\g
SQL
compose logs --no-log-prefix postgres >"$work/log.txt" 2>&1

check "a duplicate is refused (the check below needs the error)" grep -q "$phone" "$work/refused.txt"
check "a slow statement is in the log" grep -Eq 'duration: [0-9.]+ ms .*SELECT pg_sleep\(0\.6\), \* FROM check_people WHERE phone = \$1' "$work/log.txt"
check "a failed statement is in the log" grep -q 'duplicate key value violates unique constraint "check_people_phone_key"' "$work/log.txt"
check "the values are not: phone" absent "$phone" "$work/log.txt"
check "the values are not: name" absent "$name" "$work/log.txt"

# `migrate` creates the extension; it answers only when the server was started with its library.
psql -c 'CREATE EXTENSION IF NOT EXISTS pg_stat_statements' >/dev/null
psql -c 'SELECT count(*) FROM check_people' >/dev/null
psql -c 'SELECT query FROM pg_stat_statements' >"$work/statements.txt" 2>&1 || true
check "pg_stat_statements counts the queries" grep -Fq 'SELECT count(*) FROM check_people' "$work/statements.txt"
check "pg_stat_statements holds no values" absent "$phone" "$work/statements.txt"

if [ "$failures" -gt 0 ]; then
  echo "$failures check(s) failed" >&2
  exit 1
fi
echo "production PostgreSQL ok"
