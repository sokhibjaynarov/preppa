# syntax=docker/dockerfile:1
# Caddy with the production builds of the Mini App, the admin panel and the landing page (deploy/caddy/Caddyfile serves them).
# Build context is the repository root: docker build -f deploy/caddy/Dockerfile .
# Its ignore file is deploy/caddy/Dockerfile.dockerignore (the root .dockerignore is the API image's).

# The builds are static files: build them on the build machine's platform, whatever the target platform is.
FROM --platform=$BUILDPLATFORM node:24-alpine AS miniapp
WORKDIR /web/miniapp
COPY web/miniapp/package.json web/miniapp/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY web/miniapp/ ./
COPY web/scripts/ ../scripts/
# The customer's link to the privacy policy: only when the landing below publishes it, that is with an operator.
ARG LANDING_SITE_URL=""
ARG LANDING_LEGAL_OPERATOR=""
ENV VITE_PRIVACY_URL=${LANDING_LEGAL_OPERATOR:+$LANDING_SITE_URL/privacy/}
# The Mini App and the cooks' sites; also checks their size budgets (scripts/bundle-size.mjs, scripts/store-size.mjs).
RUN npm run build

FROM --platform=$BUILDPLATFORM node:24-alpine AS admin
WORKDIR /web/admin
COPY web/admin/package.json web/admin/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY web/admin/ ./
COPY web/scripts/ ../scripts/
# Platform bot username (without @) for the Telegram Login Widget; empty shows a configuration warning on sign-in.
ARG PLATFORM_BOT_USERNAME=""
ENV VITE_PLATFORM_BOT_USERNAME=$PLATFORM_BOT_USERNAME
RUN npm run build

FROM --platform=$BUILDPLATFORM node:24-alpine AS landing
WORKDIR /web/landing
COPY web/landing/package.json web/landing/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY web/landing/ ./
# Astro reads PUBLIC_* at build time (web/landing/.env.example). The site URL is https://<LANDING_DOMAIN>.
ARG PLATFORM_BOT_USERNAME=""
ARG LANDING_SITE_URL=""
ARG LANDING_PRICE_MONTHLY=""
ARG LANDING_CONTACT_PHONE=""
ARG LANDING_CONTACT_TELEGRAM=""
ARG LANDING_CF_ANALYTICS_TOKEN=""
ARG LANDING_PAYMENT_APPS=""
ARG LANDING_LEGAL_OPERATOR=""
ARG LANDING_LEGAL_TIN=""
ARG LANDING_LEGAL_ADDRESS=""
ENV PUBLIC_PLATFORM_BOT_USERNAME=$PLATFORM_BOT_USERNAME \
    PUBLIC_SITE_URL=$LANDING_SITE_URL \
    PUBLIC_PRICE_MONTHLY=$LANDING_PRICE_MONTHLY \
    PUBLIC_CONTACT_PHONE=$LANDING_CONTACT_PHONE \
    PUBLIC_CONTACT_TELEGRAM=$LANDING_CONTACT_TELEGRAM \
    PUBLIC_CF_ANALYTICS_TOKEN=$LANDING_CF_ANALYTICS_TOKEN \
    PUBLIC_PAYMENT_APPS=$LANDING_PAYMENT_APPS \
    PUBLIC_LEGAL_OPERATOR=$LANDING_LEGAL_OPERATOR \
    PUBLIC_LEGAL_TIN=$LANDING_LEGAL_TIN \
    PUBLIC_LEGAL_ADDRESS=$LANDING_LEGAL_ADDRESS
# The landing build refuses to run without the bot username (every CTA links to the bot). A local stack without
# PLATFORM_BOT_USERNAME still starts: the landing domain then shows a one-line notice instead of the page.
RUN if [ -n "$PUBLIC_PLATFORM_BOT_USERNAME" ]; then npm run build; \
    else mkdir -p dist && printf '%s\n' '<!doctype html><meta charset="utf-8"><title>Preppa</title><p>Landing: PLATFORM_BOT_USERNAME is not set in deploy/.env.</p>' > dist/index.html; fi
# The policy's hashes of the inline scripts and styles in exactly these pages (deploy/caddy/Caddyfile imports them).
COPY deploy/caddy/csp-hashes.mjs /csp-hashes.mjs
RUN node /csp-hashes.mjs dist > /landing-csp.caddy

FROM caddy:2.11.9-alpine
COPY --from=miniapp /web/miniapp/dist /srv/app
COPY --from=miniapp /web/miniapp/dist-store /srv/store
COPY --from=admin /web/admin/dist /srv/admin
COPY --from=landing /web/landing/dist /srv/landing
COPY --from=landing /landing-csp.caddy /etc/caddy/landing-csp.caddy
COPY deploy/caddy/Caddyfile /etc/caddy/Caddyfile
