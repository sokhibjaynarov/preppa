#!/usr/bin/env bash
# deploy/prod/ssh-deploy.sh, the deploy key's forced command: only a bare 40-character lowercase hex sha reaches
# update.sh; every other SSH_ORIGINAL_COMMAND is refused (exit 2), logged, and update.sh never runs.
# A stand-in update.sh records its arguments. No Docker needed. Usage: deploy/tests/ssh-deploy.sh
set -euo pipefail

repo="$(cd "$(dirname "$0")/../.." && pwd)"
home="$(mktemp -d)"
trap 'rm -rf "$home"' EXIT
printf '#!/bin/sh\necho "$@" >>"%s/called"\n' "$home" >"$home/update.sh"
chmod +x "$home/update.sh"

sha=0123456789abcdef0123456789abcdef01234567
failures=0

run() { # run <request> → exit status; stdin is empty (no GHCR token)
  OSHPAZIM_HOME="$home" SSH_ORIGINAL_COMMAND="$1" SSH_CLIENT="203.0.113.7 51234 22" \
    "$repo/deploy/prod/ssh-deploy.sh" </dev/null >/dev/null 2>&1
}

expect_rejected() {
  local request="$1" status=0
  rm -f "$home/called"
  run "$request" || status=$?
  if [ "$status" -ne 2 ] || [ -e "$home/called" ]; then
    echo "FAIL rejected expected (status $status): $(printf '%q' "$request")"
    failures=$((failures + 1))
  elif ! tail -n 1 "$home/logs/ssh-deploy.log" | grep -q '^[0-9TZ:-]* rejected from 203.0.113.7: '; then
    echo "FAIL not logged: $(printf '%q' "$request")"
    failures=$((failures + 1))
  else
    echo "ok   rejected $(printf '%q' "$request")"
  fi
}

# Accepted: the sha only, passed through unchanged.
rm -f "$home/called"
if run "$sha" && [ "$(cat "$home/called")" = "$sha" ]; then
  echo "ok   accepted the bare sha"
else
  echo "FAIL the bare sha did not reach update.sh"
  failures=$((failures + 1))
fi

expect_rejected ""
expect_rejected "${sha:0:39}"
expect_rejected "${sha}0"
expect_rejected "$(tr a-f A-F <<<"$sha")"
expect_rejected "$sha --force"
expect_rejected "--rollback"
expect_rejected " $sha"
expect_rejected "$sha "
expect_rejected "$sha"$'\n'"id"
expect_rejected "$sha; rm -rf /"
expect_rejected "$sha && id"
expect_rejected '$(id)'
expect_rejected "\`id\`"
expect_rejected "bash -i"
expect_rejected "scp -t /opt/oshpazim"
expect_rejected "rsync --server . /"
expect_rejected "0123456789abcdef0123456789abcdef0123456g"

# The log escapes what it records: no raw newline from a request.
if grep -c '' "$home/logs/ssh-deploy.log" | grep -qx "$(( $(grep -c 'rejected\|accepted' "$home/logs/ssh-deploy.log") ))"; then
  echo "ok   one log line per request"
else
  echo "FAIL a request broke the log into several lines"
  failures=$((failures + 1))
fi

[ "$failures" -eq 0 ] || { echo "$failures failure(s)"; exit 1; }
echo "ssh-deploy.sh ok"
