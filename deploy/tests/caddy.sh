#!/usr/bin/env bash
# Caddy's own rules on the built image, with a stub in place of the API (CI compose job):
#   - a visitor on plain HTTP is sent to HTTPS (a write is refused), an HTTPS visitor gets HSTS, checks inside the
#     stack (no X-Forwarded-Proto) are left alone
#   - only files that exist are cached for a year; a missing one is a 404 nobody may keep
#   - search engines may index the production landing page and nothing else
#   - www.<landing> leads to the landing page
# Two Caddys run side by side with the environment their compose files give them: "prod" (deploy/prod/docker-compose.yml)
# with public names and "test" (deploy/docker-compose.yml + the tunnel file, the test server) with the *.localhost names
# of a local stack. Both speak plain HTTP, as behind the tunnel, on free loopback ports.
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
CLOUDFLARE_TUNNEL_TOKEN=ci
ENV
cat >"$work/prod.names" <<'ENV'
API_DOMAIN=api.example.test
APP_DOMAIN=app.example.test
ADMIN_DOMAIN=admin.example.test
LANDING_DOMAIN=example.test
ENV
echo "API_DOMAIN=localhost" >"$work/test.names"

# caddy_env <prod|test> <compose files…>: the environment those files give the caddy service, one NAME=value a line.
caddy_env() {
  local which="$1" files=() file
  shift
  for file in "$@"; do files+=(-f "$repo/deploy/$file"); done
  IMAGE_TAG=ci docker compose -p "$name" --env-file "$work/.env" --env-file "$work/$which.names" "${files[@]}" config --format json \
    | python3 -I -c 'import json, sys; [print(f"{k}={v}") for k, v in json.load(sys.stdin)["services"]["caddy"]["environment"].items()]' \
    >"$work/$which.env"
}
caddy_env prod prod/docker-compose.yml
caddy_env test docker-compose.yml docker-compose.tunnel.yml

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
    --header "Host: $(sed -n 's/^API_DOMAIN=//p' "$work/$1.env")" "http://127.0.0.1:$port/health"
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
none() { if grep -qiE "^$2" <<<"$1"; then echo no; else echo yes; fi; }
both() { if [ "$1" = yes ] && [ "$2" = yes ]; then echo yes; else echo no; fi; }

# HTTPS. Behind the tunnel only Cloudflare knows how the visitor came: X-Forwarded-Proto, which it always overwrites.
plain=(--header 'X-Forwarded-Proto: http')
secure=(--header 'X-Forwarded-Proto: https')
for host in api.example.test app.example.test admin.example.test example.test; do
  for method in GET HEAD; do
    args=("${plain[@]}")
    [ "$method" = GET ] || args+=(--head)
    reply="$(headers "$prod" "$host" '/a/b?c=1' "${args[@]}")"
    check "$method http://$host is sent to the same page on HTTPS" \
      "$(both "$(status_is "$reply" 301)" "$(all "$reply" "location: https://$host/a/b\\?c=1" 'cache-control: no-store')")"
  done
  reply="$(curl --silent --include --header "Host: $host" "${plain[@]}" --data 'secret' "http://127.0.0.1:$prod/api/x" | tr -d '\r')"
  check "POST http://$host is refused and never reaches the API" "$(both "$(status_is "$reply" 403)" "$(none "$reply" stub)")"
  reply="$(headers "$prod" "$host" / "${secure[@]}")"
  check "https://$host answers with HSTS, one year, this name only" \
    "$(both "$(status_is "$reply" 200)" "$(all "$reply" 'strict-transport-security: max-age=31536000')")"
  reply="$(headers "$prod" "$host" /)"
  check "$host inside the stack (no X-Forwarded-Proto): no redirect, no HSTS" \
    "$(both "$(status_is "$reply" 200)" "$(none "$reply" strict-transport-security)")"
done
for host in localhost app.localhost admin.localhost landing.localhost; do
  reply="$(headers "$test" "$host" / "${secure[@]}")"
  check "https://$host never gets HSTS (it would cover every port of localhost)" \
    "$(both "$(status_is "$reply" 200)" "$(none "$reply" strict-transport-security)")"
done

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

# Search engines: only the production landing page is for them.
noindex='x-robots-tag: noindex, nofollow'
for host in api.example.test app.example.test admin.example.test; do
  check "$host is not for search engines" "$(all "$(headers "$prod" "$host" /)" "$noindex")"
done
check "the production landing page may be indexed" "$(none "$(headers "$prod" example.test /)" x-robots-tag)"
for host in localhost app.localhost admin.localhost landing.localhost; do
  check "$host (test server) is not for search engines" "$(all "$(headers "$test" "$host" /)" "$noindex")"
done

# www.<landing>: one permanent step to the landing page, whatever the visitor's protocol.
for header in 'X-Forwarded-Proto: https' 'X-Forwarded-Proto: http' ''; do
  reply="$(headers "$prod" www.example.test '/ru/?utm=x' ${header:+--header "$header"})"
  check "www.example.test (${header:-no X-Forwarded-Proto}) leads to https://example.test, path and query kept" \
    "$(both "$(status_is "$reply" 301)" "$(all "$reply" 'location: https://example\.test/ru/\?utm=x')")"
done
reply="$(headers "$test" www.landing.localhost /)"
check "www.landing.localhost (local stack) leads to https://landing.localhost" \
  "$(both "$(status_is "$reply" 301)" "$(all "$reply" 'location: https://landing\.localhost/')")"

[ "$failures" -eq 0 ] || { echo "$failures check(s) failed"; exit 1; }
echo "caddy checks ok"
