#!/usr/bin/env bash
# Caddy's own rules on the built image, with a stub in place of the API (CI compose job):
#   - a visitor on plain HTTP is sent to HTTPS (a write is refused), an HTTPS visitor gets HSTS, checks inside the
#     stack (no X-Forwarded-Proto) are left alone
#   - only files that exist are cached for a year; a missing one is a 404 nobody may keep
#   - search engines may index the production landing page and nothing else
#   - www.<landing> leads to the landing page
#   - the API is told the visitor's address: Cloudflare's word behind the tunnel, the connection's own address elsewhere
#   - the security headers of each site; the full Content-Security-Policy only reports until CSP_ENFORCE=true, names every
#     inline script (outside the admin panel styles too) by hash, and lets through the map and photo origins of the settings
# Two Caddys run side by side with the environment their compose files give them: "prod" (deploy/prod/docker-compose.yml)
# with public names and "test" (deploy/docker-compose.yml + the tunnel file, the test server) with the *.localhost names
# of a local stack. Both speak plain HTTP, as behind the tunnel, on free loopback ports. A third, "open", has the
# environment of deploy/docker-compose.yml alone: visitors connect to Caddy itself (plain HTTP here too).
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
    for container in "$name-prod" "$name-test" "$name-open"; do docker logs "$container" 2>&1 | tail -n 20 || true; done
  fi
  docker rm --force "$name-api" "$name-prod" "$name-test" "$name-open" >/dev/null 2>&1 || true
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
STORE_HOSTS=*.example.test
CSP_ENFORCE=yes
ENV
cat >"$work/test.names" <<'ENV'
API_DOMAIN=localhost
CSP_ENFORCE=true
MAPS_STYLE_URL=https://maps.example.test/styles/city.json?key=1
MAPS_EXTRA_ORIGINS=https://tiles.example.test https://fonts.example.test
R2_PUBLIC_BASE_URL=https://img.example.test/dishes
ENV

echo 'API_DOMAIN=localhost' >"$work/open.names"

# caddy_env <prod|test|open> <compose files…>: the environment those files give the caddy service, one NAME=value a line.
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
caddy_env open docker-compose.yml
sed -i '/^SITE_PREFIX=/d' "$work/open.env"
echo 'SITE_PREFIX=http://' >>"$work/open.env"

# The stub answers every path with its method and URI and, in X-Seen, the visitor's address it was told; /pay/* sends
# headers of its own, like the API's payment pages.
cat >"$work/stub.Caddyfile" <<'STUB'
:8080 {
	header X-Seen "[{header.X-Forwarded-For}]"
	header /pay/* Content-Security-Policy "default-src 'none'; style-src 'unsafe-inline'"
	header /pay/* Referrer-Policy no-referrer
	respond "stub {method} {uri}"
}
STUB
chmod -R a+rX "$work"

docker network create "$name" >/dev/null
docker run --detach --name "$name-api" --network "$name" --network-alias api \
  --volume "$work/stub.Caddyfile:/etc/stub/Caddyfile:ro" "$image" caddy run --config /etc/stub/Caddyfile >/dev/null

# start_caddy <prod|test|open>: its loopback port in $port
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
start_caddy open
open="$port"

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
for host in api.example.test app.example.test admin.example.test example.test aziza.example.test; do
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
for host in localhost app.localhost admin.localhost landing.localhost aziza.shop.localhost; do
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
# Astro puts its hashed files under /_astro/ (today's page has everything inline and ships none), so one is planted.
asset=/_astro/page.0a1b2c3d.css
docker exec --user 0 "$name-prod" sh -c "mkdir -p /srv/landing/_astro && echo 'a{}' >/srv/landing$asset && chmod -R a+rX /srv/landing/_astro"
reply="$(headers "$prod" example.test "$asset")"
check "example.test$asset is kept for a year" "$(both "$(status_is "$reply" 200)" "$(all "$reply" 'cache-control: public, max-age=31536000, immutable')")"
reply="$(headers "$prod" example.test /_astro/none.0a1b2c3d.css)"
check "example.test/_astro/… missing is a 404 nobody keeps" "$(both "$(status_is "$reply" 404)" "$(all "$reply" 'cache-control: no-store')")"
reply="$(headers "$prod" example.test /)"
check "example.test/ is revalidated each time" "$(both "$(status_is "$reply" 200)" "$(all "$reply" 'cache-control: no-cache')")"

# Search engines: only the production landing page and cooks' sites are for them.
noindex='x-robots-tag: noindex, nofollow'
for host in api.example.test app.example.test admin.example.test; do
  check "$host is not for search engines" "$(all "$(headers "$prod" "$host" /)" "$noindex")"
done
check "a production cook's site may be indexed" "$(none "$(headers "$prod" aziza.example.test /)" x-robots-tag)"
check "the production landing page may be indexed" "$(none "$(headers "$prod" example.test /)" x-robots-tag)"
for host in localhost app.localhost admin.localhost landing.localhost aziza.shop.localhost; do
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

# The visitor's address. A visitor can send both headers; Cloudflare overwrites CF-Connecting-IP, nobody overwrites
# X-Forwarded-For. Where visitors connect to Caddy itself (no tunnel) neither is believed.
claims=(--header 'CF-Connecting-IP: 203.0.113.9' --header 'X-Forwarded-For: 192.0.2.1')
for route in api.example.test/api/x api.example.test/pay/ref/click app.example.test/api/x admin.example.test/api/x example.test/api/client-errors/csp aziza.example.test/ aziza.example.test/api/store; do
  reply="$(headers "$prod" "${route%%/*}" "/${route#*/}" "${claims[@]}")"
  check "$route behind the tunnel: the API gets the address Cloudflare names, and only that" "$(all "$reply" 'x-seen: \[203\.0\.113\.9\]')"
done
check "behind the tunnel without Cloudflare's header (checks inside the stack) the API gets the connection's address" \
  "$(all "$(headers "$prod" api.example.test /health --header 'X-Forwarded-For: 192.0.2.1')" 'x-seen: \[(10|172|192\.168)\.[0-9.]+\]')"
check "without a tunnel a visitor cannot choose their address" \
  "$(all "$(headers "$open" localhost /health "${claims[@]}")" 'x-seen: \[(10|172|192\.168)\.[0-9.]+\]')"

# Security headers. The small policy is always enforced; "prod" has CSP_ENFORCE=yes, which is not "true": it only reports.
report="report-uri /api/client-errors/csp"
small() { printf "content-security-policy: frame-ancestors %s; base-uri 'self'; object-src 'none'; form-action 'self'" "$1"; }
telegram='https://web\.telegram\.org https://\*\.telegram\.org'
for site in "api.example.test|'none'|\(\)" "app.example.test|$telegram|\(self\)" "admin.example.test|'none'|\(\)" "example.test|'none'|\(\)" "aziza.example.test|'none'|\(\)"; do
  IFS='|' read -r host framed_by location <<<"$site"
  reply="$(headers "$prod" "$host" /)"
  check "$host: who may frame it, base, objects and forms are enforced" "$(all "$reply" "$(small "$framed_by")")"
  check "$host: the full policy only reports (CSP_ENFORCE is not true)" \
    "$(both "$(all "$reply" "content-security-policy-report-only: default-src 'none'; .*; $report")" "$(none "$reply" "content-security-policy: default-src")")"
  check "$host: nosniff, referrer policy, no camera, microphone or payment; geolocation=${location//\\/}" \
    "$(all "$reply" 'x-content-type-options: nosniff' 'referrer-policy: strict-origin-when-cross-origin' \
      "permissions-policy: camera=\(\), geolocation=$location, microphone=\(\), payment=\(\), usb=\(\)")"
done
for host in localhost app.localhost admin.localhost landing.localhost aziza.shop.localhost; do
  reply="$(headers "$test" "$host" /)"
  check "$host: CSP_ENFORCE=true enforces the full policy" \
    "$(both "$(all "$reply" "content-security-policy: default-src 'none'; .*; $report")" "$(none "$reply" content-security-policy-report-only)")"
done
for site in "$prod api.example.test" "$test localhost"; do
  read -r port host <<<"$site"
  reply="$(headers "$port" "$host" /pay/ref/click)"
  check "$host/pay: the API's own policy and referrer rule stay as they are, next to the small policy" \
    "$(both "$(all "$reply" "content-security-policy: default-src 'none'; style-src 'unsafe-inline'" 'referrer-policy: no-referrer' "$(small "'none'")")" \
      "$([ "$(grep -ci '^content-security-policy' <<<"$reply")" -eq 2 ] && [ "$(grep -ci '^referrer-policy' <<<"$reply")" -eq 1 ] && echo yes || echo no)")"
done
reply="$(headers "$test" app.localhost /)"
maps='https://maps\.example\.test https://tiles\.example\.test https://fonts\.example\.test'
check "Mini App: the map style, its extra origins and the photo domain come from the settings" \
  "$(all "$reply" "content-security-policy: .*img-src [^;]*https://img\.example\.test $maps;.*" "content-security-policy: .*connect-src 'self' $maps;.*")"

# Every inline script and style must be named by its hash, or the enforced policy would switch it off. Only the admin
# panel's component library may write styles of its own; an inline script is never allowed in general.
inline() { # inline <port> <host> <path>
  headers "$1" "$2" "$3" >"$work/headers"
  body "$1" "$2" "$3" >"$work/page.html"
  python3 -I - "$work/headers" "$work/page.html" "$2" <<'PY'
import base64, hashlib, re, sys
policy = next((line.split(":", 1)[1] for line in open(sys.argv[1]) if re.match(r"content-security-policy: default-src", line, re.I)), "")
sources = {d.split()[0]: d.split()[1:] for d in policy.strip().split(";") if d.split()}
page = open(sys.argv[2], encoding="utf-8", newline="").read().replace("\r\n", "\n")
blocks = [(tag.lower(), body) for tag, attributes, body in re.findall(r"(?is)<(script|style)\b([^>]*)>(.*?)</\1>", page)
          if not re.search(r"\ssrc=|application/ld\+json", attributes)]
missing = [tag for tag, body in blocks
           if f"'sha256-{base64.b64encode(hashlib.sha256(body.encode()).digest()).decode()}'" not in sources.get(f"{tag}-src", [])]
attributes = re.findall(r"(?i)<[a-z][^>]*\s(?:style|on[a-z]+)=[\"'][^>]*>", page)
loose = [name for name, values in sources.items() if "'unsafe-inline'" in values]
expected = ["style-src"] if sys.argv[3].startswith("admin.") else []
print("yes" if sources and not missing and not attributes and loose == expected
      else f"no: policy {bool(sources)}, missing {missing}, attributes {attributes[:2]}, unsafe-inline in {loose}")
PY
}
for page in app.localhost/ admin.localhost/ landing.localhost/ landing.localhost/ru/ landing.localhost/en/; do
  result="$(inline "$test" "${page%%/*}" "/${page#*/}")"
  check "$page: every inline script and style is named by its hash ($result)" "${result%%:*}"
done
reply="$(curl --silent --header 'Host: example.test' --data '{}' "http://127.0.0.1:$prod/api/client-errors/csp")"
check "the landing page's reports reach the API" "$([ "$reply" = 'stub POST /api/client-errors/csp' ] && echo yes || echo no)"
check "nothing else of the API is on the landing domain" "$(status_is "$(headers "$prod" example.test /api/maps/config)" 404)"

# The cooks' sites: every page is the API's /store-page, and nothing else of the API is there.
site=aziza.example.test
is() { if [ "$1" = "$2" ]; then echo yes; else echo no; fi; }
for path in / '/t/12?fbclid=a%20b' /tg/1 /pay/ref/click /health /hangfire /store-page/x /index.html; do
  reply="$(body "$prod" "$site" "$path")"
  check "$site$path is a page of the API ($reply)" "$(is "$reply" "stub GET /store-page$path")"
done
for path in /api/store /api/store/menus/1 /api/client-errors/csp; do
  check "$site$path reaches the API" "$(is "$(body "$prod" "$site" "$path")" "stub GET $path")"
done
for path in /api/cook/settings /api/admin/cooks /api/customer/me /api/auth/miniapp /api/client-errors /api/storefront /API/cook /../tg/1 /t/%2e%2e/%2e%2e/tg/1 /x/../../health; do
  reply="$(headers "$prod" "$site" "$path" --path-as-is)"
  check "$site$path is not there" "$(both "$(status_is "$reply" 404)" "$(none "$reply" x-seen)")"
done
for file in store.js store.css; do
  check "$site/$file is a file, asked for again each time" \
    "$(both "$(status_is "$(headers "$prod" "$site" "/$file")" 200)" "$(all "$(headers "$prod" "$site" "/$file")" 'cache-control: no-cache' 'content-type: text/(javascript|css).*')")"
done
check "app.example.test is the Mini App, not a cook's site" "$(if grep -q '/assets/' <<<"$(body "$prod" app.example.test /)"; then echo yes; else echo no; fi)"
reply="$(headers "$test" aziza.shop.localhost /)"
check "a cook's site loads itself and the photos, no other origin and nothing inline" \
  "$(all "$reply" "content-security-policy: default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' data: https://img\.example\.test; font-src 'self'; connect-src 'self'; $report")"

[ "$failures" -eq 0 ] || { echo "$failures check(s) failed"; exit 1; }
echo "caddy checks ok"
