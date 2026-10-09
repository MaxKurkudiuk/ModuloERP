using ERP.Modules.Sales.Services;

namespace ERP.API.Extensions;

public static class SalesExtension
{
    public static void ConfigureSales(this WebApplicationBuilder builder)
    {
        builder.Services.AddScoped<ISalesService, SalesService>();
    }
}
