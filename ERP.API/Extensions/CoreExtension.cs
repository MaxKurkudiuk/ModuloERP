using ERP.Core.Services;

namespace ERP.API.Extensions;

public static class CoreExtension
{
    public static void ConfigureCore(this WebApplicationBuilder builder)
    {
        // Stage 23: write-side outbox. The processor that publishes these rows
        // arrives in Step 2.
        builder.Services.AddScoped<IOutbox, Outbox>();
    }
}
