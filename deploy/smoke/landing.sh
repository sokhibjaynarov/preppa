#!/usr/bin/env bash
# Caddy serves the landing page (web/landing) on its own domain: both languages, the bot links, the site URL,
# cache and frame headers, and a 404 for an unknown path.
# Usage: deploy/smoke/landing.sh <bot username> [landing domain] [scheme:port]
#   (defaults: landing.localhost https:443)
# Run against a local or CI stack: the domain resolves to 127.0.0.1 and the certificate comes from Caddy's local CA.
# "http:<port>" checks a Caddy started the tunnel way (SITE_PREFIX=http://, deploy/docker-compose.tunnel.yml); the site
# URL in the page is https://<domain> either way (Cloudflare terminates TLS).
set -euo pipefail

bot="${1:?usage: deploy/smoke/landing.sh <bot username> [landing domain] [scheme:port]}"
domain="${2:-landing.localhost}"
endpoint="${3:-https:443}"
scheme="${endpoint%%:*}"
port="${endpoint##*:}"
fetch=(curl --silent --show-error --insecure --resolve "$domain:$port:127.0.0.1")
url="$scheme://$domain:$port"
failures=0

check() {
  local name="$1" ok="$2"
  if [ "$ok" = "yes" ]; then
    echo "ok   $name"
  else
    echo "FAIL $name"
    failures=$((failures + 1))
  fi
}

has() { if grep -qi -- "$2" <<<"$1"; then echo yes; else echo no; fi; }

uz=$("${fetch[@]}" "$url/" || true)
check "uz page is served (lang=\"uz\")" "$(has "$uz" '<html[^>]*lang="uz')"
check "uz page links to the bot (t.me/$bot?start=src_landing)" "$(has "$uz" "t.me/$bot?start=src_landing")"
check "canonical is on https://$domain" "$(has "$uz" "rel=\"canonical\" href=\"https://$domain/\"")"

ru=$("${fetch[@]}" "$url/ru/" || true)
check "ru page is served at /ru/ (lang=\"ru\")" "$(has "$ru" '<html[^>]*lang="ru')"

ru_redirect=$("${fetch[@]}" --output /dev/null --write-out '%{http_code}' "$url/ru" || true)
check "/ru redirects to /ru/ (got $ru_redirect)" "$([ "$ru_redirect" = "308" ] || [ "$ru_redirect" = "301" ] && echo yes || echo no)"

headers=$("${fetch[@]}" --head "$url/" || true)
check "page is not cached (Cache-Control: no-cache)" "$(has "$headers" '^cache-control: no-cache')"
check "page refuses framing (X-Frame-Options: DENY)" "$(has "$headers" '^x-frame-options: DENY')"

asset=$(grep -o '/_astro/[^"]*' <<<"$uz" | head -n 1 || true)
if [ -n "$asset" ]; then
  asset_headers=$("${fetch[@]}" --head "$url$asset" || true)
  check "hashed assets are immutable ($asset)" "$(has "$asset_headers" '^cache-control:.*immutable')"
else
  echo "skip no /_astro/* asset in the page (styles are inlined)"
fi

missing=$("${fetch[@]}" --output /dev/null --write-out '%{http_code}' "$url/no-such-page" || true)
check "unknown path is 404 (got $missing)" "$([ "$missing" = "404" ] && echo yes || echo no)"

if [ "$failures" -gt 0 ]; then
  echo "$failures check(s) failed"
  exit 1
fi
echo "all landing checks passed"
