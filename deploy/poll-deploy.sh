#!/usr/bin/env bash
# Pull-based auto deploy for a test server without a public IP (docs/DEPLOY-TEST.md, "B variant"): GitHub cannot reach
# the machine, so the machine asks GitHub. A systemd timer (deploy/systemd/oshpazim-deploy.timer) runs this every
# 2 minutes. It deploys the newest commit of the staging branch (OSHPAZIM_DEPLOY_BRANCH, default staging; master goes to
# production) once CI's workflow run for that commit's push has finished green (backend, web, compose; the skipped jobs
# do not count against it).
#
# Usage: deploy/poll-deploy.sh            one check, deploy if there is a new green commit
#        deploy/poll-deploy.sh --retry    also retry a commit whose deploy failed before
#
# Token: a fine-grained GitHub token for this repository only, read-only (Contents: Read, Actions: Read), in
# ~/.config/oshpazim-deploy/github-token (mode 600), or the file named by OSHPAZIM_DEPLOY_TOKEN_FILE. The token is never
# printed and never put on a command line (curl reads the header from a pipe).
set -euo pipefail

main() {
  local repo="sokhibjaynarov/oshpazim"
  local workflow="ci.yml"
  local token_file="${OSHPAZIM_DEPLOY_TOKEN_FILE:-$HOME/.config/oshpazim-deploy/github-token}"
  local state_dir="${XDG_STATE_HOME:-$HOME/.local/state}/oshpazim-deploy"
  local branch="${OSHPAZIM_DEPLOY_BRANCH:-staging}"
  local retry=no
  [ "${1:-}" = "--retry" ] && retry=yes

  if [ ! -r "$token_file" ]; then
    echo "token file $token_file is missing (docs/DEPLOY-TEST.md)" >&2
    exit 1
  fi
  if ! [[ "$branch" =~ ^[A-Za-z0-9._-]{1,100}$ ]]; then
    echo "OSHPAZIM_DEPLOY_BRANCH must be a plain branch name" >&2
    exit 2
  fi
  mkdir -p "$state_dir"

  # One run at a time: a deploy takes minutes, longer than the timer's interval.
  exec 9>"$state_dir/lock"
  if ! flock --nonblock 9; then
    echo "another deploy check is running"
    exit 0
  fi

  local sha
  sha=$(github "repos/$repo/commits/$branch" | json 'd["sha"]')
  if ! [[ "$sha" =~ ^[0-9a-f]{40}$ ]]; then
    echo "unexpected $branch sha from GitHub" >&2
    exit 1
  fi

  if [ "$(cat "$state_dir/deployed" 2>/dev/null || true)" = "$sha" ]; then
    exit 0
  fi
  if [ "$retry" = no ] && [ "$(cat "$state_dir/failed" 2>/dev/null || true)" = "$sha" ]; then
    exit 0
  fi

  # The push run of ci.yml for this exact commit (a re-run keeps the same run id, so the newest is enough).
  local run
  run=$(github "repos/$repo/actions/workflows/$workflow/runs?head_sha=$sha&event=push&per_page=1" \
    | json 'r = d["workflow_runs"]; print(r[0]["status"] + " " + str(r[0]["conclusion"]) if r else "none none", end="")' raw)
  local status="${run% *}" conclusion="${run#* }"

  if [ "$status" != "completed" ]; then
    # Not started yet (none) or still running: the next tick looks again.
    return 0
  fi
  if [ "$conclusion" != "success" ]; then
    if [ "$(cat "$state_dir/skipped" 2>/dev/null || true)" != "$sha" ]; then
      echo "$branch $sha: CI concluded '$conclusion', not deploying"
      echo "$sha" >"$state_dir/skipped"
    fi
    return 0
  fi

  echo "$branch $sha: CI green, deploying"
  local repo_dir
  repo_dir="$(cd "$(dirname "$0")/.." && pwd)"
  # deploy.sh checks the commit out (git writes new files, so the running script is not changed under bash), starts
  # the stack and runs deploy/health.sh.
  if "$repo_dir/deploy/deploy.sh" "$sha"; then
    echo "$sha" >"$state_dir/deployed"
    rm -f "$state_dir/failed"
  else
    echo "$sha" >"$state_dir/failed"
    echo "deploy of $sha failed; it is not retried until a new commit or deploy/poll-deploy.sh --retry" >&2
    exit 1
  fi
}

# GET https://api.github.com/<path> with the token; the Authorization header comes from a pipe, not argv.
github() {
  curl --fail --silent --show-error --max-time 30 \
    -H @<(printf 'Authorization: Bearer %s\n' "$(tr -d '\r\n' <"$token_file")") \
    -H "Accept: application/vnd.github+json" \
    -H "X-GitHub-Api-Version: 2022-11-28" \
    "https://api.github.com/$1"
}

# Reads JSON on stdin as d; prints the expression's value, or with "raw" runs the code as is.
json() {
  if [ "${2:-}" = "raw" ]; then
    python3 -I -c "import json, sys; d = json.load(sys.stdin); $1"
  else
    python3 -I -c "import json, sys; d = json.load(sys.stdin); print($1, end='')"
  fi
}

main "$@"
