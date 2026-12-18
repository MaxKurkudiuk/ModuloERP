namespace ERP.Modules.Delivery.Options;

/// <summary>
/// Stage 28 delivery integration settings (appsettings section <c>Delivery</c>).
/// API keys stay out of the repository - they are set through User Secrets,
/// exactly like <c>JwtSettings:Secret</c>.
/// </summary>
public sealed class DeliveryOptions
{
    public const string SectionName = "Delivery";

    public ProviderApiOptions NovaPoshta { get; set; } = new();
    public ProviderApiOptions Ukrposhta { get; set; } = new();
}

/// <summary>
/// One carrier's endpoint, key and timeout. <see cref="BaseUrl"/> (the
/// <c>Delivery:&lt;Carrier&gt;:BaseUrl</c> configuration) is the source of truth;
/// the entity's <c>ApiUrl</c> row only serves as a fallback when it is empty
/// (integration tests point <see cref="BaseUrl"/> at their stub). The key works
/// the other way round: a non-empty <c>DeliveryProviders.ApiKey</c> row
/// overrides <see cref="ApiKey"/> per provider.
/// </summary>
public sealed class ProviderApiOptions
{
    public string BaseUrl { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public int TimeoutSeconds { get; set; } = 10;
}
