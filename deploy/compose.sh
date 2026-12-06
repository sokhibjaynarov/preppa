#!/usr/bin/env bash
# docker compose for this checkout's deploy/.env: docker-compose.yml, plus docker-compose.tunnel.yml when deploy/.env
# has DEPLOY_TARGET=tunnel (a test server behind a Cloudflare Tunnel, docs/DEPLOY-TEST.md).
# Usage: deploy/compose.sh <compose arguments…>, e.g. deploy/compose.sh logs api
set -euo pipefail

deploy_dir="$(cd "$(dirname "$0")" && pwd)"
env_file="$deploy_dir/.env"

target=""
if [ -f "$env_file" ]; then
  # Only this key is read; quotes and Windows line endings are tolerated.
  target=$(grep -E '^DEPLOY_TARGET=' "$env_file" | tail -n 1 | cut -d= -f2- | tr -d '\r"'"'" | xargs || true)
fi

files=(-f "$deploy_dir/docker-compose.yml")
case "$target" in
  "" | caddy) ;;
  tunnel) files+=(-f "$deploy_dir/docker-compose.tunnel.yml") ;;
  *)
    echo "DEPLOY_TARGET must be empty, caddy or tunnel (got '$target')" >&2
    exit 2
    ;;
esac

exec docker compose "${files[@]}" "$@"
