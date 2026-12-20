namespace ERP.API.Extensions;

public static class MediatRExtension
{
    public static void ConfigureMediatR(this WebApplicationBuilder builder)
    {
        // MediatR (Stage 10): scan every module assembly for INotificationHandler<> implementations,
        // so Sales can publish events and Inventory can handle them without direct references.
        builder.Services.AddMediatR(cfg =>
        {
            cfg.RegisterServicesFromAssemblies(
                typeof(Program).Assembly,
                typeof(ERP.Core.AssemblyMarker).Assembly,
                typeof(ERP.Modules.Inventory.AssemblyMarker).Assembly,
                typeof(ERP.Modules.Sales.AssemblyMarker).Assembly,
                typeof(ERP.Modules.Finance.AssemblyMarker).Assembly,
                typeof(ERP.Modules.Purchasing.AssemblyMarker).Assembly,
                typeof(ERP.Modules.CRM.AssemblyMarker).Assembly,
                typeof(ERP.Modules.Delivery.AssemblyMarker).Assembly,
                typeof(ERP.Modules.Analytics.AssemblyMarker).Assembly);

            // Stage 12.1: automatic audit trail. The open behavior covers future
            // Send-based commands; the custom publisher covers Publish-based events
            // (pipeline behaviors never run for notifications).
            cfg.AddOpenBehavior(typeof(ERP.Core.Behaviors.LoggingBehavior<,>));
            cfg.NotificationPublisherType = typeof(ERP.Core.Behaviors.AuditNotificationPublisher);
        });
    }
}
