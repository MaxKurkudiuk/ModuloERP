using ERP.Contracts.Common;
using ERP.Contracts.Core;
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
            // WarehouseId/Items are deliberately dropped: the stock compensation
            // travels through the in-transaction OrderCancelledEvent; this
            // contract is the post-commit closure fact.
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
