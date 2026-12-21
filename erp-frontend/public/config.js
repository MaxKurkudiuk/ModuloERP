// Stage 29 (Крок 4): runtime API configuration.
// The container image rewrites this file at start from the ERP_API_URL
// environment variable (docker-entrypoint.d/10-erp-api-config.sh); the host
// dev workflow (ng serve / specs) uses the committed default below, which
// mirrors the ERP.API http launch profile. ApiService reads it through
// globalThis (window in the browser).
window.__ERP_API_URL__ = 'https://localhost:7001/api';
