#!/usr/bin/env bash
# .github/scripts/changed-areas.sh: which paths let a pull request leave out the backend's full tests or the Mini App's
# e2e tests; every file of web/ and docs/ that a test of the API or the infrastructure reads runs those tests; and it
# takes the paths of a pull request from its merge commit, not from what the base branch got meanwhile.
# Needs git, no Docker, no network. Usage: deploy/tests/changed-areas.sh
set -euo pipefail

repo="$(cd "$(dirname "$0")/../.." && pwd)"
script="$repo/.github/scripts/changed-areas.sh"
work="$(mktemp -d)"
trap 'cd / && rm -rf "$work"' EXIT
failures=0

report() { # <name> <expected> <actual>
  if [ "$2" = "$3" ]; then
    echo "ok   $1"
  else
    echo "FAIL $1: expected \"$2\", got \"$3\""
    failures=$((failures + 1))
  fi
}
areas() { "$script" --paths | sed 's/.*=//' | paste -s -d ' '; }
check() { # <backend> <miniapp_e2e> <path...>
  local expected="$1 $2"
  shift 2
  report "$expected: $*" "$expected" "$(printf '%s\n' "$@" | areas)"
}

check full no src/Api/Program.cs
check full no src/Domain/Preppa.Domain.csproj Directory.Packages.props
check full no tests/fixtures/delivery-quote.json
check full no web/contract/openapi.json
check full no web/admin/src/i18n/uz.ts
check full no deploy/tests/restore-locked.sh
check full yes web/miniapp/src/i18n/uz.ts
check full yes src/Api/Program.cs web/miniapp/src/main.tsx
check repository yes web/miniapp/src/main.tsx
check repository yes web/miniapp/package-lock.json
check repository yes web/scripts/bundle-chunks.mjs
check repository no web/admin/src/main.tsx web/landing/src/pages/index.astro
check repository no docs/SPEC.md CLAUDE.md src/Api/Admin/CLAUDE.md
check repository no deploy/caddy/Caddyfile
# Not named in the script: both.
check full yes .github/workflows/ci.yml
check full yes .nvmrc
check full yes web/new-app/index.html
check full yes docs/SPEC.md something-new.txt
report 'no path at all runs everything' 'full yes' "$(areas </dev/null)"

# Path.Combine(root, "web", "admin", …) in a test that a change of the web apps or the docs would otherwise leave out.
# tests/Domain.Tests always runs.
reads=0
while IFS= read -r read_path; do
  reads=$((reads + 1))
  report "the backend's tests read $read_path" full "$(areas <<<"$read_path/file" | cut -d ' ' -f 1)"
done < <(cd "$repo" && git grep -hoE '"(web|docs)"(, "[^"]+")+' -- 'tests/*.cs' ':!tests/Domain.Tests' | sed 's/", "/\//g; s/"//g' | sort -u)
[ "$reads" -gt 0 ] || { echo "FAIL no test that reads web/ found: does this test still find them?"; failures=$((failures + 1)); }

# A pull request of its own: the base gets another change after the branch was made, and a file moves.
cd "$work"
g() { git -c user.name=test -c user.email=test@example.test -c commit.gpgsign=false "$@"; }
g init --quiet --initial-branch=base .
mkdir -p docs src web/miniapp
echo 1 >src/moved.cs
g add --all && g commit --quiet --message first
g switch --quiet --create change
echo 1 >docs/page.md
g add --all && g commit --quiet --message docs
g switch --quiet base
echo 1 >web/miniapp/other.ts
g add --all && g commit --quiet --message other
g switch --quiet --detach base
g merge --quiet --no-ff --message merge change
report 'a pull request does not count the changes of its base' 'repository no' "$("$script" | sed 's/.*=//' | paste -s -d ' ')"

g switch --quiet change
mv src/moved.cs docs/moved.cs
g add --all && g commit --quiet --message move
g switch --quiet --detach base
g merge --quiet --no-ff --message merge change
report 'a moved file counts where it was' 'full no' "$("$script" | sed 's/.*=//' | paste -s -d ' ')"

g switch --quiet base
status=0
"$script" >/dev/null 2>&1 || status=$?
report 'a commit that is not a merge is refused' 1 "$status"

[ "$failures" -eq 0 ] || { echo "$failures check(s) failed" >&2; exit 1; }
