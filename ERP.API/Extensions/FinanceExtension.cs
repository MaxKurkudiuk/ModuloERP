using ERP.Modules.Finance.Services;
using ERP.Modules.Finance.Validators;
using FluentValidation;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;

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
        builder.Services.AddScoped<IPdfInvoiceService, PdfInvoiceService>();
        builder.Services.AddScoped<ICurrencyRateService, CurrencyRateService>();
        builder.Services.AddScoped<INbuRateService, NbuRateService>();

        // Typed HttpClient for NBU API; base address overridable via appsettings/User Secrets
        // so tests can point to a stub handler.
        builder.Services.AddHttpClient<INbuRateService, NbuRateService>((sp, client) =>
        {
            var options = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<NbuRateOptions>>();
            client.BaseAddress = new Uri(options.Value.BaseUrl.TrimEnd('/'));
            client.Timeout = TimeSpan.FromSeconds(10);
        });

        builder.Services.AddValidatorsFromAssemblyContaining<UpdateInvoiceStatusValidator>();
        builder.Services.AddValidatorsFromAssemblyContaining<CreateFinancialTransactionValidator>();
        builder.Services.AddValidatorsFromAssemblyContaining<RefreshRatesValidator>();
    }
}
