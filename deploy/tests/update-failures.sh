#!/usr/bin/env bash
# What deploy/prod/update.sh does when a step of a new release fails (SPEC "Production deploy"): a failed backup stops
# it before `migrate` with the old release untouched; a failed `check-webhook` starts the previous release again. When
# whoever watched it is gone half-way (a cancelled workflow, a lost connection), it goes on to its end.
# A stub docker stands in for the images, so no Docker is needed (flock is: Linux). Usage: deploy/tests/update-failures.sh
set -euo pipefail

repo="$(cd "$(dirname "$0")/../.." && pwd)"
home="$(mktemp -d)"
trap 'rm -rf "$home"' EXIT
sha=0123456789abcdef0123456789abcdef01234567
new=2222222222222222222222222222222222222222
failures=0

mkdir "$home/bin"
cat >"$home/bin/docker" <<'STUB'
#!/usr/bin/env bash
printf '%s\n' "$*" >>"$STUB_LOG"
if [ -n "${STUB_FAIL:-}" ] && [[ "$*" =~ $STUB_FAIL ]]; then exit 1; fi
case "$1" in
  create) echo stub-container ;;
  cp) echo 'services: {}' >"${!#}/docker-compose.yml" ;;
  compose)
    [[ "$*" != *"config --services" ]] || printf '%s\n' api ${STUB_SERVICES:-}
    [[ "$*" != *" up -d "* ]] || echo " Container stub-1 Recreated"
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
  touch "$home/releases/$1/docker-compose.yml" "$home/releases/$2/docker-compose.yml"
  echo "$1" >"$home/state/current"
  echo "$2" >"$home/state/previous"
  : >"$home/docker.log"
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

started() { calls "releases/$1/docker-compose.yml up -d --wait --wait-timeout 180"; }
line_of() { grep -n -m 1 -- "$1" "$home/docker.log" | cut -d: -f1; }

# The control: nothing fails, so the order is backup, migrate, start, webhook.
deployed "$sha" "$old"
run "$new"
check "a good release: backup, then migrate, then the start, then the webhook check" \
  '[ "$status" -eq 0 ] && [ "$(state)" = "$new $sha" ] && [ "$(line_of " backup")" -lt "$(line_of " migrate")" ] && [ "$(line_of " migrate")" -lt "$(line_of "releases/$new/docker-compose.yml up -d --wait --wait-timeout 180")" ] && [ "$(line_of "releases/$new/docker-compose.yml up -d --wait --wait-timeout 180")" -lt "$(line_of check-webhook)" ]'

deployed "$sha" "$old"
STUB_FAIL=' backup --label' run "$new"
check "a failed backup stops it: no migrate, nothing started, the state as it was" \
  '[ "$status" -eq 1 ] && [ "$(calls " backup --label")" -eq 1 ] && [ "$(calls " migrate")" -eq 0 ] && [ "$(calls "--wait-timeout 180")" -eq 0 ] && [ "$(state)" = "$sha $old" ] && [[ "$output" == *"backup failed; nothing changed"* ]]'

deployed "$sha" "$old"
STUB_FAIL='check-webhook' run "$new"
check "a failed webhook check rolls back: the previous release is started again, the state as it was" \
  '[ "$status" -eq 1 ] && [ "$(started "$new")" -eq 1 ] && [ "$(started "$sha")" -eq 1 ] && [ "$(line_of check-webhook)" -lt "$(line_of "releases/$sha/docker-compose.yml up -d --wait --wait-timeout 180")" ] && [ "$(state)" = "$sha $old" ] && [[ "$output" == *"rolled back to $sha; $new is not deployed"* ]]'

# The connection goes after the first line of output. A deploy that stopped there would leave the containers recreated,
# nothing started and nothing rolled back.
gone() { # gone <args…>: the pipe its output goes to closes (what sshd does when the client is gone)
  {
    status=0
    PATH="$home/bin:$PATH" STUB_LOG="$home/docker.log" PREPPA_HOME="$home" PREPPA_TASHKENT_HHMM=2000 \
      "$repo/deploy/prod/update.sh" "$@" 2>&1 || status=$?
    echo "$status" >"$home/status"
  } | head -n 1 >/dev/null || true
  status="$(cat "$home/status")"
}
hung_up() { # hung_up <args…>: started by hand in a terminal, and the terminal goes away
  status="$(PATH="$home/bin:$PATH" STUB_LOG="$home/docker.log" PREPPA_HOME="$home" PREPPA_TASHKENT_HHMM=2000 \
    python3 -I - "$repo/deploy/prod/update.sh" "$@" <<'PY'
import os, pty, sys

pid, terminal = pty.fork()
if pid == 0:
    os.execv(sys.argv[1], sys.argv[1:])
os.read(terminal, 1000)
os.close(terminal)
print(os.waitstatus_to_exitcode(os.waitpid(pid, 0)[1]))
PY
  )"
}
last_line() { tail -n 1 "$home/logs/deploy.log" 2>/dev/null | cut -d' ' -f2-; }

for lost in gone hung_up; do
  deployed "$sha" "$old"
  rm -f "$home/logs/deploy.log"
  "$lost" "$new"
  output="$(cat "$home/logs/deploy.log" 2>/dev/null || true)"
  check "$lost half-way: the deploy goes on to its end, and logs/deploy.log says so" \
    '[ "$status" -eq 0 ] && [ "$(state)" = "$new $sha" ] && [ "$(last_line)" = "deployed $new" ]'

  deployed "$sha" "$old"
  rm -f "$home/logs/deploy.log"
  STUB_FAIL='check-webhook' "$lost" "$new"
  output="$(cat "$home/logs/deploy.log" 2>/dev/null || true)"
  check "$lost half-way: a bad release is still rolled back" \
    '[ "$status" -eq 1 ] && [ "$(started "$sha")" -eq 1 ] && [ "$(state)" = "$sha $old" ] && [ "$(last_line)" = "rolled back to $sha; $new is not deployed" ]'
done

[ "$failures" -eq 0 ] || { echo "$failures failure(s)"; exit 1; }
echo "update.sh failure checks ok"
