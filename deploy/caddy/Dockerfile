# syntax=docker/dockerfile:1
# Caddy with the production builds of the Mini App and the admin panel (deploy/caddy/Caddyfile serves them).
# Build context is the repository root: docker build -f deploy/caddy/Dockerfile .
# Its ignore file is deploy/caddy/Dockerfile.dockerignore (the root .dockerignore is the API image's).

# The builds are static files: build them on the build machine's platform, whatever the target platform is.
FROM --platform=$BUILDPLATFORM node:24-alpine AS miniapp
WORKDIR /web/miniapp
COPY web/miniapp/package.json web/miniapp/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY web/miniapp/ ./
# Also checks the bundle size budget (scripts/bundle-size.mjs).
RUN npm run build

FROM --platform=$BUILDPLATFORM node:24-alpine AS admin
WORKDIR /web/admin
COPY web/admin/package.json web/admin/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY web/admin/ ./
# Platform bot username (without @) for the Telegram Login Widget; empty shows a configuration warning on sign-in.
ARG PLATFORM_BOT_USERNAME=""
ENV VITE_PLATFORM_BOT_USERNAME=$PLATFORM_BOT_USERNAME
RUN npm run build

FROM caddy:2.11.9-alpine
COPY --from=miniapp /web/miniapp/dist /srv/app
COPY --from=admin /web/admin/dist /srv/admin
COPY deploy/caddy/Caddyfile /etc/caddy/Caddyfile
