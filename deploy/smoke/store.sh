#!/usr/bin/env bash
# A cook's public site through the running stack: Caddy's wildcard host, the page the API writes, its script and answers.
# Usage: deploy/smoke/store.sh <host suffix> <https port> <psql command...>
#   e.g. deploy/smoke/store.sh .shop.localhost 443 docker compose exec -T postgres sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -At'
# It seeds one cook with a site and a dish. The certificate comes from Caddy's local CA.
set -euo pipefail

suffix="$1"
port="$2"
shift 2
slug="smoke-$RANDOM$RANDOM"
telegram_id=$(( 9000000000 + RANDOM * 32768 + RANDOM ))
dish=$("$@" <<SQL | grep -E '^[0-9]+$' | head -n 1
WITH owner AS (
  INSERT INTO users (telegram_user_id, first_name, language) VALUES ($telegram_id, 'Smoke', 'uz') RETURNING id
), cook AS (
  INSERT INTO cooks (owner_user_id, display_name, status, work_days)
  SELECT id, 'Smoke <oshxona>', 'trial', '{1,2,3,4,5}' FROM owner RETURNING id
), site AS (
  INSERT INTO cook_sites (cook_id, slug, enabled, accent, updated_at) SELECT id, '$slug', true, 'teal', now() FROM cook
)
INSERT INTO dishes (cook_id, name, category, price, archived) SELECT id, 'Smoke osh', 'second_course', 35000, false FROM cook RETURNING id;
SQL
)
test -n "$dish" || { echo "no dish was seeded" >&2; exit 1; }

failures=0
check() {
  if [ "$2" = yes ]; then echo "ok   $1"; else echo "FAIL $1"; failures=$((failures + 1)); fi
}
# get <name> <path>: status line, headers and body
get() {
  curl --silent --show-error --insecure --include --resolve "$1$suffix:$port:127.0.0.1" "https://$1$suffix:$port$2" | tr -d '\r'
}
# post <path> <json>: status only
post() {
  curl --silent --show-error --insecure --output /dev/null --write-out '%{http_code}' --resolve "$slug$suffix:$port:127.0.0.1" \
    -H 'Content-Type: application/json' --data "$2" "https://$slug$suffix:$port$1"
}
is() { if [ "$1" = "$2" ]; then echo yes; else echo "no ($1)"; fi; }
has() { if grep -qiF -- "$2" <<<"$1"; then echo yes; else echo no; fi; }
answers() { if head -n 1 <<<"$1" | grep -q " $2"; then echo yes; else echo no; fi; }

page=$(get "$slug" /)
check "the site opens without a sign-in" "$(answers "$page" 200)"
check "its page names the cook, as text" "$(has "$page" '<meta property="og:title" content="Smoke &lt;oshxona&gt;">')"
check "a stack that is not production keeps it out of search engines" "$(has "$page" 'x-robots-tag: noindex')"
check "the dish's page has its name and price" "$(has "$(get "$slug" "/t/$dish")" "content=\"Smoke osh, 35 000 so&#39;m\"")"
check "the script is there" "$(answers "$(get "$slug" /store.js)" 200)"
check "the styles are there" "$(answers "$(get "$slug" /store.css)" 200)"
check "the API answers for this cook" "$(has "$(get "$slug" /api/store)" '"accent":"teal"')"
check "the cart's page opens" "$(answers "$(get "$slug" /savat)" 200)"
check "a visit is counted" "$(is "$(post /api/store/events '{"kind":"visit"}')" 204)"
counted=$("$@" <<<"SELECT visits FROM cook_site_days JOIN cook_sites USING (cook_id) WHERE slug = '$slug';" | grep -E '^[0-9]+$' | head -n 1 || true)
check "and only once" "$(is "$counted" 1)"
check "a cart for a menu the cook does not have is 404" \
  "$(is "$(post /api/store/carts '{"menuId":999999999,"lines":[{"menuItemId":1,"qty":1}],"clientRequestId":"7d0c9a52-1f7e-4b56-9d55-0a4c7a3b1e10"}')" 404)"
check "nothing else of the API is there" "$(answers "$(get "$slug" /api/maps/config)" 404)"
check "a name nobody has is 404" "$(answers "$(get "nobody-$RANDOM" /)" 404)"

[ "$failures" -eq 0 ] || { echo "$failures check(s) failed"; exit 1; }
echo "cook's site ok"
