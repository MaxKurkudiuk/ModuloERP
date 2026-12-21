# Stage 29 (Крок 4): frontend container image — Angular build → nginx.
# nginx serves the SPA (history fallback) and reverse-proxies /api to the
# erp_api service: same-origin, so CORS is never involved. The runtime API
# base URL is injected into config.js at container start from ERP_API_URL
# (docker-entrypoint.d/10-erp-api-config.sh); without it the committed dev
# default from public/config.js stays.
FROM node:22-alpine AS build
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci
COPY . .
RUN npx ng build

FROM nginx:1.30-alpine
COPY --from=build /app/dist/erp-frontend/browser /usr/share/nginx/html
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY docker-entrypoint.d/ /docker-entrypoint.d/
RUN chmod +x /docker-entrypoint.d/*.sh
EXPOSE 80
