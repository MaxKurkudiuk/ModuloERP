using ERP.Modules.Analytics.Options;
using ERP.Modules.Analytics.Services;

namespace ERP.API.Extensions;

public static class AnalyticsExtension
{
    public static void ConfigureAnalytics(this WebApplicationBuilder builder)
    {
        // Stage 22, Step 1: the read-side skeleton. The projection queue,
        // projector and hosted workers are registered in Steps 4 and 6, once
        // those types exist; until then the existing read-join service stays.
        builder.Services.Configure<AnalyticsOptions>(
            builder.Configuration.GetSection(AnalyticsOptions.SectionName));

        builder.Services.AddScoped<IAnalyticsService, AnalyticsService>();
    }
}
