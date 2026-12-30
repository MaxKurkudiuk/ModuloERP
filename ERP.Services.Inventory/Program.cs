using System.Globalization;
using System.Text;
using ERP.Modules.Inventory;
using ERP.Modules.Inventory.Data;
using ERP.Services.Inventory.Catalog;
using ERP.Services.Inventory.Extensions;
using ERP.Services.Inventory.Middleware;
using ERP.Services.Inventory.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Npgsql;
using Prometheus;

var builder = WebApplication.CreateBuilder(args);

// Stage 32 Крок 2: fail-fast guards, same pattern as ERP.API/ERP.Gateway —
// secrets never live in appsettings.json.
var jwtSecret = builder.Configuration["JwtSettings:Secret"];
if (string.IsNullOrWhiteSpace(jwtSecret) || Encoding.UTF8.GetByteCount(jwtSecret) < 32)
{
    throw new InvalidOperationException(
        "JWT secret is not configured or is shorter than 32 bytes. " +
        "Set 'JwtSettings:Secret' via User Secrets.");
}

var dbPassword = builder.Configuration["DatabaseSettings:Password"];
if (string.IsNullOrEmpty(dbPassword))
{
    throw new InvalidOperationException(
        "Database password is not configured. Set 'DatabaseSettings:Password' via User Secrets.");
}

// The extracted service owns the Inventory connection only (erp_inventory);
// CoreDbContext and the other module contexts are deliberately not registered.
// NpgsqlConnectionStringBuilder(null) does NOT throw — it yields silent
// defaults — so the key is fail-fast checked like the secrets above.
var inventoryTemplate = builder.Configuration.GetConnectionString("Inventory");
if (string.IsNullOrWhiteSpace(inventoryTemplate))
{
    throw new InvalidOperationException(
        "'ConnectionStrings:Inventory' is not configured.");
}

var connectionString = new NpgsqlConnectionStringBuilder(inventoryTemplate)
{
    Password = dbPassword,
}.ConnectionString;

builder.Services.AddDbContext<InventoryDbContext>(options => options.UseNpgsql(connectionString));

// Shared module registration (same composition point as the monolith) plus
// the service-local read side, bus and catalog HTTP reader.
builder.Services.AddInventoryModule();
builder.Services.AddScoped<IStockReadService, StockReadService>();
builder.ConfigureInventoryMessaging();
builder.ConfigureInventoryCatalog();

builder.Services.AddControllers();

builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "ModularERP Inventory Service",
        Version = "v1",
    });
    options.IncludeXmlComments(
        Path.Combine(AppContext.BaseDirectory, "ERP.Services.Inventory.xml"),
        includeControllerXmlComments: true);
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Description = "Paste the JWT token. Swagger adds the 'Bearer ' prefix automatically.",
    });
    options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("Bearer", document)] = [],
    });
});

// JWT validation is defense in depth: the gateway already validated the token;
// the service re-validates it (same issuer/audience/secret as ERP.API). The
// default claim mapping keeps [Authorize(Roles = ...)] working with the
// ClaimTypes.Role claims ERP.API issues.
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
    });
builder.Services.AddAuthorization();

// /health/ready probes the database plus (when the bus runs) RabbitMQ; the
// broker check is registered by AddErpMessaging. Liveness has no dependency.
builder.Services.AddHealthChecks()
    .AddCheck("inventory", () => HealthCheckResult.Healthy("Inventory service працює"))
    .AddDbContextCheck<InventoryDbContext>(name: "db");

var app = builder.Build();

// Metrics wrap the exception mapper so prometheus-net observes final codes;
// correlation outermost so error paths log it; version header last.
app.UseHttpMetrics();
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseMiddleware<ServiceVersionHeaderMiddleware>();

app.UseRouting();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseAuthentication();
app.UseAuthorization();

// Internal service probes are anonymous (the gateway does not proxy /health);
// the ERP.API role-gated /health* endpoints are unaffected.
app.MapHealthChecks("/health", new HealthCheckOptions
{
    ResponseWriter = WriteReportAsJsonAsync,
});
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = registration =>
        registration.Name.Contains("db") || registration.Name.Contains("rabbitmq"),
    ResponseWriter = WriteReportAsJsonAsync,
});
app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false,
    ResponseWriter = WriteReportAsJsonAsync,
});
app.MapMetrics();
app.MapControllers();

app.Run();

static Task WriteReportAsJsonAsync(HttpContext context, HealthReport report)
{
    context.Response.ContentType = "application/json";
    return context.Response.WriteAsJsonAsync(new
    {
        status = report.Status.ToString(),
        totalDuration = report.TotalDuration.ToString("c", CultureInfo.InvariantCulture),
        entries = report.Entries.ToDictionary(
            entry => entry.Key,
            entry => new
            {
                status = entry.Value.Status.ToString(),
                description = entry.Value.Description,
                duration = entry.Value.Duration.ToString("c", CultureInfo.InvariantCulture),
            }),
    });
}

// Visible entry point for WebApplicationFactory-based tests.
public partial class Program { }