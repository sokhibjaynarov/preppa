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

config() { # <file> <compose options…>
  local file="$1"
  shift
  IMAGE_TAG=0123456789abcdef0123456789abcdef01234567 docker compose -p preppa --env-file "$work/.env" \
    -f "$repo/deploy/prod/docker-compose.yml" "$@" config --format json >"$work/$file"
}
config config.json
config commands.json --profile commands
printf '%s\n' POSTGRES_APP_PASSWORD=ci-restricted PRIVACY_URL=https://example.invalid/privacy/ \
  'STORE_HOSTS=*.example.invalid' STORE_HOST_SUFFIX=.example.invalid >>"$work/.env"
config restricted.json --profile commands

python3 -I - "$work/config.json" "$work/commands.json" "$work/restricted.json" <<'PY'
import json, sys
c = json.load(open(sys.argv[1]))
s = c["services"]
# `commands` (the deploy's backup and migrate) is there on request only: `up` does not start it.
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
assert (env["Wlcm__Environment"], env["Wlcm__SandboxCookIds"]) == ("Production", ""), "test payment keys are for nobody by default"
assert env["Telegram__PrivacyUrl"] == "", "the bot links to the privacy policy before the page is there"
assert env["Store__HostSuffix"] == "", "cooks' sites are on before their hosts are there"
assert s["caddy"]["environment"]["STORE_HOSTS"] == "*.shop.localhost"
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
    "idle_in_transaction_session_timeout": "2min",
    "shared_preload_libraries": "pg_stat_statements",
    "log_min_duration_statement": "500",
    # Values and error details carry names and phones: neither may reach the log (deploy/tests/prod-postgres.sh).
    "log_parameter_max_length": "0",
    "log_error_verbosity": "terse",
}, settings

# API 16 + Hangfire 8 + a one-off command 2 + its pg_dump 1 + superuser_reserved_connections 3 + a psql 1.
assert 16 + 8 + 2 + 1 + 3 + 1 <= int(settings["max_connections"])


def login(service):
    # As Npgsql reads it: of a key given twice the last one counts.
    parts = dict(part.split("=", 1) for part in service["environment"]["ConnectionStrings__Postgres"].split(";"))
    return parts["Username"], parts["Password"]


# Who logs in to the database: the owner everywhere, until POSTGRES_APP_PASSWORD is set; then the API has the restricted
# role's login and nothing of the owner's, and only the deploy's commands stay the owner.
owner = ("preppa", "ci-password")
before, after = (json.load(open(path))["services"] for path in sys.argv[2:4])
assert login(before["api"]) == login(before["commands"]) == owner, "without POSTGRES_APP_PASSWORD"
assert before["commands"]["environment"]["Database__AppPassword"] == ""
assert login(after["api"]) == ("preppa_app", "ci-restricted"), "the API's restricted login"
assert "ci-password" not in json.dumps(after["api"]), "the API still has the owner's password"
assert login(after["commands"]) == owner and after["commands"]["environment"]["Database__AppPassword"] == "ci-restricted"
assert after["commands"]["image"] == after["api"]["image"]
assert after["api"]["environment"]["Telegram__PrivacyUrl"] == "https://example.invalid/privacy/", "PRIVACY_URL"
assert (after["api"]["environment"]["Store__HostSuffix"], after["caddy"]["environment"]["STORE_HOSTS"]) == (".example.invalid", "*.example.invalid"), "cooks' sites"
different = {key for key in after["commands"]["environment"] if after["commands"]["environment"][key] != after["api"]["environment"].get(key)}
assert different == {"ConnectionStrings__Postgres", "Database__AppPassword"}, different
print("production compose file ok")
PY
