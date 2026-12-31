# ADR 0005: YARP API gateway as the single entry point (Stage 32)

**Status:** Accepted — 2026-12-31, Stage 32 Крок 1 (implemented 32.1.1–32.1.6;
traffic cutover Крок 5, 2026-12-31).
**Related:** `Docs/ADR/0002-database-per-service.md`,
`Docs/ADR/0006-inventory-extraction.md`,
`Docs/Architecture/Api-Route-Ownership.md`,
`Docs/Architecture/Context-Map.md`,
`Docs/Stages/Stage 32_Api-Gateway-Inventory-Extraction-Plan.md`,
`Docs/Stages/Stage 29-38_Microservices-Migration-Roadmap.md`.

## Context

The system is a modular monolith (ADR 0002 roadmap): one `ERP.API` host, one
Angular SPA. Stage 32 begins the strangler migration — the first extracted
service (`ERP.Services.Inventory`, ADR 0006) must become reachable without
changing the frontend: `ApiService` keeps its base URL (`window.__ERP_API_URL__`,
dev fallback `https://localhost:7001/api`), the nginx proxy keeps its
same-origin `/api/` rewrite, and the containerized stack keeps its published
ports. Something must therefore accept the traffic the monolith used to accept
and split it between the monolith and the extracted service — with auth,
rate limiting, CORS, correlation and health at the edge, and **zero business
logic** at that edge.

## Decision

### Project and boundary

`ERP.Gateway` is a standalone `net10.0` web project (YARP 2.3.0, JwtBearer,
prometheus-net.AspNetCore) with **no `ProjectReference`, no DbContext, no
business logic** — enforced by `ERP.ArchitectureTests/GatewayBoundaryTests`
(metadata-only: forbidden business/data references, csproj check, and an
Inventory role-parity rule against the fronted controllers). Why YARP: it is
the .NET-native reverse proxy (config-driven routes/clusters, request
transforms, config filters), keeps the gateway a thin pass-through, and
supports live config reload — which the rollback flag needs.

### Route table (explicit `Order`, specific routes before catch-alls)

| Order | Route | Match | Cluster | Policy / rate limit |
|---|---|---|---|---|
| −1 | `orders-write` (+ `-v1`) | `POST /api[/v1]/orders/{**}` | monolith | `GatewayAuthenticated` / `orders-write` |
| 0 | `inventory-warehouses-v1`, `inventory-stocks-v1` | `/api/v1/warehouses\|stocks/{**}` → `PathPattern` transform to bare `/api/warehouses\|stocks/{**}` | inventory | `GatewayInventoryWarehouses` (`Admin,Manager`) / `GatewayInventoryStocks` (`Admin,Manager,WarehouseWorker`) / `api` |
| 0/1 | `auth` (+ `-v1`) | `/api[/v1]/auth/{**}` | monolith | YARP reserved `Anonymous` / `auth` |
| 1 | `inventory-warehouses`, `inventory-stocks` | `/api/warehouses\|stocks/{**}` | inventory | same role gates / `api` |
| 2 | `monolith-v1` | `/api/v1/{**}` | monolith | `GatewayAuthenticated` / `api` |
| 3 | `monolith` | `/api/{**}` | monolith | `GatewayAuthenticated` / `api` |

Every route carries the `Frontend` CORS policy. The v1 inventory routes
rewrite onto the bare paths because the extracted service exposes
`[Route("api/[controller]")]` controllers only (the gateway owns the `/api/v1`
alias for the inventory cluster; the monolith keeps its own
`ApiVersioningMiddleware` for rollback). Clusters: `inventory` →
`http://localhost:5101/` (host dev) / `http://erp_inventory:8080/` (compose);
`monolith` → `http://localhost:5100/` / `http://erp_api:8080/`.
`GatewayConfigurationValidator` fails startup on a route referencing an
unknown policy name (YARP would otherwise fail open).

### JWT at the edge, re-validation downstream

The gateway validates the JWT with the **same secret/issuer/audience** as
`ERP.API` (shared `UserSecretsId`; fail-fast on a secret shorter than 32
bytes). It keeps the **default inbound claim mapping** — `ERP.API` issues
standard claim types (`ClaimTypes.Role`/`ClaimTypes.Name`), so
`[Authorize(Roles = ...)]` matches without `MapInboundClaims=false`/custom
claim types. Downstream services re-validate the same token (defense in
depth): the gateway is the first hop, not the only one. 401/403 are answered
at the gateway with Ukrainian `application/problem+json` (`WWW-Authenticate:
Bearer` on 401).

### Rate limiting

Partitioned fixed windows (values in `Gateway:RateLimiting`): `api` 50 req/1 s,
`orders-write` 10 req/10 s, `auth` 20 req/60 s. The partition key is
`ClaimTypes.NameIdentifier` of the authenticated caller (fallback: `sub`, then
`Identity.Name`) or the remote IP for anonymous callers — one client cannot
exhaust the shared bucket. `UseAuthentication` runs before `UseRateLimiter`
so authenticated callers get their own partition. 429 answers with a
Ukrainian ProblemDetails.

### CORS, correlation, forwarded headers

CORS policy `Frontend`: origin `http://localhost:4200` (dev server),
`AllowAnyHeader/AllowAnyMethod`, `X-Correlation-Id` exposed.
`CorrelationIdMiddleware` accepts a client/gateway-supplied `X-Correlation-Id`
(allowlist `^[A-Za-z0-9._-]{1,128}$`; anything else — or absence — gets a
fresh GUID), echoes it on the response, pushes it into the logging scope, and
the YARP request transform forwards the sanitized id downstream while
**overwriting** client-supplied `X-Forwarded-For/Proto/Host` with values from
the actual gateway connection (`X-Forwarded-Prefix` removed).

Forwarded-header trust is explicit (Крок 5): the middleware is wired only when
`ForwardedHeaders:Enabled=true` (host dev keeps it `false` — client headers
are ignored end-to-end), with a required `KnownProxies`/`KnownNetworks`
allowlist (compose: Docker network `172.16.0.0/12`) and `ForwardLimit=1` —
only the entry nginx's appended hop is consumed, so a spoofed client header
cannot shift the anonymous rate-limit partition. Startup fails fast when
trust is enabled without an allowlist. **Known limitation (carry-over):** on
the directly published `127.0.0.1:5010` path (no nginx) Docker port-publishing
SNATs the peer into the trusted range, so the anonymous rate-limit partition
there is best-effort; the protected path is nginx (`:4300`). TLS termination
and HTTPS redirect/HSTS at the gateway are deferred to Stage 35.

### Error contract and health

A dead downstream answers **502 with Ukrainian `ProblemDetails`**
(`GatewayErrorHandlingMiddleware`/`GatewayProblemWriter`) — never a raw YARP
stack. Health/metrics are anonymous: `/health/live` (process), `/health/ready`
(TCP probe of the cluster destinations, 5 s result cache, no internal
host:port in the public response), `/metrics` (Prometheus job `erp_gateway`).
The `ERP.API` `/health*` endpoints stay Admin/Manager-protected and are not
proxied.

### Rollback flag

`Gateway:Routes:inventory:Enabled` (default `true`) via
`InventoryRouteRollbackFilter` (`IProxyConfigFilter`): when `false`, every
inventory-cluster route is re-pointed at the `monolith` cluster — which still
hosts the Inventory controllers and reads the same `erp_inventory` database
(Крок 3), so the rollback needs no rebuild and no data move. Host dev
live-reloads `appsettings.json`; the compose env `GATEWAY_INVENTORY_ENABLED`
is not reloadable and applies on container recreate. The flag does not touch
JWT/CORS/rate-limit policies.

### Ports

Host dev: gateway `https://localhost:7001` + `http://localhost:5001`;
monolith `http://localhost:5100`; Inventory service `http://localhost:5101`
(ADR 0006). Compose (Крок 5 cutover): `erp_gateway` published on
`127.0.0.1:5010` (the port `erp_api` used before the cutover — the public
entry), `erp_api` internal-only, `erp_frontend` nginx (`:4300`) proxies
`/api/` to the gateway.

## Consequences

- The frontend is untouched: same URLs, same nginx/config.js mechanics; the
  gateway simply takes the monolith's old ports.
- The monolith moves behind the gateway (internal port in compose; `:5100`
  host dev). Direct `:5100`/`:5010`-bypass debugging remains possible but is
  not the supported path.
- Rollback is one config flag, not a redeploy; the data stays correct because
  both hosts share `erp_inventory` (ADR 0006).
- The gateway is deliberately **not** a BFF: no Swagger aggregation, no
  response caching/aggregation, no business rules — each service keeps its
  own Swagger and error mapping.
- Rate-limit partitioning on the direct published path is best-effort
  (SNAT limitation above); real-IP partitioning behind nginx works via the
  forwarded-header allowlist.
- Every future extracted service (Stage 33/34) joins the same route table:
  a new cluster + routes before the catch-all, roles mirrored from its
  controllers, and the parity rule in `GatewayBoundaryTests` extended.

## Implementation notes (Stage 32 Крок 1 + Крок 5, 2026-12-30/31)

1. **Claim mapping deviation from the plan.** The Крок 1 plan sketched
   `MapInboundClaims=false` + `RoleClaimType`/`NameClaimType`; the
   implementation keeps the **default** mapping instead, because `ERP.API`
   already emits `ClaimTypes.Role`/`ClaimTypes.Name` — short claim types
   would have required changing the token service. Test tokens were aligned.
2. **Order values.** The plan's table used Orders 0–3; the shipped config
   adds `orders-write` at Order −1 (before the inventory/auth routes) and
   splits auth into Order 0 (v1) / 1 (bare) so the specific routes always
   outrank the `/api/{**catch-all}` routes.
3. **Verification.** `ERP.Gateway.Tests` (in-process WebApplicationFactory +
   fake downstreams, no Docker) 50/50 at Крок 5 — routing (both prefixes,
   rewrite, rollback static + live reload, correlation generate/forward/echo,
   forwarded-header sanitization, 502 Ukrainian ProblemDetails), auth (401/
   403, CORS, invalid tokens, rate-limit partitioning), health (cached
   destination probe), configuration (policy validation, forwarded-header
   fail-fast). `ERP.ArchitectureTests` 101/101 including the gateway
   boundary rules.