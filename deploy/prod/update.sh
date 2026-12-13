#!/usr/bin/env bash
# Production deploy of one commit (SPEC "Production deploy"; docs/deploy/DEPLOY.md). Pull only: the images are built
# by GitHub Actions and pushed to GHCR as :<sha>.
#
# Usage: update.sh <40-character commit sha> [--force]   deploy that commit
#        update.sh --rollback [--force]                  start the previous release again (local images, no pull)
#
#   1. refuses 08:00–14:00 Tashkent (menus and orders; BOSHLASH-2 §2) unless --force
#   2. pulls oshpazim-api:<sha> and oshpazim-caddy:<sha> (nothing changes if either is missing)
#   3. extracts the release's compose file from the API image to releases/<sha>/
#   4. backs the database up with the new image (`backup`); a failed backup stops here
#   5. applies migrations with the new image (`migrate`) while the old API still runs (migrations are backward
#      compatible: CLAUDE.md); a failure stops here and the old API keeps serving
#   6. starts the new release and checks /health/ready through Caddy and the platform bot's webhook (`check-webhook`)
#   7. on a failed start or check: starts the previous release again (its own compose file, its local images)
#   8. keeps only the current and the previous release's images and directories
#
# Layout (OSHPAZIM_HOME, default /opt/oshpazim): .env (mode 600), releases/<sha>/, state/{current,previous,lock},
# logs/. Pulls use the default Docker config, or OSHPAZIM_PULL_DOCKER_CONFIG (ssh-deploy.sh: a throwaway login).
# Tests only: OSHPAZIM_REGISTRY (a local registry), OSHPAZIM_PROJECT, OSHPAZIM_COMPOSE_OVERRIDE (an extra compose file),
# OSHPAZIM_TASHKENT_HHMM (the clock).
set -euo pipefail

home="${OSHPAZIM_HOME:-/opt/oshpazim}"
registry="${OSHPAZIM_REGISTRY:-ghcr.io/sokhibjaynarov}"
project="${OSHPAZIM_PROJECT:-oshpazim}"

log() { printf '%s %s\n' "$(date -u +%Y-%m-%dT%H:%M:%SZ)" "$*"; }
fail() { log "error: $*" >&2; exit 1; }

usage() {
  echo "usage: update.sh <40-character commit sha> [--force] | update.sh --rollback [--force]" >&2
  exit 2
}

sha="" force=no rollback=no
for arg in "$@"; do
  case "$arg" in
    --force) force=yes ;;
    --rollback) rollback=yes ;;
    *)
      [[ -z "$sha" && "$arg" =~ ^[0-9a-f]{40}$ ]] || usage
      sha="$arg"
      ;;
  esac
done
if [ "$rollback" = yes ]; then
  [ -z "$sha" ] || usage
else
  [ -n "$sha" ] || usage
fi

# 08:00–14:00 in Tashkent (a fixed +05:00) is when cooks publish menus and customers order.
hhmm="${OSHPAZIM_TASHKENT_HHMM:-$(date -u -d '+5 hours' +%H%M)}"
if [ "$force" = no ] && [ "$((10#$hhmm))" -ge 800 ] && [ "$((10#$hhmm))" -lt 1400 ]; then
  echo "refused: no deploys 08:00-14:00 Tashkent (now ${hhmm:0:2}:${hhmm:2:2}); --force overrides" >&2
  exit 3
fi

[ -r "$home/.env" ] || fail "$home/.env is missing (docs/deploy/server-setup.md)"
mkdir -p "$home/releases" "$home/state" "$home/logs"

exec 9>"$home/state/lock"
flock --nonblock 9 || fail "another update.sh is running"

current="$(cat "$home/state/current" 2>/dev/null || true)"
previous="$(cat "$home/state/previous" 2>/dev/null || true)"

compose() {
  local tag="$1"
  shift
  local files=(-f "$home/releases/$tag/docker-compose.yml")
  [ -n "${OSHPAZIM_COMPOSE_OVERRIDE:-}" ] && files+=(-f "$OSHPAZIM_COMPOSE_OVERRIDE")
  IMAGE_TAG="$tag" OSHPAZIM_REGISTRY="$registry" docker compose -p "$project" --env-file "$home/.env" "${files[@]}" "$@"
}

# /health/ready through Caddy, inside its container (no published port): Caddy, the API and PostgreSQL answer.
healthy() {
  local tag="$1" attempt
  for attempt in $(seq 1 20); do
    if compose "$tag" exec -T caddy sh -c 'wget -q -O - --header "Host: $API_DOMAIN" http://127.0.0.1/health/ready' >/dev/null 2>&1; then
      return 0
    fi
    sleep 3
  done
  return 1
}

start() {
  local tag="$1"
  compose "$tag" up -d --wait --wait-timeout 180 --remove-orphans && healthy "$tag"
}

record() {
  local new="$1" old="$2"
  printf '%s\n' "$old" >"$home/state/previous"
  printf '%s\n' "$new" >"$home/state/current"
}

# Only the current and the previous release keep their images and directories.
clean_up() {
  local keep_current keep_previous
  keep_current="$(cat "$home/state/current" 2>/dev/null || true)"
  keep_previous="$(cat "$home/state/previous" 2>/dev/null || true)"
  docker image ls --format '{{.Repository}} {{.Tag}}' \
    | while read -r repository tag; do
        case "$repository" in
          "$registry/oshpazim-api" | "$registry/oshpazim-caddy") ;;
          *) continue ;;
        esac
        if [ "$tag" != "$keep_current" ] && [ "$tag" != "$keep_previous" ]; then
          docker image rm "$repository:$tag" >/dev/null || log "warning: could not remove $repository:$tag"
        fi
      done
  docker image prune --force >/dev/null || log "warning: docker image prune failed"
  local dir name
  for dir in "$home"/releases/*/; do
    [ -d "$dir" ] || continue
    name="$(basename "$dir")"
    if [ "$name" != "$keep_current" ] && [ "$name" != "$keep_previous" ]; then
      rm -rf "$dir"
    fi
  done
}

if [ "$rollback" = yes ]; then
  [ -n "$previous" ] && [ -f "$home/releases/$previous/docker-compose.yml" ] || fail "no previous release to roll back to"
  log "rolling back from ${current:-none} to $previous (local images, no migrations)"
  start "$previous" || fail "the previous release $previous did not come up healthy"
  record "$previous" "$current"
  log "rolled back to $previous"
  exit 0
fi

if [ "$sha" = "$current" ] && [ "$force" = no ]; then
  log "$sha is already deployed (--force deploys it again)"
  exit 0
fi

log "deploying $sha (current: ${current:-none})"

# 2. Pull. Nothing has changed yet when an image is missing.
for image in oshpazim-api oshpazim-caddy; do
  if [ -n "${OSHPAZIM_PULL_DOCKER_CONFIG:-}" ]; then
    docker --config "$OSHPAZIM_PULL_DOCKER_CONFIG" pull --quiet "$registry/$image:$sha" >/dev/null || fail "pull of $image:$sha failed; nothing changed"
  else
    docker pull --quiet "$registry/$image:$sha" >/dev/null || fail "pull of $image:$sha failed; nothing changed"
  fi
done

# 3. The release's own compose file (and scripts) from its API image.
release="$home/releases/$sha"
rm -rf "$release.tmp"
mkdir -p "$release.tmp"
container="$(docker create "$registry/oshpazim-api:$sha")"
docker cp --quiet "$container:/deploy/." "$release.tmp/" || { docker rm "$container" >/dev/null; fail "the image has no /deploy bundle"; }
docker rm "$container" >/dev/null
rm -rf "$release"
mv "$release.tmp" "$release"

# 4. Backup with the new image's tools (and PostgreSQL up first: the very first deploy starts it here).
compose "$sha" up -d --wait --wait-timeout 120 postgres || fail "PostgreSQL did not come up; nothing changed"
compose "$sha" run --rm -T --no-deps api backup --label "${sha:0:12}" || fail "backup failed; nothing changed"

# 5. Migrations, while the old API (if any) still serves.
compose "$sha" run --rm -T --no-deps api migrate \
  || fail "migration failed; the old release ${current:-none} still runs (a failed migration rolled back its own transaction; see docs/deploy/DEPLOY.md)"

# 6. Start and check.
deployed=no
if start "$sha"; then
  if compose "$sha" exec -T api dotnet Oshpazim.Api.dll check-webhook --wait-seconds 30; then
    deployed=yes
  else
    log "the platform bot's webhook check failed"
  fi
else
  log "$sha did not come up healthy"
fi

if [ "$deployed" = no ]; then
  # 7. Back to the previous release: its compose file and its images are still here.
  if [ -n "$current" ] && [ -f "$home/releases/$current/docker-compose.yml" ]; then
    log "rolling back to $current"
    if start "$current"; then
      log "rolled back to $current; $sha is not deployed"
    else
      log "rollback to $current did not come up healthy either: see docs/deploy/DEPLOY.md"
    fi
  else
    log "no previous release to roll back to"
  fi
  exit 1
fi

record "$sha" "$current"

# The next run uses this release's scripts (mv: the running script keeps its own file).
for script in update.sh ssh-deploy.sh; do
  if [ -f "$release/$script" ]; then
    cp "$release/$script" "$home/.$script.new"
    chmod 755 "$home/.$script.new"
    mv "$home/.$script.new" "$home/$script"
  fi
done

# 8. Clean-up only: a failure here does not fail a deploy that is up.
clean_up || log "warning: clean-up failed"
log "deployed $sha"
