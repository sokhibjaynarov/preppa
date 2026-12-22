#!/usr/bin/env bash
# Caddy's own rules on the built image, with a stub in place of the API (CI compose job):
#   - only files that exist are cached for a year; a missing one is a 404 nobody may keep
# Two Caddys run side by side with the environment their compose files give them: "prod" (deploy/prod/docker-compose.yml)
# and "test" (deploy/docker-compose.yml + the tunnel file, the test server). Both speak plain HTTP, as behind the tunnel,
# on free loopback ports.
# Usage: deploy/tests/caddy.sh <caddy image built from deploy/caddy/Dockerfile>
set -euo pipefail

image="$1"
repo="$(cd "$(dirname "$0")/../.." && pwd)"
work="$(mktemp -d)"
name="preppa-caddy-test-$$"
failures=0

cleanup() {
  status=$?
  if [ "$status" -ne 0 ]; then
    for container in "$name-prod" "$name-test"; do docker logs "$container" 2>&1 | tail -n 20 || true; done
  fi
  docker rm --force "$name-api" "$name-prod" "$name-test" >/dev/null 2>&1 || true
  docker network rm "$name" >/dev/null 2>&1 || true
  rm -rf "$work"
  exit "$status"
}
trap cleanup EXIT

cat >"$work/.env" <<'ENV'
POSTGRES_DB=preppa
POSTGRES_USER=preppa
POSTGRES_PASSWORD=ci-password
TELEGRAM_TOKEN_ENCRYPTION_KEY=ci
TELEGRAM_PLATFORM_BOT_TOKEN=123:ci
JWT_SIGNING_KEY=ci
BACKUP_AGE_RECIPIENT=age1ql3z7hjy54pw3hyww5ayyfg7zqgvc7w3j2elw8zmrj2kg5sfn9aqmcac8p
API_DOMAIN=api.example.test
APP_DOMAIN=app.example.test
ADMIN_DOMAIN=admin.example.test
LANDING_DOMAIN=example.test
CLOUDFLARE_TUNNEL_TOKEN=ci
ENV

# The environment of the caddy service in the given compose files, one NAME=value a line.
caddy_env() {
  local files=() file
  for file in "$@"; do files+=(-f "$repo/deploy/$file"); done
  IMAGE_TAG=ci docker compose -p "$name" --env-file "$work/.env" "${files[@]}" config --format json \
    | python3 -I -c 'import json, sys; [print(f"{k}={v}") for k, v in json.load(sys.stdin)["services"]["caddy"]["environment"].items()]'
}
caddy_env prod/docker-compose.yml >"$work/prod.env"
caddy_env docker-compose.yml docker-compose.tunnel.yml >"$work/test.env"

# The stub answers every path with its method and URI.
cat >"$work/stub.Caddyfile" <<'STUB'
:8080 {
	respond "stub {method} {uri}"
}
STUB
chmod -R a+rX "$work"

docker network create "$name" >/dev/null
docker run --detach --name "$name-api" --network "$name" --network-alias api \
  --volume "$work/stub.Caddyfile:/etc/stub/Caddyfile:ro" "$image" caddy run --config /etc/stub/Caddyfile >/dev/null

# start_caddy <prod|test>: its loopback port in $port
start_caddy() {
  port="$(python3 -I -c 'import socket; s = socket.socket(); s.bind(("127.0.0.1", 0)); print(s.getsockname()[1])')"
  docker run --detach --name "$name-$1" --network "$name" --publish "127.0.0.1:$port:80" --env-file "$work/$1.env" "$image" >/dev/null
  curl --silent --fail --output /dev/null --retry 20 --retry-delay 1 --retry-all-errors \
    --header "Host: api.example.test" "http://127.0.0.1:$port/health"
}
start_caddy prod
prod="$port"
start_caddy test
test="$port"

check() {
  local what="$1" ok="$2"
  if [ "$ok" = "yes" ]; then
    echo "ok   $what"
  else
    echo "FAIL $what"
    failures=$((failures + 1))
  fi
}
# headers <port> <host> <path> [curl arguments]: the status line and the headers.
headers() {
  local at="$1" host="$2" path="$3"
  shift 3
  curl --silent --show-error --dump-header - --output /dev/null --header "Host: $host" "$@" "http://127.0.0.1:$at$path" | tr -d '\r'
}
body() { curl --silent --show-error --header "Host: $2" "http://127.0.0.1:$1$3"; }
status_is() { if grep -q "^HTTP/[0-9.]* $2" <<<"$1"; then echo yes; else echo no; fi; }
# all <headers> <extended regex>…: yes when every regex matches a whole header line (names in any case).
all() {
  local text="$1" regex
  shift
  for regex in "$@"; do grep -qiE "^$regex\$" <<<"$text" || { echo no; return; }; done
  echo yes
}
both() { if [ "$1" = yes ] && [ "$2" = yes ]; then echo yes; else echo no; fi; }

# Caching: a year only for files that exist.
for host in app.example.test admin.example.test; do
  asset="$(body "$prod" "$host" / | grep -o '/assets/[^"]*\.js' | head -n 1)"
  reply="$(headers "$prod" "$host" "$asset")"
  check "$host$asset is kept for a year" "$(both "$(status_is "$reply" 200)" "$(all "$reply" 'cache-control: public, max-age=31536000, immutable')")"
  for missing in /assets/none-0a1b2c3d.js /assets/; do
    reply="$(headers "$prod" "$host" "$missing")"
    check "$host$missing is a 404 nobody keeps" "$(both "$(status_is "$reply" 404)" "$(all "$reply" 'cache-control: no-store')")"
  done
  reply="$(headers "$prod" "$host" /some/page)"
  check "$host/some/page is index.html, revalidated each time" "$(both "$(status_is "$reply" 200)" "$(all "$reply" 'cache-control: no-cache' 'content-type: text/html.*')")"
done
reply="$(headers "$prod" example.test /_astro/none.0a1b2c3d.css)"
check "example.test/_astro/… missing is a 404 nobody keeps" "$(both "$(status_is "$reply" 404)" "$(all "$reply" 'cache-control: no-store')")"
reply="$(headers "$prod" example.test /)"
check "example.test/ is revalidated each time" "$(both "$(status_is "$reply" 200)" "$(all "$reply" 'cache-control: no-cache')")"

[ "$failures" -eq 0 ] || { echo "$failures check(s) failed"; exit 1; }
echo "caddy checks ok"
