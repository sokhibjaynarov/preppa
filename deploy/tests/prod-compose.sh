#!/usr/bin/env bash
# Checks deploy/prod/docker-compose.yml against SPEC "Qabul mezonlari" → "Production deploy" (CI compose job):
# no published port, the memory limits, workstation GC, the PostgreSQL settings, the connection pools and no build.
# Usage: deploy/tests/prod-compose.sh
set -euo pipefail

repo="$(cd "$(dirname "$0")/../.." && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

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
R2_BACKUP_BUCKET=preppa-backups
ENV

IMAGE_TAG=0123456789abcdef0123456789abcdef01234567 docker compose -p preppa --env-file "$work/.env" \
  -f "$repo/deploy/prod/docker-compose.yml" config --format json >"$work/config.json"

python3 -I - "$work/config.json" <<'PY'
import json, sys
c = json.load(open(sys.argv[1]))
s = c["services"]
assert set(s) == {"postgres", "api", "caddy", "cloudflared"}, sorted(s)

opened = {name: svc["ports"] for name, svc in s.items() if svc.get("ports")}
assert not opened, f"published ports: {opened}"
built = [name for name, svc in s.items() if "build" in svc]
assert not built, f"built on the server: {built}"

mib = 1024 * 1024
limits = {name: int(svc.get("mem_limit", 0)) // mib for name, svc in s.items()}
assert limits == {"api": 700, "postgres": 600, "caddy": 128, "cloudflared": 128}, limits

sha = "0123456789abcdef0123456789abcdef01234567"
assert s["api"]["image"] == f"ghcr.io/sokhibjaynarov/preppa-api:{sha}", s["api"]["image"]
assert s["caddy"]["image"] == f"ghcr.io/sokhibjaynarov/preppa-caddy:{sha}", s["caddy"]["image"]

env = s["api"]["environment"]
assert env["DOTNET_gcServer"] == "0"
assert env["Database__ApplyMigrationsOnStartup"] == "false"
assert env["ConnectionStrings__Postgres"].endswith(";Options=-c statement_timeout=60s;Maximum Pool Size=16"), "API connections"
assert env["Jobs__MaxPoolSize"] == "8"
assert env["Monitoring__Resources__Enabled"] == "true"
assert env["Backup__AgeRecipient"].startswith("age1")
assert env["Backup__Offsite__Bucket"] == "preppa-backups", "off-site backups bucket"
assert s["caddy"]["environment"]["SITE_PREFIX"] == "http://"
assert s["caddy"]["environment"]["LANDING_INDEXABLE"] == "true", "the production landing page must stay in search engines"

cmd = s["postgres"]["command"]
settings = dict(cmd[i + 1].split("=", 1) for i in range(1, len(cmd), 2) if cmd[i] == "-c")
assert settings == {
    "shared_buffers": "256MB",
    "effective_cache_size": "768MB",
    "work_mem": "4MB",
    "maintenance_work_mem": "64MB",
    "max_connections": "40",
    "idle_in_transaction_session_timeout": "10min",
    "shared_preload_libraries": "pg_stat_statements",
    "log_min_duration_statement": "500",
    # Values and error details carry names and phones: neither may reach the log (deploy/tests/prod-postgres.sh).
    "log_parameter_max_length": "0",
    "log_error_verbosity": "terse",
}, settings

# API 16 + Hangfire 8 + a one-off command 2 + its pg_dump 1 + superuser_reserved_connections 3 + a psql 1.
assert 16 + 8 + 2 + 1 + 3 + 1 <= int(settings["max_connections"])
print("production compose file ok")
PY
