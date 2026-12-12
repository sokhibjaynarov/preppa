#!/usr/bin/env bash
# deploy/prod/update.sh refuses before touching Docker: a malformed sha (exit 2) and the 08:00-14:00 Tashkent window
# without --force (exit 3). No Docker needed. Usage: deploy/tests/update-args.sh
set -euo pipefail

repo="$(cd "$(dirname "$0")/../.." && pwd)"
home="$(mktemp -d)"
trap 'rm -rf "$home"' EXIT
sha=0123456789abcdef0123456789abcdef01234567
failures=0

expect() { # expect <status> <hhmm> <args…>
  local want="$1" hhmm="$2" status=0
  shift 2
  OSHPAZIM_HOME="$home" OSHPAZIM_TASHKENT_HHMM="$hhmm" "$repo/deploy/prod/update.sh" "$@" >/dev/null 2>&1 || status=$?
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

[ "$failures" -eq 0 ] || { echo "$failures failure(s)"; exit 1; }
echo "update.sh argument checks ok"
