using ERP.API.BackgroundServices;
using ERP.Modules.Analytics.Options;
using ERP.Modules.Analytics.Projections;
using ERP.Modules.Analytics.Services;

namespace ERP.API.Extensions;

public static class AnalyticsExtension
{
    public static void ConfigureAnalytics(this WebApplicationBuilder builder)
    {
        // Stage 22, Step 1: the read-side skeleton. The in-process projection
        // queue is a singleton (Step 4); the projector is scoped, the hosted
        // worker consumes the queue in Background mode. Until the read queries
        // switch to the read models (Step 5) the existing read-join service
        // stays.
        builder.Services.Configure<AnalyticsOptions>(
            builder.Configuration.GetSection(AnalyticsOptions.SectionName));

        builder.Services.AddScoped<IAnalyticsService, AnalyticsService>();

        builder.Services.AddScoped<IReadModelProjector, ReadModelProjector>();

        builder.Services.AddSingleton<IReadModelQueue, ReadModelQueue>();

        builder.Services.AddHostedService<ReadModelProjectionWorker>();

        // Safety-net sweep of the stock-movement journal (Step 4); disabled in
        // tests via Analytics:MovementPollSeconds=0.
        builder.Services.AddHostedService<StockMovementProjectionWorker>();
    }
}
