using ERP.Modules.Finance.Services;
using ERP.Modules.Finance.Validators;
using FluentValidation;

namespace ERP.API.Extensions;

/// <summary>
/// Registration for the Finance module (Stage 19).
/// Services, validators and the typed Nbu HttpClient are added here.
/// </summary>
public static class FinanceExtension
{
    public static void ConfigureFinance(this WebApplicationBuilder builder)
    {
        builder.Services.AddScoped<IInvoiceService, InvoiceService>();
        builder.Services.AddValidatorsFromAssemblyContaining<UpdateInvoiceStatusValidator>();
        builder.Services.AddValidatorsFromAssemblyContaining<CreateFinancialTransactionValidator>();
    }
}
