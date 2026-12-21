namespace ERP.Modules.Delivery.Services;

/// <summary>
/// Advances shipments when Sales commits order status changes (Stage 30 Крок 5).
/// Shared by the legacy MediatR handler and the integration consumer, so both
/// event paths keep one implementation.
/// <para>
/// Only a transition to <c>Shipped</c> moves a <c>Created</c> shipment to
/// <c>InTransit</c> (the goods left the warehouse — no carrier call and no
/// tracking row, that table stays pure carrier data). InTransit/Delivered/
/// Exception/Cancelled already reflect the road state and are never touched,
/// so the automatic Delivered → Shipped path cannot loop or regress. An order
/// without a shipment (self-delivery, ТТН not created yet) is a no-op.
/// </para>
/// <para>
/// DB failures propagate: the legacy path retries through the Stage 23 outbox,
/// the consumer path through MassTransit.
/// </para>
/// </summary>
public interface IShipmentStatusService
{
    /// <summary>
    /// <paramref name="newStatusName"/> is the raw status string carried by the
    /// event (parsed here; unparseable values are skipped without logging —
    /// parity with the legacy handler, which did not log them either).
    /// </summary>
    Task ApplyOrderStatusChangedAsync(
        int orderId,
        string newStatusName,
        CancellationToken cancellationToken = default);
}
