using ERP.Contracts.Core;
using ERP.Contracts.Inventory;
using ERP.Contracts.Sales;
using ERP.Modules.Analytics.Entities;

namespace ERP.Modules.Analytics.Projections;

/// <summary>
/// Maps integration-contract payloads onto the normalized projection records
/// (Stage 31 Крок 3). Shared by the bus consumers and the journal replay
/// (rebuild/reconcile/safety-net sweep), so every path projects identical
/// data. A <c>null</c> result means the payload cannot drive a projection —
/// a pre-Крок-3 journal row without a quantity, or an unknown status/type
/// string (ADR 0004 §4: the caller logs and skips, never a silent default).
/// </summary>
public static class ContractProjectionMapper
{
    // Journal Type values are the contract CLR full names (EventPublisher
    // journals typeof(T).FullName); the replay filters by them.

    public static IReadOnlyCollection<string> ItemTypes { get; } =
        [typeof(ItemChangedIntegrationEvent).FullName!];

    public static IReadOnlyCollection<string> WarehouseTypes { get; } =
        [typeof(WarehouseChangedIntegrationEvent).FullName!];

    public static IReadOnlyCollection<string> StockLevelTypes { get; } =
        [typeof(StockLevelChangedIntegrationEvent).FullName!];

    public static IReadOnlyCollection<string> StockMovementTypes { get; } =
        [typeof(StockMovementRecordedIntegrationEvent).FullName!];

    public static readonly string OrderCommittedTypeName =
        typeof(OrderCommittedIntegrationEvent).FullName!;
    public static readonly string OrderStatusChangedTypeName =
        typeof(OrderStatusChangedIntegrationEvent).FullName!;
    public static readonly string OrderCancelledTypeName =
        typeof(OrderCancelledIntegrationEvent).FullName!;

    /// <summary>
    /// Order facts travel as three contract types. This combined collection is
    /// used by the reconcile latest-fact scan (order-independent dictionary
    /// merge); the rebuild deliberately does NOT replay all three in one pass —
    /// the journal's (OccurredAt, Guid) order does not guarantee commit-before-
    /// transition for same-millisecond ties, so the rebuild splits commits and
    /// transitions into two disjoint passes.
    /// </summary>
    public static IReadOnlyCollection<string> OrderTypes { get; } =
    [
        OrderCommittedTypeName,
        OrderStatusChangedTypeName,
        OrderCancelledTypeName,
    ];

    public static ItemProjectionData ToItemData(ItemChangedIntegrationEvent m) => new(
        m.ItemId, m.Code, m.Name, m.BasePrice);

    public static WarehouseProjectionData ToWarehouseData(WarehouseChangedIntegrationEvent m) => new(
        m.WarehouseId, m.Name, m.Location, m.ChangeType == WarehouseChangeType.Deleted);

    /// <summary>null when the payload carries no quantity (pre-Крок-3 row).</summary>
    public static StockLevelProjectionData? ToStockLevelData(StockLevelChangedIntegrationEvent m)
        => m.Quantity is not int quantity
            ? null
            : new StockLevelProjectionData(m.WarehouseId, m.ItemId, quantity);

    /// <summary>
    /// A committed order is always created Pending (Sales state machine), so
    /// the fact carries no status; CreatedAt is the commit moment (the
    /// contract has no separate CreatedAt — the bridge maps the same value
    /// onto the legacy event).
    /// </summary>
    public static OrderProjectionData ToOrderData(OrderCommittedIntegrationEvent m) => new(
        m.OrderId, m.UserId, m.CustomerId, m.CustomerName, m.CustomerPhone,
        OrderStatus.Pending, m.WarehouseId, m.TotalAmount, m.Items.Count, m.OccurredAt);

    /// <summary>null when NewStatus is not a known status (ADR 0004 §4 skip).</summary>
    public static OrderStatusProjectionData? ToOrderStatusData(OrderStatusChangedIntegrationEvent m)
        => TryParseOrderStatus(m.NewStatus, out var status)
            ? new OrderStatusProjectionData(m.OrderId, status)
            : null;

    public static OrderStatusProjectionData ToOrderCancelledData(OrderCancelledIntegrationEvent m)
        => new(m.OrderId, OrderStatus.Cancelled);

    /// <summary>null when Type is not a known movement type (ADR 0004 §4 skip).</summary>
    public static MovementProjectionData? ToMovementData(StockMovementRecordedIntegrationEvent m)
        => TryParseMovementType(m.Type, out var type)
            ? new MovementProjectionData(
                m.MovementId, type, m.Quantity, m.CreatedBy, m.OccurredAt,
                m.ItemId, m.SourceWarehouseId, m.TargetWarehouseId, m.Reference)
            : null;

    // The strings are produced by Enum.ToString() on the source enums (same
    // member names as the Analytics mirrors), so parsing is member-name
    // exact-match: numeric strings ("1") and unknown names are rejected, not
    // coerced (ADR 0004 §4 — the caller logs and skips).
    public static bool TryParseOrderStatus(string value, out OrderStatus status)
    {
        if (!Enum.TryParse(value, out status))
        {
            return false;
        }

        // Enum.TryParse also accepts numeric strings; require the member name.
        return Enum.GetName(status) == value;
    }

    public static bool TryParseMovementType(string value, out StockMovementType type)
    {
        if (!Enum.TryParse(value, out type))
        {
            return false;
        }

        return Enum.GetName(type) == value;
    }
}
