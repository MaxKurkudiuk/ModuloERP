using System.Globalization;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ERP.Gateway.HealthChecks;

/// <summary>
/// Same JSON report shape as the ERP.API health endpoints (Stage 29):
/// <c>status</c>/<c>totalDuration</c>/<c>entries</c> — so existing probes and
/// dashboards parse both processes identically.
/// </summary>
public static class HealthReportWriter
{
    public static Task WriteAsync(HttpContext context, HealthReport report)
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
