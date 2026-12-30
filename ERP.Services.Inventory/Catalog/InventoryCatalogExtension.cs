using ERP.Contracts.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Polly;

namespace ERP.Services.Inventory.Catalog;

/// <summary>
/// Stage 32 Крок 2: HTTP implementation of <see cref="ICatalogReader"/> for the
/// extracted Inventory service. The catalog lives in the monolith/Core, so the
/// service reads item codes/names over HTTP (<c>Catalog:BaseUrl</c>) with a
/// short timeout, bounded retry and a circuit breaker. The caller's bearer
/// token is forwarded (the Items endpoint is authenticated); when no context
/// or the call fails, the reader degrades to an empty result and the callers
/// fall back to their "—" display values (same contract as the in-process
/// CoreCatalogReader for unknown items).
/// </summary>
public static class InventoryCatalogExtension
{
    public static void ConfigureInventoryCatalog(this WebApplicationBuilder builder)
    {
        var baseUrl = builder.Configuration["Catalog:BaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            throw new InvalidOperationException(
                "Catalog:BaseUrl is not configured. Set it to the monolith/Core API address.");
        }

        builder.Services.AddHttpContextAccessor();
        builder.Services
            .AddHttpClient<ICatalogReader, HttpCatalogReader>(client =>
            {
                client.BaseAddress = new Uri(baseUrl);
                // The resilience pipeline owns the per-attempt timeout.
                client.Timeout = Timeout.InfiniteTimeSpan;
            })
            .AddResilienceHandler("catalog", pipeline =>
            {
                pipeline.AddTimeout(new HttpTimeoutStrategyOptions
                {
                    Timeout = TimeSpan.FromSeconds(2),
                });
                pipeline.AddRetry(new HttpRetryStrategyOptions
                {
                    MaxRetryAttempts = 2,
                    Delay = TimeSpan.FromMilliseconds(200),
                });
                pipeline.AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
                {
                    SamplingDuration = TimeSpan.FromSeconds(10),
                    FailureRatio = 0.5,
                    MinimumThroughput = 5,
                    BreakDuration = TimeSpan.FromSeconds(30),
                });
            });
    }
}