using ERP.Core.Services;
using ERP.Core.Validators;
using FluentValidation;

namespace ERP.API.Extensions;

public static class CatalogExtension
{
    public static void ConfigureCatalog(this WebApplicationBuilder builder)
    {
        builder.Services.AddScoped<ICatalogService, CatalogService>();
        builder.Services.AddValidatorsFromAssemblyContaining<CreateItemValidator>();
    }
}
