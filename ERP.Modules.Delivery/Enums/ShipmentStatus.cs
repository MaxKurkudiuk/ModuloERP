namespace ERP.Modules.Delivery.Enums;

/// <summary>
/// ТТН lifecycle inside the delivery service (Stage 28). Stored as string.
/// Created → InTransit → Delivered is the happy path; Exception and Cancelled
/// are failure/void states mirrored onto the order's DeliveryStatus.
/// </summary>
public enum ShipmentStatus
{
    Created,
    InTransit,
    Delivered,
    Exception,
    Cancelled,
}
