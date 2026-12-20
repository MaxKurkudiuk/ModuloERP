using ERP.Modules.Delivery.Enums;

namespace ERP.Modules.Delivery.DTOs;

// GET /api/delivery/providers. The carrier key itself never leaves the server:
// the UI only needs to know whether a provider is ready to be called.
public class DeliveryProviderDto
{
    public int Id { get; set; }
    public DeliveryProviderCode Code { get; set; }
    public string Name { get; set; } = string.Empty;
    public string ApiUrl { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public bool HasApiKey { get; set; }
}
