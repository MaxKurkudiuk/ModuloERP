using ERP.Modules.Delivery.Enums;

namespace ERP.Modules.Delivery.Entities;

/// <summary>
/// Delivery service registry entry (Stage 28). ApiUrl/ApiKey arrive with the
/// integration layer (step 2); the scaffold keeps the registry fields the
/// migration and the future admin list need.
/// </summary>
public class DeliveryProvider
{
    public int Id { get; set; }
    public DeliveryProviderCode Code { get; set; }
    public string Name { get; set; } = string.Empty; // ≤200
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
