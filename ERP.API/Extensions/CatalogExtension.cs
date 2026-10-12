using ERP.Core.Services;

namespace ERP.API.Extensions;

public static class CatalogExtension
{
    public static void ConfigureCatalog(this WebApplicationBuilder builder)
    {
        builder.Services.AddScoped<ICatalogService, CatalogService>();
    }
}
