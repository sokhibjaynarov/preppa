#!/usr/bin/env bash
# Readiness of the running stack through Caddy (deploy/deploy.sh runs it after `compose up`).
# Usage: deploy/health.sh [env file]  (default: deploy/.env next to this script)
# DEPLOY_TARGET empty or caddy: connects to 127.0.0.1 with the API domain as the TLS name, so there is no dependence on
# the server reaching its own public IP. DEPLOY_TARGET=tunnel: the stack opens no host port, so the check goes the
# whole public way (Cloudflare → tunnel → Caddy → API). The name is resolved over DNS-over-HTTPS (1.1.1.1), not the
# machine's resolver: a home router keeps a "no such domain" answer for hours after a domain moves to Cloudflare or
# gets a new name, which would fail a deploy that is up.
# Retries for about a minute: a first deploy waits for its Let's Encrypt certificate or for the tunnel to connect.
set -euo pipefail

env_file="${1:-$(dirname "$0")/.env}"

# Only these keys are read; nothing from the file is printed. Quotes and Windows line endings are tolerated.
read_key() { grep -E "^$1=" "$env_file" | tail -n 1 | cut -d= -f2- | tr -d '\r"'"'" | xargs || true; }

api_domain=$(read_key API_DOMAIN)
if [ -z "$api_domain" ]; then
  echo "API_DOMAIN is not set in $env_file" >&2
  exit 1
fi
target=$(read_key DEPLOY_TARGET)

args=()
case "$target" in
  tunnel) args+=(--doh-url https://1.1.1.1/dns-query) ;;
  *)
    args+=(--resolve "$api_domain:443:127.0.0.1")
    # localhost and *.localhost get their certificate from Caddy's local CA, which this machine does not trust.
    case "$api_domain" in
      localhost | *.localhost) args+=(--insecure) ;;
    esac
    ;;
esac

curl --fail --silent --show-error "${args[@]}" \
  --retry 20 --retry-delay 3 --retry-all-errors \
  "https://$api_domain/health/ready"
echo
