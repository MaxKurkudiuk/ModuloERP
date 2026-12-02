using ERP.API.BackgroundServices;
using ERP.Modules.Analytics.Options;
using ERP.Modules.Analytics.Projections;
using ERP.Modules.Analytics.Services;

namespace ERP.API.Extensions;

public static class AnalyticsExtension
{
    public static void ConfigureAnalytics(this WebApplicationBuilder builder)
    {
        // Stage 22: the read side. Queries and commands (Steps 5-6) are MediatR
        // handlers over AnalyticsDbContext and need no registration here - the
        // assembly is scanned in ConfigureMediatR. The queue is a singleton; the
        // projector is scoped, and the movement drain is serialized by a
        // singleton gate so the queue worker and the safety-net sweep cannot
        // race on the same checkpoint. Rebuilds get their own singleton gate.
        builder.Services.Configure<AnalyticsOptions>(
            builder.Configuration.GetSection(AnalyticsOptions.SectionName));

        builder.Services.AddSingleton<MovementProjectionGate>();
        builder.Services.AddSingleton<ReadModelRebuildGate>();
        builder.Services.AddScoped<IReadModelProjector, ReadModelProjector>();

        builder.Services.AddScoped<ReadModelStatusService>();
        builder.Services.AddScoped<IReadModelRebuildService, ReadModelRebuildService>();
        builder.Services.AddScoped<IReadModelReconciliationService, ReadModelReconciliationService>();

        builder.Services.AddSingleton<IReadModelQueue, ReadModelQueue>();

        builder.Services.AddHostedService<ReadModelProjectionWorker>();

        // Safety-net sweep of the stock-movement journal (Step 4); disabled in
        // tests via Analytics:MovementPollSeconds=0.
        builder.Services.AddHostedService<StockMovementProjectionWorker>();

        // One-shot startup backfill (Step 6); disabled unless
        // Analytics:AutoBackfill=true and a projection is uninitialized.
        builder.Services.AddHostedService<AnalyticsBackfillHostedService>();
    }
}
