#!/usr/bin/env bash
# Uploads a photo through the HTTP API of a running container, so the Release build's image conversion
# (SkiaSharp native library) is exercised end to end, not only at image build time.
#
#   deploy/smoke/image-upload.sh <api base url> <JWT_SIGNING_KEY> <psql command...>
#
# The psql command reads SQL on stdin and prints unaligned tuples (-At), e.g.
#   docker compose exec -T postgres sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -At'
#
# It seeds one cook, signs a cook Mini App token with the API's key, then expects:
#   - a real JPEG:   200 (R2 configured) or 503 images_unavailable (no R2). Conversion runs before storage,
#                    so either answer means the container decoded and re-encoded the photo.
#   - a text file:   400 not_an_image.
set -euo pipefail

if [ $# -lt 3 ]; then
  echo "usage: $0 <api base url> <jwt signing key> <psql command...>" >&2
  exit 2
fi

api=$1
key=$2
shift 2
here=$(cd "$(dirname "$0")" && pwd)
work=$(mktemp -d)
trap 'cd / && rm -rf "$work"' EXIT

telegram_id=$(( 9000000000 + RANDOM * 32768 + RANDOM ))
ids=$("$@" <<SQL
WITH owner AS (
  INSERT INTO users (telegram_user_id, first_name, language) VALUES ($telegram_id, 'Smoke', 'uz') RETURNING id
)
INSERT INTO cooks (owner_user_id, display_name, status, work_days, credit_allowed, credit_block)
SELECT id, 'Smoke cook', 'trial', '{1,2,3,4,5}', false, false FROM owner
RETURNING owner_user_id || ' ' || id;
SQL
)
read -r user_id cook_id <<<"$(echo "$ids" | grep -E '^[0-9]+ [0-9]+$' | head -n 1)"
echo "seeded cook $cook_id (user $user_id)"

b64url() { openssl base64 -A | tr '+/' '-_' | tr -d '='; }
now=$(date +%s)
header=$(printf '{"alg":"HS256","typ":"JWT"}' | b64url)
payload=$(printf '{"sub":"%s","tg_id":%s,"role":["cook"],"cook_id":%s,"bot_id":0,"iss":"oshpazim","aud":"miniapp","iat":%s,"nbf":%s,"exp":%s}' \
  "$user_id" "$telegram_id" "$cook_id" "$now" "$now" "$((now + 600))" | b64url)
key_hex=$(printf '%s' "$key" | openssl base64 -d -A | od -An -tx1 | tr -d ' \n')
signature=$(printf '%s.%s' "$header" "$payload" | openssl dgst -sha256 -mac HMAC -macopt "hexkey:$key_hex" -binary | b64url)
token="$header.$payload.$signature"

# Relative file names only: a native Windows curl cannot open MSYS paths like /d/... or /tmp/...
cp "$here/photo.jpg" "$work/photo.jpg"
printf 'not an image' > "$work/note.txt"
cd "$work"

upload() {
  curl --silent --show-error --insecure --output body --write-out '%{http_code}' \
    --request PUT --header "Authorization: Bearer $token" --form "file=@$1;type=$2" "$api/api/cook/photo"
}

status=$(upload photo.jpg image/jpeg)
echo "jpeg upload: $status $(cat body)"
case "$status" in
  200) grep -q '"photoUrl":"https://' body ;;
  503) grep -q '"code":"images_unavailable"' body ;;
  *) echo "expected 200 or 503 for a real photo" >&2; exit 1 ;;
esac

status=$(upload note.txt text/plain)
echo "text upload: $status $(cat body)"
test "$status" = "400"
grep -q '"code":"not_an_image"' body

echo "image upload through the container: ok"
