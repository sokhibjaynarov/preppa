#!/usr/bin/env bash
# .github/scripts/secret-scan.sh with the pinned gitleaks on throwaway repositories: a bot token, a key of deploy/.env or
# a private key in the pushed commits fails the scan, also when a later commit removed it or only a merge brought it,
# and its value is never printed; this repository's own example and test values pass; what cannot be scanned is a
# failure, never "no secrets". No Docker; downloads gitleaks once. Usage: deploy/tests/secret-scan.sh
set -euo pipefail

repo="$(cd "$(dirname "$0")/../.." && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
failures=0
zeros=0000000000000000000000000000000000000000
export GIT_AUTHOR_NAME=test GIT_AUTHOR_EMAIL=test@example.test GIT_COMMITTER_NAME=test GIT_COMMITTER_EMAIL=test@example.test

# The stand-in curl: the release is downloaded once and handed out from then on; with $STUB_TAMPERED it is an archive
# whose gitleaks finds nothing.
mkdir "$work/bin" "$work/false"
printf '#!/bin/sh\nexit 0\n' >"$work/false/gitleaks"
chmod 755 "$work/false/gitleaks"
tar -czf "$work/tampered" -C "$work/false" gitleaks
cat >"$work/bin/curl" <<'STUB'
#!/usr/bin/env bash
arguments=("$@")
for i in "${!arguments[@]}"; do [ "${arguments[$i]}" != --output ] || output="${arguments[$((i + 1))]}"; done
if [ ! -s "$STUB_WORK/release" ]; then "$STUB_CURL" "$@" && cp "$output" "$STUB_WORK/release" || exit; fi
cp "$STUB_WORK/${STUB_TAMPERED:-release}" "$output"
STUB
chmod 755 "$work/bin/curl"
STUB_CURL="$(command -v curl)"
export STUB_CURL STUB_WORK="$work"

fresh() { # an empty repository with one commit
  rm -rf "$work/code"
  git init --quiet --initial-branch=main "$work/code"
  cd "$work/code"
  echo start >readme
  commit
}
commit() { git add --all && git commit --quiet --message change; }
head_of() { git rev-parse "${1:-HEAD}"; }
random() { # <characters> <length>
  LC_ALL=C tr -dc "$1" </dev/urandom | head -c "$2" || true
}
bot_token() { echo "$(random 1-9 10):AA$(random A-Za-z0-9_ 33)"; }
key() { head -c 32 /dev/urandom | base64; } # the command of CLAUDE.md, openssl rand -base64 32

scan() { # <before> <after>: the exit code in $status, the output in $work/output
  status=0
  PATH="$work/bin:$PATH" "$repo/.github/scripts/secret-scan.sh" "$1" "$2" >"$work/output" 2>&1 || status=$?
}
result() { # <ok?> <name>
  if [ "$1" = yes ]; then echo "ok   $2"; return; fi
  echo "FAIL $2 (exit $status)"
  sed 's/^/     | /' "$work/output"
  failures=$((failures + 1))
}
passes() { # <name>
  if [ "$status" -eq 0 ] && grep -q '^ok ' "$work/output"; then result yes "$1"; else result no "$1"; fi
}
# Exit 1 and the place of the secret, but not a piece of its value.
finds() { # <name> <file:line> <value>
  if [ "$status" -eq 1 ] && grep -qF -- "$2" "$work/output" && ! grep -qF -- "${3:0:12}" "$work/output"; then
    result yes "$1"
  else
    result no "$1"
  fi
}
refuses() { # <name>: exit 2, and not a word about "no secrets"
  if [ "$status" -eq 2 ] && ! grep -q '^ok ' "$work/output"; then result yes "$1"; else result no "$1"; fi
}

# --- what is a secret -------------------------------------------------------------------------------------------------
# One line of notes.txt each: <name>|<text before the value>|<value>|<text after it>.
secrets=(
  "the platform bot's token in deploy/.env|TELEGRAM_PLATFORM_BOT_TOKEN=|$(bot_token)|"
  "a bot token in a note|the second test bot: |$(bot_token)| (BotFather)"
  "a bot token in a Bot API address|curl https://api.telegram.org/bot|$(bot_token)|/getMe"
  "JWT_SIGNING_KEY|JWT_SIGNING_KEY=|$(key)|"
  "a key that starts with a sign|TELEGRAM_TOKEN_ENCRYPTION_KEY=|/$(key | cut -c2-)|"
  "a retired receipts key|RECEIPTS_PREVIOUS_ENCRYPTION_KEYS=1:|$(key)|"
  "a key without a name|the new one is |$(key)| since today"
  "a bot token with a comment that excuses it|BOT_TOKEN=|$(bot_token)| # gitleaks:allow"
  "R2_SECRET_ACCESS_KEY|R2_SECRET_ACCESS_KEY=|$(sha256sum <<<"gitleaks misses a few random hex values" | cut -c1-64)|"
  "CLOUDFLARE_TUNNEL_TOKEN|CLOUDFLARE_TUNNEL_TOKEN=|$(printf '{"a":"%s","s":"%s"}' "$(random 0-9a-f 32)" "$(key)" | base64 --wrap=0)|"
  "the age identity of the backups||AGE-SECRET-KEY-1$(random QPZRY9X8GF2TVDW0S3JN54KHCE6MUA7L 58)|"
)
fresh
before="$(head_of)"
for secret in "${secrets[@]}"; do
  IFS='|' read -r _ start value end <<<"$secret"
  echo "$start$value$end" >>notes.txt
done
ssh_key="$(head -c 300 /dev/urandom | base64)"
printf -- '-----BEGIN %s PRIVATE KEY-----\n%s\n-----END %s PRIVATE KEY-----\n' OPENSSH "$ssh_key" OPENSSH >id_deploy
commit
scan "$before" "$(head_of)"
line=0
for secret in "${secrets[@]}"; do
  line=$((line + 1))
  IFS='|' read -r name _ value _ <<<"$secret"
  finds "found: $name" "\"notes.txt\":$line " "$value"
done
finds "found: a private SSH key" '"id_deploy":1 ' "$ssh_key"

# --- where it can hide ------------------------------------------------------------------------------------------------
fresh
clean="$(head_of)"
token="$(bot_token)"
echo "bot: $token" >notes.txt && commit
leaked="$(head_of)"
rm notes.txt && commit
removed="$(head_of)"
echo more >>readme && commit
scan "$clean" "$(head_of)"
finds "found: removed again by a later commit of the same push" '"notes.txt":1 ' "$token"
scan "$leaked" "$(head_of)"
passes "a push is judged by its own commits, not by older ones"
scan "$zeros" "$removed"
finds "found: a new branch (no earlier end) is read from its start" '"notes.txt":1 ' "$token"
scan 0123456789abcdef0123456789abcdef01234567 "$removed"
finds "found: a force push whose old end is gone, too" '"notes.txt":1 ' "$token"

fresh
git switch --quiet --create side && echo side >side && commit
git switch --quiet main && echo main >main && commit
before="$(head_of)"
token="$(bot_token)"
git merge --quiet --no-commit side >/dev/null 2>&1 && echo "bot: $token" >notes.txt && commit
scan "$before" "$(head_of)"
finds "found: only the merge commit itself brings it" '"notes.txt":1 ' "$token"

# --- what is not a secret ---------------------------------------------------------------------------------------------
# All of this repository, with a real key beside the development one: only that key is reported.
fresh
before="$(head_of)"
git -C "$repo" ls-files -z | tar -C "$repo" --null --files-from=- --ignore-failed-read -cf - | tar -xf -
value="$(key)"
settings=src/Api/appsettings.Development.json
echo "\"JwtSigningKey\": \"$value\"" >>"$settings"
line="$(grep -nF "$value" "$settings" | cut -d: -f1)"
commit
scan "$before" "$(head_of)"
finds "found: a real key beside the development one" "\"$settings\":$line " "$value"
if [ "$(grep -c '^  "' "$work/output")" -eq 1 ]; then
  result yes "nothing else in this repository's $(git ls-files | wc -l) files: the example and test values pass"
else
  result no "nothing else in this repository's files: the example and test values pass"
fi

# --- what cannot be scanned -------------------------------------------------------------------------------------------
fresh
before="$(head_of)"
echo "bot: $(bot_token)" >notes.txt && commit
scan "$before" 0123456789abcdef0123456789abcdef01234567
refuses "refused: a commit that is not there"
git clone --quiet --depth 1 "file://$work/code" "$work/shallow"
cd "$work/shallow"
scan "$before" "$(head_of)"
refuses "refused: a checkout without its history"
cd "$work/code"
rm -rf "$work/shallow"
STUB_TAMPERED=tampered scan "$before" "$(head_of)"
refuses "refused: a gitleaks release with another checksum"
# git stops half-way (an object is missing). gitleaks alone says "no leaks found" and exits with 0.
object="$(git rev-parse HEAD:notes.txt)"
rm -f ".git/objects/${object:0:2}/${object:2}"
scan "$before" "$(head_of)"
refuses "refused: commits that git cannot read"

[ "$failures" -eq 0 ] || { echo "$failures check(s) failed" >&2; exit 1; }
echo "The secret scan finds the project's secrets and lets its test values pass."
