#!/usr/bin/env bash
# Readiness of the running stack through Caddy, from the server itself (deploy/deploy.sh runs it after `compose up`).
# Usage: deploy/health.sh [env file]  (default: deploy/.env next to this script)
# Connects to 127.0.0.1 with the API domain as the TLS name: no dependence on the server reaching its own public IP.
# Retries for about a minute: a first deploy or a new domain waits for its Let's Encrypt certificate.
set -euo pipefail

env_file="${1:-$(dirname "$0")/.env}"

# Only the domain is read; nothing from the file is printed. Quotes and Windows line endings are tolerated.
api_domain=$(grep -E '^API_DOMAIN=' "$env_file" | tail -n 1 | cut -d= -f2- | tr -d '\r"'"'" | xargs)
if [ -z "$api_domain" ]; then
  echo "API_DOMAIN is not set in $env_file" >&2
  exit 1
fi

# localhost and *.localhost get their certificate from Caddy's local CA, which this machine does not trust.
tls=()
case "$api_domain" in
  localhost | *.localhost) tls=(--insecure) ;;
esac

curl --fail --silent --show-error "${tls[@]}" \
  --retry 20 --retry-delay 3 --retry-all-errors \
  --resolve "$api_domain:443:127.0.0.1" \
  "https://$api_domain/health/ready"
echo
