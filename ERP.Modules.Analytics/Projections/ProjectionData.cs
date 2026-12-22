using ERP.Modules.Analytics.Entities;

namespace ERP.Modules.Analytics.Projections;

// Normalized projection inputs (Stage 31 Крок 3). Every live path (legacy
// MediatR handler, integration consumer) and the journal replay map their
// event shape onto these records, so the projector depends on nothing but
// Analytics types and the event payloads — never on a foreign DbContext or
// another module's types. Denormalized names (item/warehouse snapshots) are
// resolved by the projector from the Analytics read models themselves.

/// <summary>
/// Item fact for <c>ItemReadModels</c>. Item deletion does not exist in the
/// catalog yet, so there is no deleted variant.
/// </summary>
public sealed record ItemProjectionData(
    int ItemId,
    string Code,
    string Name,
    decimal BasePrice);

/// <summary>
/// Warehouse fact for <c>WarehouseReadModels</c>. <see cref="Deleted"/>
/// (WarehouseChangeType.Deleted) removes the read row and its stock-level
/// rows; movements are append-only audit records and stay untouched.
/// </summary>
public sealed record WarehouseProjectionData(
    int WarehouseId,
    string Name,
    string Location,
    bool Deleted);

/// <summary>
/// Stock-level fact for <c>StockLevelReadModels</c>: the absolute
/// post-change quantity. A null quantity on the source event (pre-Крок-3
/// journal rows) means "unknown" — callers skip the projection instead of
/// inventing a value, so this record never carries null.
/// </summary>
public sealed record StockLevelProjectionData(
    int WarehouseId,
    int ItemId,
    int Quantity);

/// <summary>
/// Order fact for <c>OrderReadModels</c> (OrderCommitted). <see cref="CreatedAt"/>
/// is the order creation moment carried by the event (the contract has no
/// separate CreatedAt — OccurredAt lands milliseconds after creation, the same
/// documented deviation the bridge applies to Invoice.IssuedAt). Legacy
/// orders without a warehouse arrive with <see cref="NoWarehouseId"/>.
/// </summary>
public sealed record OrderProjectionData(
    int OrderId,
    int UserId,
    int? CustomerId,
    string CustomerName,
    string CustomerPhone,
    OrderStatus Status,
    int WarehouseId,
    decimal TotalAmount,
    int ItemsCount,
    DateTime CreatedAt);

/// <summary>
/// Order-status fact for <c>OrderReadModels</c> (OrderStatusChanged /
/// OrderCancelled): a status-only update — the row must already exist
/// (OrderCommitted projects it); a missing row is a no-op the projection
/// ignores. The status travels as a string on the events and is parsed here.
/// </summary>
public sealed record OrderStatusProjectionData(
    int OrderId,
    OrderStatus Status);

/// <summary>
/// Movement fact for <c>StockMovementReadModels</c> (StockMovementRecorded).
/// Item/warehouse names are resolved by the projector from its own read
/// models; historical rows are never rewritten by a later rename.
/// </summary>
public sealed record MovementProjectionData(
    int MovementId,
    StockMovementType Type,
    int Quantity,
    string CreatedBy,
    DateTime CreatedAt,
    int ItemId,
    int SourceWarehouseId,
    int? TargetWarehouseId,
    string? Reference);
