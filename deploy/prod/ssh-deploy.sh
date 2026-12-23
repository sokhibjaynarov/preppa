#!/usr/bin/env bash
# The deploy key's forced command (docs/deploy/server-setup.md):
#   command="/opt/preppa/ssh-deploy.sh",restrict ssh-ed25519 AAAA… github-actions-deploy
# OpenSSH runs this whatever the client asked for and puts the request in SSH_ORIGINAL_COMMAND. Only a bare
# 40-character lowercase hex commit sha is accepted; anything else is refused and logged (time, client address and
# the request, escaped and cut to 200 characters) to logs/ssh-deploy.log and syslog.
#
# stdin: an optional GHCR token (the deploy job's GITHUB_TOKEN, packages: read) on its first line. It is used for a
# throwaway Docker login in a temporary config directory, only for update.sh's pulls, and removed afterwards; it is
# never written to the server's own Docker config, logged or put on a command line.
set -euo pipefail

home="${PREPPA_HOME:-/opt/preppa}"
request="${SSH_ORIGINAL_COMMAND-}"
client="${SSH_CLIENT:-local}"
client="${client%% *}"
mkdir -p "$home/logs"

if ! [[ "$request" =~ ^[0-9a-f]{40}$ ]]; then
  shown="$(printf '%q' "${request:0:200}")"
  line="$(date -u +%Y-%m-%dT%H:%M:%SZ) rejected from $client: $shown"
  printf '%s\n' "$line" >>"$home/logs/ssh-deploy.log"
  logger -t preppa-deploy "$line" 2>/dev/null || true
  echo "rejected: the deploy key only takes a 40-character commit sha" >&2
  exit 2
fi

sha="$request"
printf '%s accepted from %s: %s\n' "$(date -u +%Y-%m-%dT%H:%M:%SZ)" "$client" "$sha" >>"$home/logs/ssh-deploy.log"

token=""
IFS= read -r -t 10 token || true
pull_config=""
cleanup() {
  if [ -n "$pull_config" ]; then
    docker --config "$pull_config" logout ghcr.io >/dev/null 2>&1 || true
    rm -rf "$pull_config"
  fi
}
trap cleanup EXIT

if [ -n "$token" ]; then
  pull_config="$(mktemp -d)"
  chmod 700 "$pull_config"
  printf '%s' "$token" | docker --config "$pull_config" login ghcr.io --username github-actions --password-stdin >/dev/null
  token=""
fi

# update.sh writes logs/deploy.log itself and goes on when this connection is lost.
status=0
PREPPA_PULL_DOCKER_CONFIG="$pull_config" "$home/update.sh" "$sha" || status=$?
exit "$status"
