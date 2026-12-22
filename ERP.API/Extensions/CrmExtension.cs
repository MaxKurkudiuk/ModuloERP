using ERP.API.BackgroundServices;
using ERP.Core.Contracts;
using ERP.Modules.CRM;
using ERP.Modules.CRM.Options;
using ERP.Modules.CRM.Services;
using FluentValidation;

namespace ERP.API.Extensions;

/// <summary>
/// Registration for the CRM module (Stage 21).
/// Step 1 wired configuration and validation, Step 2 adds the customer base,
/// Step 3 the <see cref="ICustomerDirectory"/> implementation Sales prices orders
/// against; Step 4 adds discount resolution and the loyalty ledger; Step 5 adds
/// the order projection, metrics/RFM and reconciliation.
/// </summary>
public static class CrmExtension
{
    public static void ConfigureCrm(this WebApplicationBuilder builder)
    {
        builder.Services.Configure<CrmOptions>(
            builder.Configuration.GetSection(CrmOptions.SectionName));

        builder.Services.AddScoped<ICustomerService, CustomerService>();
        builder.Services.AddScoped<ICustomerDirectory, CustomerDirectory>();
        builder.Services.AddScoped<IDiscountService, DiscountService>();
        builder.Services.AddScoped<ILoyaltyService, LoyaltyService>();
        builder.Services.AddScoped<IDiscountRuleService, DiscountRuleService>();
        builder.Services.AddScoped<ICustomerOrderProjection, CustomerOrderProjection>();
        builder.Services.AddScoped<ICustomerMetricsService, CustomerMetricsService>();
        builder.Services.AddScoped<ICustomerReconciliationService, CustomerReconciliationService>();
        // Stage 30 (Крок 5): order-event projection shared by the legacy MediatR
        // handlers and the integration consumers.
        builder.Services.AddScoped<IOrderEventService, OrderEventService>();

        // Registered unconditionally; no-ops unless Crm:SegmentRefreshEnabled is true.
        builder.Services.AddHostedService<CrmMetricsBackgroundService>();

        builder.Services.AddValidatorsFromAssemblyContaining<AssemblyMarker>();
    }
}
