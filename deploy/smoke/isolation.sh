#!/usr/bin/env bash
# What the containers of a running stack can do: no Linux capabilities (Caddy: the one for ports 80 and 443), no way to
# gain any, a read-only root, and no road from Caddy to the database.
# Usage: deploy/smoke/isolation.sh <compose command…>, e.g. deploy/smoke/isolation.sh docker compose -f deploy/docker-compose.yml
set -euo pipefail

compose=("$@")
failures=0
check() { # <what> <expected> <actual>
  if [ "$2" = "$3" ]; then echo "ok   $1"; else echo "FAIL $1: $3 (expected $2)" >&2; failures=$((failures + 1)); fi
}
inside() { "${compose[@]}" exec -T "$1" sh -c "$2"; }
process() { inside "$1" "sed -n 's/^$2:[[:space:]]*//p' /proc/1/status"; }

for service in postgres api caddy; do
  capabilities=0000000000000000
  [ "$service" != caddy ] || capabilities=0000000000000400 # CAP_NET_BIND_SERVICE
  check "$service: capabilities it has" "$capabilities" "$(process "$service" CapEff)"
  check "$service: capabilities it can get" "$capabilities" "$(process "$service" CapBnd)"
  check "$service: no new privileges" 1 "$(process "$service" NoNewPrivs)"
  check "$service: read-only root" ro "$(inside "$service" "awk '\$2 == \"/\" { print substr(\$4, 1, 2) }' /proc/mounts")"
done

reaches() { inside caddy "nc -z -w 3 $1 $2 >/dev/null 2>&1 && echo yes || echo no"; }
check "Caddy reaches the API" yes "$(reaches api 8080)"
check "Caddy does not reach the database" no "$(reaches postgres 5432)"

if [ "$failures" -gt 0 ]; then
  echo "$failures check(s) failed" >&2
  exit 1
fi
echo "isolation ok"
