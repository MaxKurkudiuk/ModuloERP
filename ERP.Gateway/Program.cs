using System.Net;
using System.Text;
using System.Threading.RateLimiting;
using ERP.Gateway.Configuration;
using ERP.Gateway.HealthChecks;
using ERP.Gateway.Middleware;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;
using Prometheus;
using Yarp.ReverseProxy.Transforms;

var builder = WebApplication.CreateBuilder(args);

// Stage 32 Крок 1: same fail-fast guard as ERP.API — the secret is never in
// appsettings.json; it comes from user secrets (shared store) or env.
// HS256 requires at least a 32-byte key, so reject shorter values at startup.
var jwtSecret = builder.Configuration["JwtSettings:Secret"];
if (string.IsNullOrWhiteSpace(jwtSecret) || Encoding.UTF8.GetByteCount(jwtSecret) < 32)
{
    throw new InvalidOperationException(
        "JWT secret is not configured or is shorter than 32 bytes. " +
        "Set 'JwtSettings:Secret' via User Secrets.");
}

// A route referencing an unknown policy name would fail open in YARP; fail
// fast at startup instead.
GatewayConfigurationValidator.ValidateRoutePolicies(builder.Configuration);

// YARP: routes/clusters come from the ReverseProxy section; the config filter
// applies the Gateway:Routes:inventory:Enabled rollback switch on every
// (re)load, and the request transforms forward the sanitized correlation id
// and overwrite any client-supplied X-Forwarded-* headers.
builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"))
    .AddConfigFilter<InventoryRouteRollbackFilter>()
    .AddTransforms(context =>
    {
        context.AddRequestTransform(static transformContext =>
        {
            if (transformContext.HttpContext.Items.TryGetValue(CorrelationIdMiddleware.ItemKey, out var value)
                && value is string correlationId
                && correlationId.Length > 0)
            {
                transformContext.ProxyRequest.Headers.Remove(CorrelationIdMiddleware.HeaderName);
                transformContext.ProxyRequest.Headers.TryAddWithoutValidation(
                    CorrelationIdMiddleware.HeaderName,
                    correlationId);
            }

            // Never trust client-provided forwarding headers: replace them
            // with values from the actual gateway connection.
            var headers = transformContext.ProxyRequest.Headers;
            headers.Remove("X-Forwarded-For");
            headers.Remove("X-Forwarded-Proto");
            headers.Remove("X-Forwarded-Host");
            headers.Remove("X-Forwarded-Prefix");

            var request = transformContext.HttpContext.Request;
            var remoteIp = transformContext.HttpContext.Connection.RemoteIpAddress;
            if (remoteIp is not null)
            {
                headers.TryAddWithoutValidation("X-Forwarded-For", remoteIp.ToString());
            }

            headers.TryAddWithoutValidation("X-Forwarded-Proto", request.Scheme);
            headers.TryAddWithoutValidation("X-Forwarded-Host", request.Host.Value);
            return ValueTask.CompletedTask;
        });
    });

// JWT: the gateway is the first validation hop; downstream services validate
// the same token again (defense in depth). ERP.API issues standard claim
// types (ClaimTypes.Role / ClaimTypes.Name), so the gateway keeps the default
// inbound claim mapping — [Authorize(Roles = ...)] then matches those tokens.
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["JwtSettings:Issuer"],
            ValidAudience = builder.Configuration["JwtSettings:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret)),
        };
        options.Events = new JwtBearerEvents
        {
            OnChallenge = async context =>
            {
                context.HandleResponse();
                if (context.Response.HasStarted)
                {
                    return;
                }

                context.Response.Headers.WWWAuthenticate = "Bearer";
                await GatewayProblemWriter.WriteAsync(
                    context.Response,
                    StatusCodes.Status401Unauthorized,
                    "Потрібна автентифікація.",
                    "Надайте дійсний токен доступу.");
            },
            OnForbidden = async context =>
            {
                if (context.Response.HasStarted)
                {
                    return;
                }

                await GatewayProblemWriter.WriteAsync(
                    context.Response,
                    StatusCodes.Status403Forbidden,
                    "Доступ заборонено.",
                    "Недостатньо прав для виконання операції.");
            },
        };
    });

// Policies: anonymous auth endpoints use YARP's reserved "Anonymous" route
// value (validated at startup by GatewayConfigurationValidator); Inventory
// routes carry the same role gates as the controllers they front (parity test
// in ERP.ArchitectureTests); everything else under /api requires an
// authenticated caller (fine-grained role checks stay in the monolith until
// each service is extracted).
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(GatewayPolicies.Authenticated, policy => policy.RequireAuthenticatedUser());
    options.AddPolicy(GatewayPolicies.InventoryWarehouses, policy => policy
        .RequireAuthenticatedUser()
        .RequireRole(GatewayPolicies.WarehouseRoles.Split(',', StringSplitOptions.TrimEntries)));
    options.AddPolicy(GatewayPolicies.InventoryStocks, policy => policy
        .RequireAuthenticatedUser()
        .RequireRole(GatewayPolicies.StockRoles.Split(',', StringSplitOptions.TrimEntries)));
});

// Rate limiting: partitioned fixed windows (authenticated user subject, or
// remote IP for anonymous callers) so one client cannot exhaust the shared
// bucket for everyone. Values are read when the options are resolved (not at
// registration) so test hosts can override them.
builder.Services.AddRateLimiter(options =>
{
    var rateLimitOptions = builder.Configuration.GetSection("Gateway:RateLimiting");
    var apiWindowSeconds = rateLimitOptions.GetValue("Api:WindowSeconds", 1);
    var apiPermitLimit = rateLimitOptions.GetValue("Api:PermitLimit", 50);
    var ordersWindowSeconds = rateLimitOptions.GetValue("OrdersPost:WindowSeconds", 10);
    var ordersPermitLimit = rateLimitOptions.GetValue("OrdersPost:PermitLimit", 10);
    var authWindowSeconds = rateLimitOptions.GetValue("Auth:WindowSeconds", 60);
    var authPermitLimit = rateLimitOptions.GetValue("Auth:PermitLimit", 20);

    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    AddPartitionedPolicy(
        options,
        GatewayPolicies.RateLimitApi,
        apiWindowSeconds,
        apiPermitLimit);
    AddPartitionedPolicy(
        options,
        GatewayPolicies.RateLimitOrdersPost,
        ordersWindowSeconds,
        ordersPermitLimit);
    AddPartitionedPolicy(
        options,
        GatewayPolicies.RateLimitAuth,
        authWindowSeconds,
        authPermitLimit);

    options.OnRejected = async (context, _) =>
    {
        if (context.HttpContext.Response.HasStarted)
        {
            return;
        }

        await GatewayProblemWriter.WriteAsync(
            context.HttpContext.Response,
            StatusCodes.Status429TooManyRequests,
            "Забагато запитів.",
            "Перевищено ліміт запитів. Спробуйте пізніше.");
    };
});

// Stage 32 Крок 5: behind nginx (compose) the real client IP arrives in
// X-Forwarded-For. Trust is explicit — KnownProxies/KnownNetworks come from
// configuration (compose sets the Docker network range) — and the middleware
// is only wired when ForwardedHeaders:Enabled=true, so host dev (gateway hit
// directly) never processes client-supplied headers at all. ForwardLimit=1:
// nginx appends the actual peer, so only the entry nginx added is consumed —
// a spoofed client header cannot shift the anonymous rate-limit partition
// key. The YARP transform below then re-stamps X-Forwarded-* from the
// corrected connection for downstream services.
var forwardedHeadersSection = builder.Configuration.GetSection("ForwardedHeaders");
var forwardedHeadersEnabled = forwardedHeadersSection.GetValue("Enabled", false);
var knownProxies = forwardedHeadersSection.GetSection("KnownProxies").Get<string[]>() ?? [];
var knownNetworks = forwardedHeadersSection.GetSection("KnownNetworks").Get<string[]>() ?? [];

// Fail fast AT STARTUP (not on the first request) when trust is enabled
// without an explicit proxy allowlist.
if (forwardedHeadersEnabled && knownProxies.Length == 0 && knownNetworks.Length == 0)
{
    throw new InvalidOperationException(
        "ForwardedHeaders:Enabled is true but KnownProxies/KnownNetworks are empty — " +
        "refusing to trust forwarded headers without an explicit proxy allowlist.");
}

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardLimit = forwardedHeadersSection.GetValue("ForwardLimit", 1);
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;

    if (forwardedHeadersEnabled)
    {
        foreach (var proxy in knownProxies)
        {
            options.KnownProxies.Add(IPAddress.Parse(proxy));
        }

        foreach (var network in knownNetworks)
        {
            // KnownNetworks is obsolete in .NET 10 (ASPDEPR005) — KnownIPNetworks.
            options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
        }
    }
});

// Same CORS policy as ERP.API: the Angular dev server origin plus the echoed
// correlation header.
builder.Services.AddCors(options =>
{
    options.AddPolicy(GatewayPolicies.Cors, policy =>
        policy.WithOrigins("http://localhost:4200")
            .AllowAnyHeader()
            .AllowAnyMethod()
            .WithExposedHeaders(CorrelationIdMiddleware.HeaderName));
});

// Readiness probes the referenced cluster destinations over TCP; liveness
// needs no dependencies.
// Registered as a singleton: the check keeps the 5s result cache, refresh
// lock and log-dedup state; AddCheck<T> resolves it per probe scope, so
// without this registration every /health/ready call would build a fresh
// instance and bypass the cache.
builder.Services.AddSingleton<ClusterDestinationsHealthCheck>();
builder.Services.AddHealthChecks()
    .AddCheck("self", () => Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy("Gateway працює"))
    .AddCheck<ClusterDestinationsHealthCheck>("destinations");

var app = builder.Build();

// Forwarded headers first (only when explicitly enabled — compose behind
// nginx): everything below (metrics labels, correlation logging, the
// anonymous rate-limit partition, the YARP X-Forwarded-* transform) must see
// the corrected RemoteIpAddress. When disabled the middleware is never wired,
// so client-supplied forwarding headers are ignored end-to-end.
if (forwardedHeadersEnabled)
{
    app.UseForwardedHeaders();
}

// Metrics wrap everything so prometheus-net observes the final status codes
// (401/403/429/502 included); correlation is outermost so error paths log it.
app.UseHttpMetrics();
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<GatewayErrorHandlingMiddleware>();

app.UseRouting();

// Authentication runs before the rate limiter so an authenticated caller is
// partitioned by subject instead of sharing an anonymous IP bucket.
app.UseCors(GatewayPolicies.Cors);
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

// Gateway's own health/metrics are anonymous: orchestrators/scrapers cannot
// carry a role-gated token. The ERP.API /health* endpoints stay Admin/Manager.
app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false,
    ResponseWriter = HealthReportWriter.WriteAsync,
});
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = registration => registration.Name == "destinations",
    ResponseWriter = HealthReportWriter.WriteAsync,
});
app.MapMetrics();

// Swagger aggregation is deliberately out of scope: each service keeps its
// own Swagger; the gateway only proxies /api/* (and /api/v1/* aliases).
app.MapReverseProxy();

app.Run();

static void AddPartitionedPolicy(
    RateLimiterOptions options,
    string policyName,
    int windowSeconds,
    int permitLimit)
{
    options.AddPolicy(policyName, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            $"{policyName}:{ResolveClientPartitionKey(httpContext)}",
            _ => new FixedWindowRateLimiterOptions
            {
                Window = TimeSpan.FromSeconds(windowSeconds),
                PermitLimit = permitLimit,
                QueueLimit = 0,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            }));
}

static string ResolveClientPartitionKey(HttpContext context)
{
    if (context.User.Identity?.IsAuthenticated == true)
    {
        // Default inbound claim mapping turns "sub" into ClaimTypes.NameIdentifier.
        var subject = context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
            ?? context.User.FindFirst("sub")?.Value
            ?? context.User.Identity.Name
            ?? "unknown";
        return "user:" + subject;
    }

    var ip = context.Connection.RemoteIpAddress;
    return "ip:" + (ip?.ToString() ?? "unknown");
}

// Visible entry point for WebApplicationFactory in ERP.Gateway.Tests.
public partial class Program { }
