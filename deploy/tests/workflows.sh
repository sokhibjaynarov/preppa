#!/usr/bin/env bash
# The rules of .github/workflows: every Action is pinned to a commit, with its version in a comment (a tag can be moved
# to other code later; Dependabot updates both), every workflow starts with read access to the code only: a job that
# needs more asks for it itself, a guide names every setting that a workflow reads, and the checks that the guide's
# branch rules require are jobs of CI.
# No Docker, no network. Usage: deploy/tests/workflows.sh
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

# A variable or a secret nobody has set is silently empty, so whoever sets the repository up must read about each.
guides=(../../docs/deploy/server-setup.md ../../docs/DEPLOY-TEST.md)
settings=0
while read -r name; do
  settings=$((settings + 1))
  grep -qwF -- "$name" "${guides[@]}" || fail "$name is read by a workflow, but no guide names it: ${guides[*]##*/}"
done < <(grep -ohE '(vars|secrets)\.[A-Z_]+' *.y*ml | sed 's/.*\.//' | grep -vx GITHUB_TOKEN | sort -u)

# GitHub waits for ever for a required check that no longer exists: no pull request could be merged.
jobs="$(sed -n 's/^    name: //p' ci.yml)"
for app in $(sed -nE 's/^ +app: \[(.*)\]$/\1/p' ci.yml | tr ',' ' '); do jobs+=$'\n'"Web $app"; done
checks=0
while read -r check; do
  checks=$((checks + 1))
  grep -qxF -- "$check" <<<"$jobs" \
    || fail "the branch rules in the guide require \"$check\", ci.yml has no such job: correct the guide and the ruleset on GitHub"
done < <(sed -nE 's/^.*"context": "([^"]+)".*$/\1/p' "${guides[0]}")

[ "$actions" -gt 0 ] || fail "no Action found: does this test still read the workflows?"
[ "$settings" -gt 0 ] || fail "no setting found: does this test still read the workflows?"
[ "$checks" -gt 0 ] || fail "no required check found: does this test still read the guide?"
[ "$failures" -eq 0 ] || { echo "$failures check(s) failed" >&2; exit 1; }
echo "All $actions uses of Actions are pinned; every workflow starts with read access only; the guides name all $settings settings and require $checks checks."
