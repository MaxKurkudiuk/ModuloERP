namespace ERP.Modules.Delivery.DTOs;

// POST /api/delivery/shipments. RecipientName is optional and falls back to
// the order's customer snapshot; the rest of the recipient block is required
// because the carrier rejects an incomplete ТТН.
public class CreateShipmentDto
{
    public int OrderId { get; set; }
    public int ProviderId { get; set; }

    public string SenderCity { get; set; } = string.Empty;
    public string RecipientCity { get; set; } = string.Empty;
    public string RecipientAddress { get; set; } = string.Empty;
    public string? RecipientName { get; set; }
    public string RecipientPhone { get; set; } = string.Empty;

    public decimal WeightKg { get; set; }
    public decimal Cost { get; set; }
    public string? Comment { get; set; }
}
