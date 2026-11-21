using ERP.Modules.CRM;
using ERP.Modules.CRM.Options;
using FluentValidation;

namespace ERP.API.Extensions;

/// <summary>
/// Registration for the CRM module (Stage 21).
/// Step 1 wires configuration and validation; customer, loyalty and discount
/// services plus the ICustomerDirectory implementation arrive in later steps.
/// </summary>
public static class CrmExtension
{
    public static void ConfigureCrm(this WebApplicationBuilder builder)
    {
        builder.Services.Configure<CrmOptions>(
            builder.Configuration.GetSection(CrmOptions.SectionName));

        builder.Services.AddValidatorsFromAssemblyContaining<AssemblyMarker>();
    }
}
