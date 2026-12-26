using ERP.Contracts.Common;
using ERP.Contracts.Core;
using ERP.Contracts.Delivery;
using ERP.Contracts.Inventory;
using ERP.Contracts.Purchasing;
using ERP.Contracts.Sales;
using ERP.Core.Events;
using MediatR;

// The contract and legacy namespaces each define same-named enums/DTOs; the
// aliases keep the mapping below unambiguous.
using ContractItemChangeType = ERP.Contracts.Core.ItemChangeType;
using ContractWarehouseChangeType = ERP.Contracts.Inventory.WarehouseChangeType;
using CoreItemChangeType = ERP.Core.Events.ItemChangeType;
using CoreWarehouseChangeType = ERP.Core.Events.WarehouseChangeType;
using CorePurchaseOrderReceivedItem = ERP.Core.Events.PurchaseOrderReceivedItem;

namespace ERP.Core.Messaging;

/// <inheritdoc cref="IIntegrationEventBridge"/>
/// <remarks>
/// The mapping is deliberately exhaustive per contract and mechanical: Крок 2
/// designed every contract to mirror its legacy payload. Event-specific moment
/// fields (ReceivedAt/CreatedAt/CancelledAt/ChangedAt) read from
/// <see cref="ERP.Contracts.Common.IntegrationEvent.OccurredAt"/> — the
/// documented single fact timestamp.
/// </remarks>
public sealed class IntegrationEventBridge : IIntegrationEventBridge
{
    public INotification? ToLegacyMessage(IntegrationEvent message) => message switch
    {
        ItemChangedIntegrationEvent m => new ItemChangedEvent
        {
            ItemId = m.ItemId,
            Code = m.Code,
            Name = m.Name,
            BasePrice = m.BasePrice,
            ChangeType = MapItemChangeType(m.ChangeType),
            OccurredAt = m.OccurredAt,
        },
        WarehouseChangedIntegrationEvent m => new WarehouseChangedEvent
        {
            WarehouseId = m.WarehouseId,
            Name = m.Name,
            Location = m.Location,
            ChangeType = MapWarehouseChangeType(m.ChangeType),
            OccurredAt = m.OccurredAt,
        },
        StockLevelChangedIntegrationEvent m => new StockLevelChangedEvent
        {
            WarehouseId = m.WarehouseId,
            ItemId = m.ItemId,
            // Stage 31 Крок 3: the absolute quantity travels with the event;
            // pre-Крок-3 rows deserialize to null and stay null here.
            Quantity = m.Quantity,
            OccurredAt = m.OccurredAt,
        },
        PurchaseOrderReceivedIntegrationEvent m => new PurchaseOrderReceivedEvent
        {
            PurchaseOrderId = m.PurchaseOrderId,
            Number = m.Number,
            WarehouseId = m.WarehouseId,
            ReceivedBy = m.ReceivedBy,
            ReceivedAt = m.OccurredAt,
            Items = m.Items
                .Select(i => new CorePurchaseOrderReceivedItem
                {
                    ItemId = i.ItemId,
                    Quantity = i.Quantity,
                    UnitCost = i.UnitCost,
                    Currency = i.Currency,
                })
                .ToList(),
        },
        OrderCommittedIntegrationEvent m => new OrderCommittedEvent
        {
            OrderId = m.OrderId,
            UserId = m.UserId,
            WarehouseId = m.WarehouseId,
            // The contract carries the legacy jsonb snapshot verbatim; Finance
            // still parses it when the typed customer name is absent.
            CustomerInfo = m.CustomerInfo,
            CustomerId = m.CustomerId,
            CustomerName = m.CustomerName,
            CustomerPhone = m.CustomerPhone,
            Subtotal = m.Subtotal,
            DiscountPercent = m.DiscountPercent,
            DiscountAmount = m.DiscountAmount,
            PointsRedeemed = m.PointsRedeemed,
            PointsDiscountAmount = m.PointsDiscountAmount,
            TotalAmount = m.TotalAmount,
            // Documented deviation (Крок 5 review): the contract has no legacy
            // CreatedAt — OccurredAt (the commit moment) lands milliseconds
            // after order creation, so Invoice.IssuedAt shifts sub-second.
            CreatedAt = m.OccurredAt,
            Items = m.Items
                .Select(i => new OrderInvoiceItem
                {
                    ItemId = i.ItemId,
                    Code = i.Code,
                    Name = i.Name,
                    Quantity = i.Quantity,
                    UnitPrice = i.UnitPrice,
                })
                .ToList(),
        },
        OrderCancelledIntegrationEvent m => new OrderCancelledCommittedEvent
        {
            OrderId = m.OrderId,
            WasPaid = m.WasPaid,
            TotalAmount = m.TotalAmount,
            CancelledAt = m.OccurredAt,
            // Stage 31 Крок 3: WarehouseId/Items were initially dropped (the
            // stock compensation travels through the in-transaction
            // OrderCancelledEvent); Крок 3 re-adds them so the Inventory
            // post-commit publisher and the Analytics projections can see the
            // return detail. Finance's closure path ignores the new fields.
            WarehouseId = m.WarehouseId,
            Items = m.Items
                .Select(i => new OrderStockItem
                {
                    ItemId = i.ItemId,
                    Quantity = i.Quantity,
                })
                .ToList(),
        },
        OrderStatusChangedIntegrationEvent m => new OrderStatusChangedCommittedEvent
        {
            OrderId = m.OrderId,
            CustomerId = m.CustomerId,
            OldStatus = m.OldStatus,
            NewStatus = m.NewStatus,
            TotalAmount = m.TotalAmount,
            PointsRedeemed = m.PointsRedeemed,
            ChangedAt = m.OccurredAt,
        },
        // Stage 31 Крок 3: the movements contract gains a legacy counterpart so
        // the InProcess/Dual MediatR halves can feed the movements projection
        // without a bus. CreatedAt/OccurredAt = the moment the
        // inventory.StockMovements row was created (the fact moment).
        StockMovementRecordedIntegrationEvent m => new StockMovementRecordedEvent
        {
            MovementId = m.MovementId,
            SourceWarehouseId = m.SourceWarehouseId,
            TargetWarehouseId = m.TargetWarehouseId,
            ItemId = m.ItemId,
            Type = m.Type,
            Quantity = m.Quantity,
            CreatedBy = m.CreatedBy,
            CreatedAt = m.OccurredAt,
            Reference = m.Reference,
            OccurredAt = m.OccurredAt,
        },
        // Stage 31 Крок 4: the delivery facts gain legacy counterparts so the
        // InProcess/Dual MediatR halves apply the order mirror and the Shipped
        // transition without a bus — same rationale as Крок 3's movements
        // mapping. DeliveryStatus travels as a string; the Sales handler parses
        // it and skips unknown values (ADR 0004 §4).
        ShipmentSyncedIntegrationEvent m => new ShipmentSyncedEvent
        {
            OrderId = m.OrderId,
            TrackingNumber = m.TrackingNumber,
            ProviderId = m.ProviderId,
            DeliveryCost = m.DeliveryCost,
            DeliveryStatus = m.DeliveryStatus,
            OccurredAt = m.OccurredAt,
        },
        ShipmentDeliveredIntegrationEvent m => new ShipmentDeliveredEvent
        {
            OrderId = m.OrderId,
            ShipmentId = m.ShipmentId,
            OccurredAt = m.OccurredAt,
        },
        // OrderSubmittedIntegrationEvent and every not-yet-migrated contract
        // (CustomerRegistered, PaymentStatusChanged, Invoice*, StockReserved…):
        // no in-process counterpart — bus-only facts. The dispatcher logs.
        _ => null,
    };

    private static CoreItemChangeType MapItemChangeType(ContractItemChangeType value) => value switch
    {
        ContractItemChangeType.Created => CoreItemChangeType.Created,
        ContractItemChangeType.Updated => CoreItemChangeType.Updated,
        _ => throw new InvalidOperationException(
            $"Невідома зміна товару в контракті: {value}."),
    };

    private static CoreWarehouseChangeType MapWarehouseChangeType(ContractWarehouseChangeType value) => value switch
    {
        ContractWarehouseChangeType.Created => CoreWarehouseChangeType.Created,
        ContractWarehouseChangeType.Updated => CoreWarehouseChangeType.Updated,
        ContractWarehouseChangeType.Deleted => CoreWarehouseChangeType.Deleted,
        _ => throw new InvalidOperationException(
            $"Невідома зміна складу в контракті: {value}."),
    };
}
