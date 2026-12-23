#!/usr/bin/env bash
# deploy/prod/update.sh refuses before touching Docker: a malformed sha (exit 2) and the 08:00-14:00 Tashkent window
# without --force (exit 3). A stub docker then walks the ways a deploy of the running release (after a change of .env)
# and a rollback can go wrong, and what a deploy removes from the server. No Docker needed.
# Usage: deploy/tests/update-args.sh
set -euo pipefail

repo="$(cd "$(dirname "$0")/../.." && pwd)"
home="$(mktemp -d)"
trap 'rm -rf "$home"' EXIT
sha=0123456789abcdef0123456789abcdef01234567
failures=0

expect() { # expect <status> <hhmm> <args…>
  local want="$1" hhmm="$2" status=0
  shift 2
  PREPPA_HOME="$home" PREPPA_TASHKENT_HHMM="$hhmm" "$repo/deploy/prod/update.sh" "$@" >/dev/null 2>&1 || status=$?
  if [ "$status" -eq "$want" ]; then
    echo "ok   $hhmm $* → $status"
  else
    echo "FAIL $hhmm $* → $status, expected $want"
    failures=$((failures + 1))
  fi
}

expect 2 2000
expect 2 2000 "${sha:0:12}"
expect 2 2000 "$sha" "$sha"
expect 2 2000 "$sha" --rollback
expect 2 2000 --bogus
expect 3 0800 "$sha"
expect 3 1159 "$sha"
expect 3 1359 --rollback
# Outside the window, or forced, it goes on and stops at the missing .env (exit 1): past the checks above.
expect 1 1400 "$sha"
expect 1 0759 "$sha"
expect 1 1000 "$sha" --force

# A stub docker: it writes its arguments to $home/docker.log, hands out a release bundle, and fails a call whose
# arguments match $STUB_FAIL. What a release's compose file names is in `images` next to it; the server has the images
# listed in $home/images, and those in $home/images.used are a container's, which Docker does not remove.
mkdir "$home/bin"
cat >"$home/bin/docker" <<'STUB'
#!/usr/bin/env bash
printf '%s\n' "$*" >>"$STUB_LOG"
if [ -n "${STUB_FAIL:-}" ] && [[ "$*" =~ $STUB_FAIL ]]; then exit 1; fi
server="${STUB_LOG%/*}/images"
case "$1 $2" in
  "create "*) echo stub-container ;;
  "cp "*)
    echo 'services: {}' >"${!#}/docker-compose.yml"
    printf '%s\n' ${STUB_IMAGES:-} >"${!#}/images"
    ;;
  "compose "*)
    [[ "$*" != *"config --services" ]] || printf '%s\n' api ${STUB_SERVICES:-}
    if [[ "$*" =~ ([^ ]+)/docker-compose.yml\ config\ --images$ ]]; then cat "${BASH_REMATCH[1]}/images"; fi
    ;;
  "image ls") sed 's/:\([^:]*\)$/ \1/' "$server" ;;
  "image inspect") [ ! -s "$server" ] || grep -qxF -- "$3" "$server" ;;
  "image rm")
    for image in "${@:3}"; do
      grep -qxF -- "$image" "$server" || { echo "Error: No such image: $image" >&2; exit 1; }
      ! grep -qxF -- "$image" "$server.used" || { echo "Error: conflict: container 1 is using $image" >&2; exit 1; }
      grep -vxF -- "$image" "$server" >"$server.new"
      mv "$server.new" "$server"
    done
    ;;
esac
STUB
chmod 755 "$home/bin/docker"
echo "POSTGRES_USER=preppa" >"$home/.env"

old=1111111111111111111111111111111111111111
calls() { grep -c -- "$1" "$home/docker.log" || true; }
state() { printf '%s %s' "$(cat "$home/state/current")" "$(cat "$home/state/previous")"; }
# deployed <current> <previous>: a server with these two releases.
deployed() {
  rm -rf "$home/releases" "$home/state"
  mkdir -p "$home/releases/$1" "$home/releases/$2" "$home/state"
  touch "$home/releases/$1/"{docker-compose.yml,images} "$home/releases/$2/"{docker-compose.yml,images}
  echo "$1" >"$home/state/current"
  echo "$2" >"$home/state/previous"
  : >"$home/docker.log"
  : >"$home/images"
  : >"$home/images.used"
}
run() { # run <args…>: update.sh with the stub; its output in $output, its exit code in $status
  status=0
  output="$(PATH="$home/bin:$PATH" STUB_LOG="$home/docker.log" PREPPA_HOME="$home" PREPPA_TASHKENT_HHMM=2000 \
    "$repo/deploy/prod/update.sh" "$@" 2>&1)" || status=$?
}
check() { # check <what> <test>
  if eval "$2"; then
    echo "ok   $1"
  else
    echo "FAIL $1 (exit $status, state $(state)): $output"
    failures=$((failures + 1))
  fi
}

deployed "$sha" "$old"
run "$sha" --force
check "the running release again: previous stays" '[ "$status" -eq 0 ] && [ "$(state)" = "$sha $old" ] && [ -d "$home/releases/$old" ]'

deployed "$sha" "$old"
STUB_FAIL='up -d --wait --wait-timeout 180' run "$sha" --force
check "the running release again, not healthy: says what to undo, starts nothing twice" \
  '[ "$status" -eq 1 ] && [ "$(state)" = "$sha $old" ] && [ "$(calls "--wait-timeout 180")" -eq 1 ] && [[ "$output" == *"undo the last change in $home/.env"* ]]'

deployed "$sha" "$old"
STUB_FAIL='pull' run "$sha" --force
check "the running release again, no registry login: local images" '[ "$status" -eq 0 ] && [ "$(state)" = "$sha $old" ]'

deployed "$old" "$sha"
STUB_FAIL='pull' run 2222222222222222222222222222222222222222
check "a new release without its images: nothing changes" \
  '[ "$status" -eq 1 ] && [ "$(state)" = "$old $sha" ] && [ "$(calls compose)" -eq 0 ]'

# A release may describe PostgreSQL's container in a new way, so step 4 replaces the one the running API uses.
deployed "$old" "$sha"
new=2222222222222222222222222222222222222222
STUB_FAIL="releases/$new/.*up -d --wait --wait-timeout 120 postgres" run "$new"
check "PostgreSQL does not start as the new release describes it: started again as the running one does" \
  '[ "$status" -eq 1 ] && [ "$(state)" = "$old $sha" ] && [ "$(calls "releases/$old/docker-compose.yml up -d --wait --wait-timeout 120 postgres")" -eq 1 ] && [ "$(calls migrate)" -eq 0 ]'

# Backup and migrations log in as the database's owner: the release's `commands` service, `api` in a release without one.
deployed "$old" "$sha"
STUB_SERVICES="caddy commands postgres" run "$new"
check "backup and migrate run in the release's commands service" \
  '[ "$status" -eq 0 ] && [ "$(calls "--no-deps commands backup")" -eq 1 ] && [ "$(calls "--no-deps commands migrate")" -eq 1 ]'
deployed "$old" "$sha"
STUB_SERVICES="caddy postgres" run "$new"
check "in the api service of a release without one" \
  '[ "$status" -eq 0 ] && [ "$(calls "--no-deps api backup")" -eq 1 ] && [ "$(calls "--no-deps api migrate")" -eq 1 ]'

# Written by an update.sh that recorded a re-deploy as "previous": there is nothing older to start.
deployed "$sha" "$sha"
run --rollback
check "--rollback to the running release is refused" \
  '[ "$status" -eq 1 ] && [ "$(calls compose)" -eq 0 ] && [[ "$output" == *"no older release"* ]]'

deployed "$sha" "$old"
run --rollback
check "--rollback swaps the two" '[ "$status" -eq 0 ] && [ "$(state)" = "$old $sha" ]'

# What a deploy removes: $old goes, and with it what only $old named. The machine has another project's images too, of
# the same repositories.
ours() { printf 'ghcr.io/sokhibjaynarov/preppa-%s\n' "api:$1" "caddy:$1"; }
foreign="postgres:16-alpine cloudflare/cloudflared:2025.1.0 busybox:latest"
three_releases() {
  deployed "$sha" "$old"
  { ours "$old"; printf '%s\n' postgres:18.7-trixie cloudflare/cloudflared:2026.12.0; } >"$home/releases/$old/images"
  { ours "$sha"; printf '%s\n' postgres:18.8-trixie cloudflare/cloudflared:2026.12.0; } >"$home/releases/$sha/images"
  STUB_IMAGES="$(ours "$new") postgres:18.9-trixie cloudflare/cloudflared:2027.1.0"
  printf '%s\n' $STUB_IMAGES $foreign | sort -u - "$home/releases/$old/images" "$home/releases/$sha/images" >"$home/images"
  export STUB_IMAGES
  before="$(cat "$home/images")"
}
gone() { comm -23 <(printf '%s\n' "$before") "$home/images" | tr '\n' ' '; }

three_releases
run "$new"
check "the release that goes takes along its images, PostgreSQL's too, but none that a kept release names or that is not ours" \
  '[ "$status" -eq 0 ] && [ "$(gone)" = "$(ours "$old" | tr "\n" " ")postgres:18.7-trixie " ] && [ ! -d "$home/releases/$old" ] && [[ "$output" != *warning* ]]'

three_releases
echo postgres:18.7-trixie >"$home/images.used"
run "$new"
check "an image that a container uses stays: Docker is asked without --force" \
  '[ "$status" -eq 0 ] && [ "$(gone)" = "$(ours "$old" | tr "\n" " ")" ] && [ "$(calls "image rm.*\(-f\|--force\)")" -eq 0 ] && [[ "$output" == *"warning: could not remove postgres:18.7-trixie"* ]]'

three_releases
STUB_FAIL="releases/$sha/docker-compose.yml config --images" run "$new"
check "what a kept release names cannot be read: no such image is removed, the deploy is good" \
  '[ "$status" -eq 0 ] && [ "$(state)" = "$new $sha" ] && [ "$(gone)" = "$(ours "$old" | tr "\n" " ")" ] && [[ "$output" == *"warning: clean-up failed"* ]]'

[ "$failures" -eq 0 ] || { echo "$failures failure(s)"; exit 1; }
echo "update.sh argument checks ok"
