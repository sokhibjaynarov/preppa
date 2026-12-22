#!/usr/bin/env bash
# Caddy serves the Mini App and the admin panel on their own domains and proxies /api to the API.
# Usage: deploy/smoke/frontends.sh [app domain] [admin domain] [scheme:port]
#   (defaults: app.localhost admin.localhost https:443)
# Run against a local or CI stack: the domains resolve to 127.0.0.1 and the certificates come from Caddy's local CA.
# "http:<port>" checks a Caddy started the tunnel way (SITE_PREFIX=http://, deploy/docker-compose.tunnel.yml).
set -euo pipefail

app="${1:-app.localhost}"
admin="${2:-admin.localhost}"
endpoint="${3:-https:443}"
scheme="${endpoint%%:*}"
port="${endpoint##*:}"
fetch=(curl --silent --show-error --insecure --resolve "$app:$port:127.0.0.1" --resolve "$admin:$port:127.0.0.1")
app_url="$scheme://$app:$port"
admin_url="$scheme://$admin:$port"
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
lacks() { if grep -qi -- "$2" <<<"$1"; then echo no; else echo yes; fi; }

app_page=$("${fetch[@]}" "$app_url/" || true)
check "Mini App index is served" "$(has "$app_page" '<div id="root">')"

admin_deep=$("${fetch[@]}" "$admin_url/cooks/12" || true)
check "admin deep link falls back to index.html" "$(has "$admin_deep" '<div id="root">')"

maps=$("${fetch[@]}" "$app_url/api/maps/config" || true)
check "Mini App domain proxies /api to the API" "$(has "$maps" '"styleUrl"')"

status=$("${fetch[@]}" --output /dev/null --write-out '%{http_code}' "$admin_url/api/admin/cooks" || true)
check "admin domain proxies /api (401 without a token, got $status)" "$([ "$status" = "401" ] && echo yes || echo no)"

app_headers=$("${fetch[@]}" --head "$app_url/" || true)
check "Mini App index.html is not cached" "$(has "$app_headers" '^cache-control: no-cache')"
framable=$([ "$(has "$app_headers" '^HTTP/[0-9.]* 200')" = yes ] && lacks "$app_headers" '^x-frame-options' || echo no)
check "Mini App can be framed by Telegram (200, no X-Frame-Options)" "$framable"

admin_headers=$("${fetch[@]}" --head "$admin_url/" || true)
check "admin refuses framing (X-Frame-Options: DENY)" "$(has "$admin_headers" '^x-frame-options: DENY')"

asset=$(grep -o '/assets/[^"]*\.js' <<<"$app_page" | head -n 1 || true)
if [ -n "$asset" ]; then
  asset_headers=$("${fetch[@]}" --head "$app_url$asset" || true)
  check "hashed assets are immutable ($asset)" "$(has "$asset_headers" '^cache-control:.*immutable')"
else
  check "Mini App index.html references a hashed /assets/*.js" no
fi

# A tab left open across a deploy asks for an old lazy chunk: it must get a 404, not index.html, and no cache may keep it.
missing=$("${fetch[@]}" --head "$app_url/assets/missing-chunk.js" || true)
check "missing /assets/* file is 404 and not cached (no-store)" \
  "$([ "$(has "$missing" '^HTTP/[0-9.]* 404')" = yes ] && has "$missing" '^cache-control: no-store' || echo no)"

if [ "$failures" -gt 0 ]; then
  echo "$failures check(s) failed"
  exit 1
fi
echo "all frontend checks passed"
