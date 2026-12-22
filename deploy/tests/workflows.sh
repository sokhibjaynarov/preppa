#!/usr/bin/env bash
# The rules of .github/workflows: every Action is pinned to a commit, with its version in a comment (a tag can be moved
# to other code later; Dependabot updates both), and every workflow starts with read access to the code only: a job
# that needs more asks for it itself. No Docker, no network. Usage: deploy/tests/workflows.sh
set -euo pipefail

cd "$(dirname "$0")/../../.github/workflows"
failures=0
fail() {
  echo "FAIL $*"
  failures=$((failures + 1))
}

actions=0
for workflow in *.y*ml; do
  while IFS=: read -r number line; do
    actions=$((actions + 1))
    [[ "$line" =~ uses:\ [A-Za-z0-9_.-]+/[A-Za-z0-9_./-]+@[0-9a-f]{40}\ \#\ v[0-9]+\.[0-9]+\.[0-9]+$ ]] \
      || fail "$workflow:$number is not pinned to a commit with its version in a comment:$line"
  done < <(grep -nE '^[^#]*uses:' "$workflow" || true)

  top="$(awk '/^permissions:/ { on = 1; print; next } /^[^ #]/ { on = 0 } on && NF' "$workflow")"
  [ "$top" = $'permissions:\n  contents: read' ] \
    || fail "$workflow gives every job more than \"contents: read\" (or says nothing): ${top//$'\n'/;}"
done

[ "$actions" -gt 0 ] || fail "no Action found: does this test still read the workflows?"
[ "$failures" -eq 0 ] || { echo "$failures check(s) failed" >&2; exit 1; }
echo "All $actions uses of Actions are pinned; every workflow starts with read access only."
