using ERP.Modules.CRM;
using ERP.Modules.CRM.Options;
using ERP.Modules.CRM.Services;
using FluentValidation;

namespace ERP.API.Extensions;

/// <summary>
/// Registration for the CRM module (Stage 21).
/// Step 1 wired configuration and validation, Step 2 adds the customer base;
/// loyalty, discount and directory services arrive in later steps.
/// </summary>
public static class CrmExtension
{
    public static void ConfigureCrm(this WebApplicationBuilder builder)
    {
        builder.Services.Configure<CrmOptions>(
            builder.Configuration.GetSection(CrmOptions.SectionName));

        builder.Services.AddScoped<ICustomerService, CustomerService>();

        builder.Services.AddValidatorsFromAssemblyContaining<AssemblyMarker>();
    }
}
