#!/usr/bin/env bash
# deploy/prod/update.sh end to end with a local registry (registry:2) standing in for GHCR:
#   A (first deploy)          → up, current A
#   B (API crashes on start)  → backup and migrate run, the start fails, rolled back: A runs, current A
#   C (good)                  → up, current C, previous A; B's images and release directory are gone
#   C again (.env changed)    → C runs with the new setting; previous is still A and A's images are still here
#   C again, no registry      → the same from local images (the server keeps no GHCR login)
#   C again, POSTGRES_APP_PASSWORD → the API logs in as the restricted role; its nightly backup still has everything
#   --rollback                → A runs again from local images, current A, previous C
# Each deploy leaves a predeploy backup. CI runs it only when deploy/ or the workflows change, and by hand
# (.github/workflows/deploy-rollback-test.yml): about 8 minutes of Actions time.
# Usage: deploy/tests/update-rollback.sh <api image built from src/Api/Dockerfile>
set -euo pipefail

api_image="$1"
repo="$(cd "$(dirname "$0")/../.." && pwd)"
registry="localhost:5000"
project="preppa-rollback-test"
home="$(mktemp -d)"
build="$(mktemp -d)"
registry_container="preppa-test-registry-$$"
a=$(openssl rand -hex 20) b=$(openssl rand -hex 20) c=$(openssl rand -hex 20)

compose_down() {
  for release in "$home"/releases/*/; do
    [ -f "$release/docker-compose.yml" ] || continue
    IMAGE_TAG=x PREPPA_REGISTRY="$registry" docker compose -p "$project" --env-file "$home/.env" \
      -f "$release/docker-compose.yml" -f "$home/override.yml" down --volumes >/dev/null 2>&1 || true
    break
  done
}
cleanup() {
  status=$?
  if [ "$status" -ne 0 ]; then
    docker ps -a --filter "label=com.docker.compose.project=$project" --format '{{.Names}} {{.Image}} {{.Status}}' || true
    docker logs "$project-api-1" 2>&1 | tail -n 30 || true
  fi
  compose_down
  docker rm --force --volumes "$registry_container" >/dev/null 2>&1 || true
  for tag in "$a" "$b" "$c"; do
    docker image rm "$registry/preppa-api:$tag" "$registry/preppa-caddy:$tag" >/dev/null 2>&1 || true
  done
  docker run --rm -v "$home:/work" --entrypoint sh "$api_image" -c 'rm -rf /work/backups/*' >/dev/null 2>&1 || true
  rm -rf "$home" "$build"
  exit "$status"
}
trap cleanup EXIT

step() { printf '\n== %s\n' "$*"; }
check() { if eval "$2"; then echo "ok   $1"; else echo "FAIL $1"; exit 1; fi; }
running_api() { docker inspect --format '{{.Config.Image}}' "$project-api-1"; }
on_stack() { # <script> <sha> <arguments before the compose command…>: a script that takes the release's compose command
  local script="$1" tag="$2"
  shift 2
  "$repo/deploy/$script" "$@" env IMAGE_TAG="$tag" PREPPA_REGISTRY="$registry" \
    docker compose -p "$project" --env-file "$home/.env" -f "$home/releases/$tag/docker-compose.yml"
}
logins() { # the roles the API's connections use now
  docker exec "$project-postgres-1" psql -U preppa -d preppa -Atc \
    "select string_agg(distinct usename, ' ') from pg_stat_activity where backend_type = 'client backend' and pid <> pg_backend_pid()"
}
update() {
  PREPPA_HOME="$home" PREPPA_REGISTRY="$registry" PREPPA_PROJECT="$project" PREPPA_TASHKENT_HHMM=2000 \
    PREPPA_COMPOSE_OVERRIDE="$home/override.yml" "$repo/deploy/prod/update.sh" "$@"
}

step "registry and images"
docker run --detach --name "$registry_container" --publish 127.0.0.1:5000:5000 registry:2 >/dev/null
for _ in $(seq 1 20); do curl --silent --fail http://localhost:5000/v2/ >/dev/null && break; sleep 0.5; done

# Caddy stand-in: the real Caddyfile without the frontend builds (routing, /api proxy and health are what is tested).
cp "$repo/deploy/caddy/Caddyfile" "$build/Caddyfile"
printf 'FROM caddy:2.11.9-alpine\nRUN mkdir -p /srv/app /srv/admin /srv/landing\nCOPY Caddyfile /etc/caddy/Caddyfile\n' >"$build/Dockerfile.caddy"
docker build --quiet --file "$build/Dockerfile.caddy" --tag "$registry/preppa-caddy:$a" "$build" >/dev/null

# B: the deploy commands work, the API itself exits at start.
printf '#!/bin/sh\ncase "$1" in backup|migrate|check-webhook) exec dotnet Preppa.Api.dll "$@" ;; esac\necho "broken release" >&2\nexit 1\n' >"$build/broken.sh"
printf 'FROM %s\nCOPY --chmod=755 broken.sh /broken.sh\nENTRYPOINT ["/broken.sh"]\n' "$api_image" >"$build/Dockerfile.broken"
docker build --quiet --file "$build/Dockerfile.broken" --tag "$registry/preppa-api:$b" "$build" >/dev/null

docker tag "$api_image" "$registry/preppa-api:$a"
docker tag "$api_image" "$registry/preppa-api:$c"
docker tag "$registry/preppa-caddy:$a" "$registry/preppa-caddy:$b"
docker tag "$registry/preppa-caddy:$a" "$registry/preppa-caddy:$c"
for tag in "$a" "$b" "$c"; do
  docker push --quiet "$registry/preppa-api:$tag" >/dev/null
  docker push --quiet "$registry/preppa-caddy:$tag" >/dev/null
  # Pulled by update.sh, not found locally.
  docker image rm "$registry/preppa-api:$tag" "$registry/preppa-caddy:$tag" >/dev/null
done

step "server home"
chmod 755 "$home"  # the API user (UID 1654) reaches backups/ through it
mkdir -m 777 "$home/backups"
mkdir "$home/mirror"
docker run --rm -v "$home:/work" --entrypoint age-keygen "$api_image" -o /work/backups/identity.txt 2>/dev/null
recipient=$(docker run --rm -v "$home:/work" --entrypoint age-keygen "$api_image" -y /work/backups/identity.txt)
docker run --rm -v "$home:/work" --entrypoint rm "$api_image" /work/backups/identity.txt
cat >"$home/.env" <<ENV
POSTGRES_DB=preppa
POSTGRES_USER=preppa
POSTGRES_PASSWORD=rollback-test
TELEGRAM_TOKEN_ENCRYPTION_KEY=$(openssl rand -base64 32)
JWT_SIGNING_KEY=$(openssl rand -base64 32)
TELEGRAM_PLATFORM_BOT_TOKEN=123456789:rollback-test-token
BACKUP_AGE_RECIPIENT=$recipient
BACKUP_DIR=$home/backups
BACKUP_MIRROR_DIR=$home/mirror
API_DOMAIN=api.example.invalid
APP_DOMAIN=app.example.invalid
ADMIN_DOMAIN=admin.example.invalid
LANDING_DOMAIN=example.invalid
CLOUDFLARE_TUNNEL_TOKEN=rollback-test
ENV
chmod 600 "$home/.env"
# No tunnel here: cloudflared would restart forever with a fake token.
printf 'services:\n  cloudflared:\n    image: busybox:1.37\n    command: ["sleep", "infinity"]\n' >"$home/override.yml"

step "A: first deploy"
update "$a"
check "A runs" '[ "$(running_api)" = "$registry/preppa-api:$a" ]'
check "current A" '[ "$(cat "$home/state/current")" = "$a" ]'
check "its containers can do no more than they need" 'on_stack smoke/isolation.sh "$a"'
check "the API is logged in as the database's owner" '[ "$(logins)" = preppa ]'

step "B: broken release"
status=0
update "$b" || status=$?
check "B reported a failure" '[ "$status" -eq 1 ]'
check "A runs again" '[ "$(running_api)" = "$registry/preppa-api:$a" ]'
check "current still A" '[ "$(cat "$home/state/current")" = "$a" ]'
check "A answers through Caddy" 'docker exec "$project-caddy-1" wget -q -O /dev/null --header "Host: api.example.invalid" http://127.0.0.1/health/ready'

step "C: good release"
update "$c"
check "C runs" '[ "$(running_api)" = "$registry/preppa-api:$c" ]'
check "current C, previous A" '[ "$(cat "$home/state/current")" = "$c" ] && [ "$(cat "$home/state/previous")" = "$a" ]'
check "B's images are gone" '! docker image inspect "$registry/preppa-api:$b" >/dev/null 2>&1 && ! docker image inspect "$registry/preppa-caddy:$b" >/dev/null 2>&1'
check "A's images are kept" 'docker image inspect "$registry/preppa-api:$a" >/dev/null 2>&1'
check "two release directories" '[ "$(ls "$home/releases" | sort | tr "\n" " ")" = "$(printf "%s\n%s\n" "$a" "$c" | sort | tr "\n" " ")" ]'
check "a backup before each deploy" '[ "$(docker run --rm -v "$home:/work" --entrypoint sh "$api_image" -c "ls /work/backups/preppa-predeploy-*.dump.age | wc -l")" -eq 3 ]'

# A change of .env is applied by deploying the running release again. It must not touch what --rollback returns to.
step "C again: a changed .env"
echo "MAPS_STYLE_URL=https://maps.example.invalid/changed.json" >>"$home/.env"
update "$c" --force
check "C runs with the new setting" '[ "$(running_api)" = "$registry/preppa-api:$c" ] && docker inspect --format "{{json .Config.Env}}" "$project-api-1" | grep -q "https://maps.example.invalid/changed.json"'
check "current C, previous still A" '[ "$(cat "$home/state/current")" = "$c" ] && [ "$(cat "$home/state/previous")" = "$a" ]'
check "A's images and directory are still here" 'docker image inspect "$registry/preppa-api:$a" "$registry/preppa-caddy:$a" >/dev/null 2>&1 && [ -f "$home/releases/$a/docker-compose.yml" ]'

step "C again: no registry (no GHCR login on the server)"
docker stop "$registry_container" >/dev/null
update "$c" --force
check "C runs" '[ "$(running_api)" = "$registry/preppa-api:$c" ]'
check "current C, previous still A" '[ "$(cat "$home/state/current")" = "$c" ] && [ "$(cat "$home/state/previous")" = "$a" ]'
status=0
update "$b" || status=$?
check "another release still needs its pull" '[ "$status" -eq 1 ] && [ "$(running_api)" = "$registry/preppa-api:$c" ] && [ "$(cat "$home/state/current")" = "$c" ]'

step "C again: the restricted database role"
echo "POSTGRES_APP_PASSWORD=$(openssl rand -hex 32)" >>"$home/.env"
update "$c" --force
check "C runs, logged in as preppa_app only" '[ "$(running_api)" = "$registry/preppa-api:$c" ] && [ "$(logins)" = preppa_app ]'
environment="$(docker inspect --format '{{json .Config.Env}}' "$project-api-1")"
check "the API does not have the owner's password" '[[ "$environment" == *"Username=preppa_app;Password="* && "$environment" != *"Password=rollback-test"* ]]'
check "a backup the API makes (the nightly one) has everything" 'on_stack tests/backup-restore.sh "$c" "$api_image"'

step "--rollback"
update --rollback
check "A runs" '[ "$(running_api)" = "$registry/preppa-api:$a" ]'
check "current A, previous C" '[ "$(cat "$home/state/current")" = "$a" ] && [ "$(cat "$home/state/previous")" = "$c" ]'

printf '\nupdate.sh rollback test ok\n'
