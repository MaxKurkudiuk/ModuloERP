using ERP.Modules.Finance.Enums;

namespace ERP.Modules.Finance.Services;

/// <summary>
/// Stage 28 fiscalization settings (appsettings section <c>Fiscal</c>). API keys
/// stay out of the repository - they are set through User Secrets, exactly like
/// <c>JwtSettings:Secret</c>. Unlike the never-bound <see cref="NbuRateOptions"/>,
/// this section IS bound in FinanceExtension.
/// </summary>
public sealed class FiscalOptions
{
    public const string SectionName = "Fiscal";

    /// <summary>Keyed-DI service keys of the two provider clients.</summary>
    public const string CheckboxKey = "Checkbox";
    public const string VchasnoCasaKey = "VchasnoCasa";

    /// <summary>Provider used for newly issued receipts.</summary>
    public FiscalProvider ActiveProvider { get; set; } = FiscalProvider.Checkbox;

    public FiscalProviderApiOptions Checkbox { get; set; } = new();
    public FiscalProviderApiOptions VchasnoCasa { get; set; } = new();
}

/// <summary>
/// One provider's endpoint, key and timeout. <see cref="BaseUrl"/> is the
/// source of truth; tests point it at their stub server. A non-empty
/// <see cref="ApiKey"/> is required for calls - the service answers with a
/// Ukrainian <c>FiscalApiException</c> otherwise.
/// </summary>
public sealed class FiscalProviderApiOptions
{
    public string BaseUrl { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public int TimeoutSeconds { get; set; } = 10;
}
