using ERP.Core.Options;
using ERP.Core.Services;

namespace ERP.API.Extensions;

public static class CoreExtension
{
    public static void ConfigureCore(this WebApplicationBuilder builder)
    {
        // Stage 23: write-side outbox plus the polling publisher.
        builder.Services.Configure<OutboxOptions>(
            builder.Configuration.GetSection(OutboxOptions.SectionName));

        builder.Services.AddScoped<IOutbox, Outbox>();

        // Stage 23, Step 5: Admin listing/retry/cleanup over the same rows.
        builder.Services.AddScoped<IOutboxAdminService, OutboxAdminService>();

        // Stage 25: Admin user management (list/activate/block/unblock/role).
        builder.Services.AddScoped<IUserAdminService, UserAdminService>();

        // Register the concrete processor once and expose the same instance as
        // the hosted service, so tests and the Admin process-now endpoint can
        // call RunOnceAsync() directly.
        builder.Services.AddSingleton<OutboxProcessor>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<OutboxProcessor>());
    }
}
