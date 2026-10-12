namespace ERP.API.Extensions;

public static class MediatRExtansion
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
                typeof(ERP.Modules.Sales.AssemblyMarker).Assembly);
        });
    }
}
