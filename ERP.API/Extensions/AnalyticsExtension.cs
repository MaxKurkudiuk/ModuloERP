using ERP.Modules.Analytics.Services;

namespace ERP.API.Extensions;

public static class AnalyticsExtension
{
    public static void ConfigureAnalytics(this WebApplicationBuilder builder)
    {
        builder.Services.AddScoped<IAnalyticsService, AnalyticsService>();
    }
}
