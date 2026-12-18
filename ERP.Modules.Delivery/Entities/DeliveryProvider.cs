using ERP.Modules.Delivery.Enums;

namespace ERP.Modules.Delivery.Entities;

/// <summary>
/// Delivery service registry entry (Stage 28). The "Delivery" configuration
/// section is the source of truth for the endpoint; <see cref="ApiUrl"/> is a
/// per-provider fallback used only when the configured BaseUrl is empty.
/// <see cref="ApiKey"/> works the other way round and overrides the configured
/// key when set. Empty ApiKey means "use the configured key".
/// </summary>
public class DeliveryProvider
{
    public int Id { get; set; }
    public DeliveryProviderCode Code { get; set; }
    public string Name { get; set; } = string.Empty; // ≤200

    // Carrier endpoint, e.g. https://api.novaposhta.ua/v2.0/json/ (≤300).
    public string ApiUrl { get; set; } = string.Empty;

    // Optional per-provider key override; empty means "use the configured key".
    public string? ApiKey { get; set; } // ≤200

    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
