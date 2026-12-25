using ERP.Contracts.Sales;
using ERP.Modules.Sales.Services;
using ERP.Modules.Sales.Validators;
using FluentValidation;

namespace ERP.API.Extensions;

public static class SalesExtension
{
    public static void ConfigureSales(this WebApplicationBuilder builder)
    {
        builder.Services.AddScoped<ISalesService, SalesService>();

        // Stage 31 Крок 4: order reads behind a contract. Delivery injects
        // IOrderReader instead of ISalesService; the in-process implementation
        // becomes an HTTP client at Stage 32/34.
        builder.Services.AddScoped<IOrderReader, SalesOrderReader>();

        builder.Services.AddValidatorsFromAssemblyContaining<CreateOrderValidator>();
    }
}
