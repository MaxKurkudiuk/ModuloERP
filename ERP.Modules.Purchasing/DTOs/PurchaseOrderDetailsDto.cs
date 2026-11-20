using ERP.Modules.Purchasing.Enums;

namespace ERP.Modules.Purchasing.DTOs;

// Full order card (GET /api/purchasing/orders/{id}) with snapshotted lines.
public class PurchaseOrderDetailsDto
{
    public int Id { get; set; }
    public string Number { get; set; } = string.Empty;
    public int SupplierId { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    public int WarehouseId { get; set; }
    public PurchaseOrderStatus Status { get; set; }
    public PurchaseOrderSource Source { get; set; }
    public string Currency { get; set; } = "UAH";
    public decimal Subtotal { get; set; }
    public decimal TotalAmount { get; set; }
    public DateOnly? ExpectedDeliveryDate { get; set; }
    public string Notes { get; set; } = string.Empty;
    public string CreatedBy { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime? OrderedAt { get; set; }
    public DateTime? ReceivedAt { get; set; }
    public DateTime? CancelledAt { get; set; }
    public IReadOnlyList<PurchaseOrderItemDto> Items { get; set; } = Array.Empty<PurchaseOrderItemDto>();
}
