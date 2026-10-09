using ERP.Modules.Sales.Services;
using ERP.Modules.Sales.Validators;
using FluentValidation;

namespace ERP.API.Extensions;

public static class SalesExtension
{
    public static void ConfigureSales(this WebApplicationBuilder builder)
    {
        builder.Services.AddScoped<ISalesService, SalesService>();
        builder.Services.AddValidatorsFromAssemblyContaining<CreateOrderValidator>();
    }
}
