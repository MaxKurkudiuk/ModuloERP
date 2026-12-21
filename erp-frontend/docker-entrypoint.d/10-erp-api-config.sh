#!/bin/sh
# Stage 29 (Крок 4): rewrite the runtime API config from the environment.
# The nginx image executes /docker-entrypoint.d/*.sh before starting.
# Without ERP_API_URL the committed dev default (public/config.js) stays.
set -e

if [ -n "${ERP_API_URL}" ]; then
    # Normalize: strip a trailing slash so the SPA's `${base}/${endpoint}`
    # joins never produce a double slash (nginx would route that to a 404).
    ERP_API_URL="${ERP_API_URL%/}"
    printf "window.__ERP_API_URL__ = '%s';\n" "${ERP_API_URL}" > /usr/share/nginx/html/config.js
    echo "erp-frontend: config.js API base URL set to ${ERP_API_URL}"
fi
