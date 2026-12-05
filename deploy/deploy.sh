#!/usr/bin/env bash
# Deploys one commit on the test server (docs/DEPLOY-TEST.md): CI's deploy job runs it over SSH after a green master.
# Usage: deploy/deploy.sh <40-character commit SHA>
# Builds the images on the server, starts the stack (the API applies migrations on start) and waits until it is healthy.
set -euo pipefail

sha="${1:-}"
if ! [[ "$sha" =~ ^[0-9a-f]{40}$ ]]; then
  echo "usage: deploy/deploy.sh <40-character commit sha>" >&2
  exit 2
fi

cd "$(dirname "$0")/.."

echo "deploying $sha"
git fetch --quiet origin
git checkout --quiet --detach "$sha"

docker compose -f deploy/docker-compose.yml up -d --build --wait --wait-timeout 300

# Only the domain is read from deploy/.env; nothing from it is printed.
api_domain=$(grep -E '^API_DOMAIN=' deploy/.env | tail -n 1 | cut -d= -f2-)
curl --fail --silent --show-error "https://$api_domain/health/ready"
echo
echo "deployed $sha"
