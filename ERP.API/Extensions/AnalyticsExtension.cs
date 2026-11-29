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
        // workers are registered once those types exist. Until then the
        // existing read-join service stays.
        builder.Services.Configure<AnalyticsOptions>(
            builder.Configuration.GetSection(AnalyticsOptions.SectionName));

        builder.Services.AddScoped<IAnalyticsService, AnalyticsService>();

        builder.Services.AddScoped<IReadModelProjector, ReadModelProjector>();

        builder.Services.AddSingleton<IReadModelQueue, ReadModelQueue>();
    }
}
