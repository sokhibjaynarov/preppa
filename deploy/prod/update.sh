#!/usr/bin/env bash
# Production deploy of one commit (SPEC "Production deploy"; docs/deploy/DEPLOY.md). Pull only: the images are built
# by GitHub Actions and pushed to GHCR as :<sha>.
#
# Usage: update.sh <40-character commit sha> [--force]   deploy that commit
#        update.sh <running commit's sha> --force        apply a changed .env (the previous release stays the previous)
#        update.sh --rollback [--force]                  start the previous release again (local images, no pull)
#
#   1. refuses 08:00–14:00 Tashkent (menus and orders; BOSHLASH-2 §2) unless --force
#   2. pulls preppa-api:<sha> and preppa-caddy:<sha> (nothing changes if either is missing; the running release may
#      use its local images, so a changed .env needs no registry login)
#   3. extracts the release's compose file from the API image to releases/<sha>/
#   4. backs the database up with the new image (`backup`); a failed backup stops here
#   5. applies migrations with the new image (`migrate`) while the old API still runs (migrations are backward
#      compatible: CLAUDE.md); a failure stops here and the old API keeps serving
#   6. starts the new release and checks /health/ready through Caddy and the platform bot's webhook (`check-webhook`)
#   7. on a failed start or check: starts the previous release again (its own compose file, its local images)
#   8. keeps only the current and the previous release's images (PostgreSQL's and cloudflared's too) and directories
#
# Once started it goes on to its end, also when the connection it was started over is lost; everything it says is in
# logs/deploy.log too.
#
# Layout (PREPPA_HOME, default /opt/preppa): .env (mode 600), releases/<sha>/, state/{current,previous,lock},
# logs/. Pulls use the default Docker config, or PREPPA_PULL_DOCKER_CONFIG (ssh-deploy.sh: a throwaway login).
# Tests only: PREPPA_REGISTRY (a local registry), PREPPA_PROJECT, PREPPA_COMPOSE_OVERRIDE (an extra compose file),
# PREPPA_TASHKENT_HHMM (the clock). PREPPA_UPDATE_LOGGED is the script's own (below).
set -euo pipefail

home="${PREPPA_HOME:-/opt/preppa}"
registry="${PREPPA_REGISTRY:-ghcr.io/sokhibjaynarov}"
project="${PREPPA_PROJECT:-preppa}"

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

# Whoever watches may be gone half-way: a cancelled workflow, a lost connection, a closed terminal. Stopping there
# would leave the containers recreated and nothing started or rolled back. So a second run of this script does the
# work, no hang-up reaches it, and it writes to `tee -p`, which goes on without its reader.
if [ "${PREPPA_UPDATE_LOGGED:-}" != yes ]; then
  mkdir -p "$home/logs"
  trap '' HUP
  status=0
  PREPPA_UPDATE_LOGGED=yes bash "$0" "$@" 2>&1 | tee -p -a "$home/logs/deploy.log" || status="${PIPESTATUS[0]}"
  exit "$status"
fi

# 08:00–14:00 in Tashkent (a fixed +05:00) is when cooks publish menus and customers order.
hhmm="${PREPPA_TASHKENT_HHMM:-$(date -u -d '+5 hours' +%H%M)}"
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
  [ -n "${PREPPA_COMPOSE_OVERRIDE:-}" ] && files+=(-f "$PREPPA_COMPOSE_OVERRIDE")
  IMAGE_TAG="$tag" PREPPA_REGISTRY="$registry" docker compose -p "$project" --env-file "$home/.env" "${files[@]}" "$@"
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

# A deploy command of the release (`backup`, `migrate`), logged in as the database's owner: the `commands` service, or
# `api` in a release from before it.
command_of() {
  local tag="$1" service=api services
  shift
  services="$(compose "$tag" --profile commands config --services)"
  if grep -qx commands <<<"$services"; then service=commands; fi
  compose "$tag" run --rm -T --no-deps "$service" "$@"
}

# The images a release's compose file names, one a line.
images_of() { compose "$1" config --images; }

record() {
  local new="$1" old="$2"
  printf '%s\n' "$old" >"$home/state/previous"
  printf '%s\n' "$new" >"$home/state/current"
}

# Only the current and the previous release keep their images and directories. Of the images we do not build a release
# that goes takes along those that neither kept release names: by their exact names, for another project on this machine
# may have other versions of them. Never --force: Docker then keeps an image that a container uses.
clean_up() {
  local keep_current keep_previous
  keep_current="$(cat "$home/state/current" 2>/dev/null || true)"
  keep_previous="$(cat "$home/state/previous" 2>/dev/null || true)"
  docker image ls --format '{{.Repository}} {{.Tag}}' \
    | while read -r repository tag; do
        case "$repository" in
          "$registry/preppa-api" | "$registry/preppa-caddy") ;;
          *) continue ;;
        esac
        if [ "$tag" != "$keep_current" ] && [ "$tag" != "$keep_previous" ]; then
          docker image rm "$repository:$tag" >/dev/null || log "warning: could not remove $repository:$tag"
        fi
      done
  docker image prune --force >/dev/null || log "warning: docker image prune failed"
  local dir name image kept
  kept="$(images_of "$keep_current")" || return 1
  if [ -f "$home/releases/$keep_previous/docker-compose.yml" ]; then
    kept+=$'\n'"$(images_of "$keep_previous")" || return 1
  fi
  for dir in "$home"/releases/*/; do
    [ -d "$dir" ] || continue
    name="$(basename "$dir")"
    if [ "$name" != "$keep_current" ] && [ "$name" != "$keep_previous" ]; then
      images_of "$name" | while read -r image; do
        if ! grep -qxF -- "$image" <<<"$kept" && docker image inspect "$image" >/dev/null 2>&1; then
          docker image rm "$image" >/dev/null || log "warning: could not remove $image"
        fi
      done
      rm -rf "$dir"
    fi
  done
}

if [ "$rollback" = yes ]; then
  [ -n "$previous" ] && [ -f "$home/releases/$previous/docker-compose.yml" ] || fail "no previous release to roll back to"
  [ "$previous" != "$current" ] || fail "no older release here: state/previous names the running one; deploy the older commit by its sha"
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
pull() {
  local config=()
  [ -z "${PREPPA_PULL_DOCKER_CONFIG:-}" ] || config=(--config "$PREPPA_PULL_DOCKER_CONFIG")
  docker "${config[@]}" pull --quiet "$1" >/dev/null
}
for image in preppa-api preppa-caddy; do
  pull "$registry/$image:$sha" && continue
  # The server keeps no registry login; the running release (deployed again for a changed .env) has its images here.
  [ "$sha" = "$current" ] && docker image inspect "$registry/$image:$sha" >/dev/null 2>&1 \
    || fail "pull of $image:$sha failed; nothing changed"
  log "$image:$sha was not pulled: using the local image"
done

# 3. The release's own compose file (and scripts) from its API image.
release="$home/releases/$sha"
rm -rf "$release.tmp"
mkdir -p "$release.tmp"
container="$(docker create "$registry/preppa-api:$sha")"
docker cp --quiet "$container:/deploy/." "$release.tmp/" || { docker rm "$container" >/dev/null; fail "the image has no /deploy bundle"; }
docker rm "$container" >/dev/null
rm -rf "$release"
mv "$release.tmp" "$release"

# 4. Backup with the new image's tools (and PostgreSQL up first: the very first deploy starts it here, and a release
# that describes its container in a new way replaces it here).
if ! compose "$sha" up -d --wait --wait-timeout 120 postgres; then
  if [ -n "$current" ] && [ "$sha" != "$current" ] && [ -f "$home/releases/$current/docker-compose.yml" ]; then
    # The running API needs its database back.
    compose "$current" up -d --wait --wait-timeout 120 postgres \
      || fail "PostgreSQL came up neither as $sha nor as $current describes it: see docs/deploy/DEPLOY.md"
  fi
  fail "PostgreSQL did not come up as $sha describes it; the old release ${current:-none} still runs"
fi
command_of "$sha" backup --label "${sha:0:12}" || fail "backup failed; nothing changed"

# 5. Migrations (and the API's restricted database role, when .env has its password), while the old API still serves.
command_of "$sha" migrate \
  || fail "migration failed; the old release ${current:-none} still runs (a failed migration rolled back its own transaction; see docs/deploy/DEPLOY.md)"

# 6. Start and check.
deployed=no
if start "$sha"; then
  if compose "$sha" exec -T api dotnet Preppa.Api.dll check-webhook --wait-seconds 30; then
    deployed=yes
  else
    log "the platform bot's webhook check failed"
  fi
else
  log "$sha did not come up healthy"
fi

if [ "$deployed" = no ]; then
  # 7. Back to the previous release: its compose file and its images are still here.
  if [ "$sha" = "$current" ]; then
    # The same release ran a minute ago: what changed is .env, and an older release would read the same file.
    log "$sha was already running before this: undo the last change in $home/.env and run the same command again"
  elif [ -n "$current" ] && [ -f "$home/releases/$current/docker-compose.yml" ]; then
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

# The running release deployed again: "previous" still names the older one, which --rollback starts and clean_up keeps.
[ "$sha" = "$current" ] || record "$sha" "$current"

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
