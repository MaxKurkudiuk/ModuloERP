using ERP.API.BackgroundServices;
using ERP.Modules.Analytics.Options;
using ERP.Modules.Analytics.Projections;
using ERP.Modules.Analytics.Services;

namespace ERP.API.Extensions;

public static class AnalyticsExtension
{
    public static void ConfigureAnalytics(this WebApplicationBuilder builder)
    {
        // Stage 22: read-side skeleton + Step 4 projection pipeline. The queue
        // is a singleton; the projector is scoped, and the movement drain is
        // serialized by a singleton gate so the queue worker and the safety-net
        // sweep cannot race on the same checkpoint. Until the read queries
        // switch to the read models (Step 5) the existing read-join service
        // stays.
        builder.Services.Configure<AnalyticsOptions>(
            builder.Configuration.GetSection(AnalyticsOptions.SectionName));

        builder.Services.AddScoped<IAnalyticsService, AnalyticsService>();

        builder.Services.AddSingleton<MovementProjectionGate>();
        builder.Services.AddScoped<IReadModelProjector, ReadModelProjector>();

        builder.Services.AddSingleton<IReadModelQueue, ReadModelQueue>();

        builder.Services.AddHostedService<ReadModelProjectionWorker>();

        // Safety-net sweep of the stock-movement journal (Step 4); disabled in
        // tests via Analytics:MovementPollSeconds=0.
        builder.Services.AddHostedService<StockMovementProjectionWorker>();
    }
}
