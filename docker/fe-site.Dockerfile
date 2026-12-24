# One image for the whole UI (shell + all remotes under /mf/*), api mode: no hardcoded design/sample data in any module.
# Build from the repo root:
#   docker build -f docker/fe-site.Dockerfile -t fe-site .
# The site's /config.json (mounted at run time) sets dataMode, authMode and the same-origin apiBaseUrl.
FROM node:22-alpine AS build
WORKDIR /src
ENV NODE_OPTIONS=--max-old-space-size=3072 npm_config_update_notifier=false
COPY package*.json ./
RUN nice -n 19 npm ci --no-audit --no-fund
COPY . .
# empties the hardcoded sample data in the build layer only (the repo stays as is) and builds dist/site
RUN nice -n 19 npm run build:site:api

FROM nginx:alpine
COPY --from=build /src/dist/site /usr/share/nginx/html
COPY docker/site-nginx.conf /etc/nginx/conf.d/default.conf
