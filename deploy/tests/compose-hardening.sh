#!/usr/bin/env bash
# Every compose combination (production, the local stack, the test server): each service runs without Linux
# capabilities (Caddy keeps the one for ports 80 and 443), cannot gain any, on a read-only root, and only the API and
# the deploy commands share a network with the database. What the running containers can do: deploy/smoke/isolation.sh.
# Usage: deploy/tests/compose-hardening.sh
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
ENV

config() { # <name> <compose file…>
  local name="$1" file
  local files=()
  shift
  for file in "$@"; do files+=(-f "$repo/deploy/$file"); done
  # --profile "*": the services that only run on request count too.
  IMAGE_TAG=0123456789abcdef0123456789abcdef01234567 docker compose --env-file "$work/.env" "${files[@]}" --profile "*" \
    config --format json >"$work/$name.json"
}
config production prod/docker-compose.yml
config local docker-compose.yml
config test-server docker-compose.yml docker-compose.tunnel.yml

python3 -I - "$work"/*.json <<'PY'
import json, os, sys

failures = 0
for path in sys.argv[1:]:
    name = os.path.basename(path)[:-5]
    services = json.load(open(path))["services"]
    problems = []
    for service, s in services.items():
        if s.get("cap_drop") != ["ALL"]:
            problems.append(f"{service}: cap_drop {s.get('cap_drop')}")
        if (s.get("cap_add") or []) != (["NET_BIND_SERVICE"] if service == "caddy" else []):
            problems.append(f"{service}: cap_add {s.get('cap_add')}")
        if "no-new-privileges:true" not in (s.get("security_opt") or []):
            problems.append(f"{service}: can gain privileges")
        if s.get("read_only") is not True:
            problems.append(f"{service}: writable root")
        if s.get("privileged") or s.get("pid") or s.get("network_mode"):
            problems.append(f"{service}: shares something of the host")
        for volume in s.get("volumes") or []:
            if "docker.sock" in volume["source"]:
                problems.append(f"{service}: the Docker socket")
    database = set(services["postgres"]["networks"])
    near = {service for service, s in services.items() if database & set(s["networks"])}
    if near - {"commands"} != {"postgres", "api"}:
        problems.append(f"on the database's network: {sorted(near)}")
    for problem in problems:
        print(f"FAIL {name}: {problem}", file=sys.stderr)
    failures += len(problems)
    if not problems:
        print(f"ok   {name}: {', '.join(sorted(services))}")
sys.exit(1 if failures else 0)
PY
echo "compose hardening ok"
