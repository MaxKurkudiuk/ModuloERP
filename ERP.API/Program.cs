using ERP.API.Extensions;
using ERP.API.Middleware;
using Prometheus;

var builder = WebApplication.CreateBuilder(args);

builder.ConfigureDbContext();
builder.ConfigureCore();
builder.ConfigureSwagger();

builder.Services.AddControllers();

builder.ConfigureIdentity();
builder.ConfigureInventory();
builder.ConfigureSales();
builder.ConfigureCatalog();
builder.ConfigureAnalytics();
builder.ConfigureFinance();
builder.ConfigurePurchasing();
builder.ConfigureCrm();
builder.ConfigureDelivery();
builder.ConfigureMediatR();
builder.ConfigureHealthChecks();

// Stage 30 (Крок 3–4): the integration bus plus the per-context EF outbox
// scaffolding and status service. MassTransit + RabbitMQ register only when
// Messaging:Mode != InProcess and RabbitMq:Enabled — the default keeps the
// MediatR-only flow (and the integration tests) untouched.
builder.ConfigureMessaging();

// CORS for the Angular dev server. Without this, browsers block all
// cross-origin API calls from http://localhost:4200 (different port = different origin).
builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy =>
        policy.WithOrigins("http://localhost:4200").AllowAnyHeader().AllowAnyMethod());
});

var app = builder.Build();

// Stage 29: HTTP metrics must wrap the exception mapper — the mapper changes
// response codes, and prometheus-net has to observe the final status.
app.UseHttpMetrics();

app.UseMiddleware<ExceptionHandlingMiddleware>();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

app.UseCors("Frontend");

app.UseAuthentication();
app.UseAuthorization();

// Stage 29: /health, /health/ready and /health/live (Admin/Manager only).
app.MapHealthChecksEndpoints();

// Stage 29: /metrics for Prometheus scraping — anonymous by decision (the
// scraper cannot authenticate and the metrics carry no secrets).
app.MapMetrics();

app.MapControllers();

app.Run();

// Visible entry point for WebApplicationFactory in ERP.IntegrationTests (Stage 12.2).
// Top-level statements generate an internal partial Program; this part makes it public.
public partial class Program { }
