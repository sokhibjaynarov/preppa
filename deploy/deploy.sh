#!/usr/bin/env bash
# Deploys one commit on the test server (docs/DEPLOY-TEST.md).
# Usage: deploy/deploy.sh <40-character commit SHA>
# CI's deploy key may run nothing else: its authorized_keys line forces this script, and the SHA CI sends arrives in
# SSH_ORIGINAL_COMMAND.
# Builds the images on the server, starts the stack (the API applies migrations on start), waits until it is healthy
# and removes the images the previous deploy left behind.
set -euo pipefail

sha="${1:-${SSH_ORIGINAL_COMMAND:-}}"
if ! [[ "$sha" =~ ^[0-9a-f]{40}$ ]]; then
  echo "usage: deploy/deploy.sh <40-character commit sha>" >&2
  exit 2
fi

cd "$(dirname "$0")/.."

echo "deploying $sha"
git fetch --quiet origin
git checkout --quiet --detach "$sha"

docker compose -f deploy/docker-compose.yml up -d --build --wait --wait-timeout 300
deploy/health.sh deploy/.env

# Each build leaves the previous api and caddy images dangling; the free disk is 50 GB.
docker image prune --force >/dev/null
docker builder prune --force --keep-storage 5GB >/dev/null

echo "deployed $sha"
