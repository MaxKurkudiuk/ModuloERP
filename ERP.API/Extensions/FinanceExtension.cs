using ERP.Modules.Finance.Services;
using ERP.Modules.Finance.Validators;
using FluentValidation;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;

namespace ERP.API.Extensions;

/// <summary>
/// Registration for the Finance module (Stage 19).
/// Services, validators and the typed Nbu HttpClient are added here.
/// Stage 28 step 3 adds the fiscalization options and the keyed ПРРО HttpClients.
/// </summary>
public static class FinanceExtension
{
    public static void ConfigureFinance(this WebApplicationBuilder builder)
    {
        builder.Services.AddScoped<IInvoiceService, InvoiceService>();
        builder.Services.AddScoped<IPdfInvoiceService, PdfInvoiceService>();
        builder.Services.AddScoped<ICurrencyRateService, CurrencyRateService>();
        builder.Services.AddScoped<INbuRateService, NbuRateService>();
        builder.Services.AddScoped<IFiscalService, FiscalService>();
        // Stage 30 (Крок 5): invoice creation shared by the legacy MediatR
        // handler and the integration consumer.
        builder.Services.AddScoped<IInvoiceCreationService, InvoiceCreationService>();
        // Stage 31 Крок 2 (ADR 0003): committed-order projection shared by the
        // same two paths — the /sync repair source and the fiscal data source.
        builder.Services.AddScoped<ICommittedOrderProjectionService, CommittedOrderProjectionService>();

        // Typed HttpClient for NBU API; base address overridable via appsettings/User Secrets
        // so tests can point to a stub handler.
        builder.Services.AddHttpClient<INbuRateService, NbuRateService>((sp, client) =>
        {
            var options = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<NbuRateOptions>>();
            client.BaseAddress = new Uri(options.Value.BaseUrl.TrimEnd('/'));
            client.Timeout = TimeSpan.FromSeconds(10);
        });

        // Stage 28: fiscalization options (Fiscal section, bound properly -
        // unlike the never-bound NbuRateOptions) and the ПРРО typed HttpClients.
        // Keyed typed clients are not a built-in factory API, so each concrete
        // client is registered normally (base address and timeout come from
        // configuration, so tests can point them at a stub server) and
        // forwarded to IFiscalProviderService under its provider key.
        builder.Services.Configure<FiscalOptions>(
            builder.Configuration.GetSection(FiscalOptions.SectionName));

        builder.Services.AddHttpClient<CheckboxFiscalService>((sp, client) =>
            ConfigureFiscalCarrier(client, sp.GetRequiredService<IOptions<FiscalOptions>>().Value.Checkbox));
        builder.Services.AddKeyedTransient<IFiscalProviderService>(
            FiscalOptions.CheckboxKey,
            (sp, _) => sp.GetRequiredService<CheckboxFiscalService>());

        builder.Services.AddHttpClient<VchasnoCasaFiscalService>((sp, client) =>
            ConfigureFiscalCarrier(client, sp.GetRequiredService<IOptions<FiscalOptions>>().Value.VchasnoCasa));
        builder.Services.AddKeyedTransient<IFiscalProviderService>(
            FiscalOptions.VchasnoCasaKey,
            (sp, _) => sp.GetRequiredService<VchasnoCasaFiscalService>());

        builder.Services.AddValidatorsFromAssemblyContaining<UpdateInvoiceStatusValidator>();
        builder.Services.AddValidatorsFromAssemblyContaining<CreateFinancialTransactionValidator>();
        builder.Services.AddValidatorsFromAssemblyContaining<RefreshRatesValidator>();
    }

    private static void ConfigureFiscalCarrier(HttpClient client, FiscalProviderApiOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.BaseUrl))
        {
            var url = options.BaseUrl.EndsWith('/') ? options.BaseUrl : options.BaseUrl + "/";
            client.BaseAddress = new Uri(url);
        }

        client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds > 0 ? options.TimeoutSeconds : 10);
    }
}
