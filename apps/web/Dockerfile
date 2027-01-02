# FleetSync web app production image. Build from the repository root (the npm workspace and its lockfile live there):
#   docker build -f apps/web/Dockerfile -t fleetsync-web:latest .
# Run it next to the API (compose.yaml, profile `app`); nginx serves the built app and forwards /api to the API.

# ---- build: Node + dev dependencies, thrown away after `vite build` ----
FROM node:24-alpine AS build
WORKDIR /src

# Manifests first, so the dependency layer is reused until a package.json or the lockfile changes.
# The root lockfile covers every workspace, so the mobile manifest is copied too (only its package.json, not its code)
# for `npm ci` to accept the lockfile; `--workspace=apps/web` then installs only what the web app needs.
COPY package.json package-lock.json ./
COPY apps/web/package.json apps/web/
COPY apps/mobile/package.json apps/mobile/

# The cache mount keeps downloaded packages between builds on this machine without putting them in a layer.
RUN --mount=type=cache,id=npm,target=/root/.npm \
    npm ci --workspace=apps/web --include-workspace-root=false --no-audit --no-fund

COPY apps/web apps/web

# Vite bakes VITE_* values into the bundle at build time. "/api" keeps the browser on one origin (nginx proxies it),
# so the HttpOnly refresh cookie (path /api/auth) works as in development. Override with --build-arg if needed.
ARG VITE_API_BASE_URL=/api
ENV VITE_API_BASE_URL=$VITE_API_BASE_URL

# Same as `npm run build:web`: type-check, then bundle into apps/web/dist.
RUN npm run build --workspace=apps/web

# ---- runtime: nginx only, no Node or source ----
# The unprivileged image runs nginx as a non-root user and listens on 8080 (port 80 needs root).
FROM nginxinc/nginx-unprivileged:1.29-alpine AS runtime

# Files under /etc/nginx/templates are run through envsubst at start-up, so API_UPSTREAM can be changed per
# environment without rebuilding. The default is the compose service name of the API and its container port.
ENV API_UPSTREAM=http://api:8080
COPY apps/web/nginx.conf.template /etc/nginx/templates/default.conf.template

# Static files only; nginx reads them, it never writes them.
COPY --from=build /src/apps/web/dist /usr/share/nginx/html

EXPOSE 8080
