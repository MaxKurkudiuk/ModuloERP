using System.Globalization;
using ERP.Core.Data;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ERP.API.Extensions;

/// <summary>
/// Health checks (Stage 29, step 1): API liveness plus database reachability.
/// All eight module DbContexts share one connection string, so a single
/// CoreDbContext connectivity check covers the shared PostgreSQL server.
/// Stage 29 decision: every endpoint is restricted to Admin/Manager — the
/// plan's default; anonymous probes get 401.
/// </summary>
public static class HealthChecksExtension
{
    public static void ConfigureHealthChecks(this WebApplicationBuilder builder)
    {
        builder.Services.AddHealthChecks()
            .AddCheck("api", () => HealthCheckResult.Healthy("API працює"))
            .AddDbContextCheck<CoreDbContext>(name: "db");
    }

    public static void MapHealthChecksEndpoints(this WebApplication app)
    {
        // Overall status: the API self-check plus the database check.
        app.MapHealthChecks("/health", new HealthCheckOptions
        {
            ResponseWriter = WriteReportAsJsonAsync,
        })
            .RequireAuthorization(policy => policy.RequireRole("Admin", "Manager"));

        // Readiness: the database check decides whether the API can accept
        // requests; Stage 30 (Крок 3) adds the broker check, which is only
        // registered when the bus is enabled (Messaging:Mode != InProcess),
        // so InProcess deployments keep the database-only verdict.
        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = registration =>
                registration.Name.Contains("db") || registration.Name.Contains("rabbitmq"),
            ResponseWriter = WriteReportAsJsonAsync,
        })
            .RequireAuthorization(policy => policy.RequireRole("Admin", "Manager"));

        // Liveness: the process answers, no dependency checks.
        app.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = _ => false,
            ResponseWriter = WriteReportAsJsonAsync,
        })
            .RequireAuthorization(policy => policy.RequireRole("Admin", "Manager"));
    }

    /// <summary>
    /// The framework default answers plain text ("Healthy"); the API speaks
    /// JSON everywhere else, and the per-check entries are what make a
    /// failed report diagnosable.
    /// </summary>
    private static Task WriteReportAsJsonAsync(HttpContext context, HealthReport report)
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
}
