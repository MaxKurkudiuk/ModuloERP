using ERP.Contracts.Core;
using ERP.Contracts.Inventory;
using ERP.Contracts.Purchasing;
using ERP.Contracts.Sales;
using ERP.Core.Events;
using ERP.Core.Messaging;

// The contract and legacy namespaces each define same-named enums; the
// aliases keep the assertions unambiguous (same convention as the bridge).
using ContractItemChangeType = ERP.Contracts.Core.ItemChangeType;
using ContractWarehouseChangeType = ERP.Contracts.Inventory.WarehouseChangeType;
using ContractPurchaseOrderReceivedItem = ERP.Contracts.Purchasing.PurchaseOrderReceivedItem;
using CoreItemChangeType = ERP.Core.Events.ItemChangeType;
using CoreWarehouseChangeType = ERP.Core.Events.WarehouseChangeType;

namespace ERP.IntegrationTests;

/// <summary>
/// Stage 30 Крок 6: the bridge is the only place contract payloads meet the
/// legacy handlers, so its mapping is pinned field-by-field here — Крок 2
/// designed every contract to mirror its legacy payload 1:1, and the
/// documented deviations are asserted too (OrderCommitted.CreatedAt lands on
/// OccurredAt; OrderSubmitted is a bus-only fact). Stage 31 Крок 3 updates:
/// StockLevelChanged carries the absolute Quantity, OrderCancelled maps
/// WarehouseId/Items onto the legacy closure event (the deviation is gone),
/// and the movements contract gains a legacy counterpart. Pure unit test: no
/// fixture, no container.
/// </summary>
public class IntegrationEventBridgeTests
{
    private static readonly DateTime FactMoment =
        new(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc);

    private readonly IntegrationEventBridge _bridge = new();

    [Fact]
    public void ItemChanged_MapsEveryField_AndBothEnums()
    {
        foreach (var (contractType, coreType) in new[]
        {
            (ContractItemChangeType.Created, CoreItemChangeType.Created),
            (ContractItemChangeType.Updated, CoreItemChangeType.Updated),
        })
        {
            var mapped = Assert.IsType<ItemChangedEvent>(
                _bridge.ToLegacyMessage(new ItemChangedIntegrationEvent
                {
                    ItemId = 11,
                    Code = "SKU-1",
                    Name = "Товар",
                    BasePrice = 99.5m,
                    ChangeType = contractType,
                    OccurredAt = FactMoment,
                }));

            Assert.Equal(11, mapped.ItemId);
            Assert.Equal("SKU-1", mapped.Code);
            Assert.Equal("Товар", mapped.Name);
            Assert.Equal(99.5m, mapped.BasePrice);
            Assert.Equal(coreType, mapped.ChangeType);
            Assert.Equal(FactMoment, mapped.OccurredAt);
        }
    }

    [Fact]
    public void WarehouseChanged_MapsEveryField_AndAllThreeEnums()
    {
        foreach (var (contractType, coreType) in new[]
        {
            (ContractWarehouseChangeType.Created, CoreWarehouseChangeType.Created),
            (ContractWarehouseChangeType.Updated, CoreWarehouseChangeType.Updated),
            (ContractWarehouseChangeType.Deleted, CoreWarehouseChangeType.Deleted),
        })
        {
            var mapped = Assert.IsType<WarehouseChangedEvent>(
                _bridge.ToLegacyMessage(new WarehouseChangedIntegrationEvent
                {
                    WarehouseId = 3,
                    Name = "Склад",
                    Location = "Київ",
                    ChangeType = contractType,
                    OccurredAt = FactMoment,
                }));

            Assert.Equal(3, mapped.WarehouseId);
            Assert.Equal("Склад", mapped.Name);
            Assert.Equal("Київ", mapped.Location);
            Assert.Equal(coreType, mapped.ChangeType);
            Assert.Equal(FactMoment, mapped.OccurredAt);
        }
    }

    [Fact]
    public void StockLevelChanged_MapsEveryField()
    {
        var mapped = Assert.IsType<StockLevelChangedEvent>(
            _bridge.ToLegacyMessage(new StockLevelChangedIntegrationEvent
            {
                WarehouseId = 3,
                ItemId = 7,
                // Stage 31 Крок 3: the absolute post-change quantity travels
                // with the event.
                Quantity = 42,
                OccurredAt = FactMoment,
            }));

        Assert.Equal(3, mapped.WarehouseId);
        Assert.Equal(7, mapped.ItemId);
        Assert.Equal(42, mapped.Quantity);
        Assert.Equal(FactMoment, mapped.OccurredAt);
    }

    [Fact]
    public void StockLevelChanged_LegacyRowWithoutQuantity_StaysNull()
    {
        // A pre-Крок-3 journal row deserializes to a null quantity: the
        // bridge must keep it null (the Analytics projection skips it), never
        // invent a value.
        var mapped = Assert.IsType<StockLevelChangedEvent>(
            _bridge.ToLegacyMessage(new StockLevelChangedIntegrationEvent
            {
                WarehouseId = 3,
                ItemId = 7,
                OccurredAt = FactMoment,
            }));

        Assert.Null(mapped.Quantity);
    }

    [Fact]
    public void PurchaseOrderReceived_MapsItems_AndReceiptMomentLandsOnOccurredAt()
    {
        var mapped = Assert.IsType<PurchaseOrderReceivedEvent>(
            _bridge.ToLegacyMessage(new PurchaseOrderReceivedIntegrationEvent
            {
                PurchaseOrderId = 5,
                Number = "PO-5",
                WarehouseId = 2,
                ReceivedBy = "Замовлення #5",
                OccurredAt = FactMoment,
                Items =
                [
                    new ContractPurchaseOrderReceivedItem { ItemId = 7, Quantity = 3, UnitCost = 10m, Currency = "UAH" },
                ],
            }));

        Assert.Equal(5, mapped.PurchaseOrderId);
        Assert.Equal("PO-5", mapped.Number);
        Assert.Equal(2, mapped.WarehouseId);
        Assert.Equal("Замовлення #5", mapped.ReceivedBy);
        Assert.Equal(FactMoment, mapped.ReceivedAt);

        var item = Assert.Single(mapped.Items);
        Assert.Equal(7, item.ItemId);
        Assert.Equal(3, item.Quantity);
        Assert.Equal(10m, item.UnitCost);
        Assert.Equal("UAH", item.Currency);
    }

    [Fact]
    public void OrderCommitted_MapsSnapshot_VerbatimCustomerInfo_AndCreatedAtFallsOnOccurredAt()
    {
        const string snapshot = """{"name":"Іван","phone":"+380000000000"}""";
        var mapped = Assert.IsType<OrderCommittedEvent>(
            _bridge.ToLegacyMessage(new OrderCommittedIntegrationEvent
            {
                OrderId = 9,
                UserId = 4,
                WarehouseId = 2,
                CustomerInfo = snapshot,
                CustomerId = 8,
                CustomerName = "Іван",
                CustomerPhone = "+380000000000",
                Subtotal = 1000m,
                DiscountPercent = 10m,
                DiscountAmount = 100m,
                PointsRedeemed = 50,
                PointsDiscountAmount = 50m,
                TotalAmount = 850m,
                OccurredAt = FactMoment,
                Items =
                [
                    new OrderLineSnapshot { ItemId = 7, Code = "SKU-7", Name = "Товар", Quantity = 2, UnitPrice = 500m },
                ],
            }));

        Assert.Equal(9, mapped.OrderId);
        Assert.Equal(4, mapped.UserId);
        Assert.Equal(2, mapped.WarehouseId);
        // Finance still parses the jsonb snapshot when the typed names are
        // absent — the contract carries it verbatim (decision D1 note).
        Assert.Equal(snapshot, mapped.CustomerInfo);
        Assert.Equal(8, mapped.CustomerId);
        Assert.Equal("Іван", mapped.CustomerName);
        Assert.Equal("+380000000000", mapped.CustomerPhone);
        Assert.Equal(1000m, mapped.Subtotal);
        Assert.Equal(10m, mapped.DiscountPercent);
        Assert.Equal(100m, mapped.DiscountAmount);
        Assert.Equal(50, mapped.PointsRedeemed);
        Assert.Equal(50m, mapped.PointsDiscountAmount);
        Assert.Equal(850m, mapped.TotalAmount);
        // Documented deviation (Крок 5 review): the contract has no legacy
        // CreatedAt; the commit moment shifts Invoice.IssuedAt sub-second.
        Assert.Equal(FactMoment, mapped.CreatedAt);

        var line = Assert.Single(mapped.Items);
        Assert.Equal(7, line.ItemId);
        Assert.Equal("SKU-7", line.Code);
        Assert.Equal("Товар", line.Name);
        Assert.Equal(2, line.Quantity);
        Assert.Equal(500m, line.UnitPrice);
    }

    [Fact]
    public void OrderCancelled_MapsClosureFact_AndCarriesStockPayload()
    {
        var mapped = Assert.IsType<OrderCancelledCommittedEvent>(
            _bridge.ToLegacyMessage(new OrderCancelledIntegrationEvent
            {
                OrderId = 9,
                // Stage 31 Крок 3: WarehouseId/Items were initially dropped
                // (the in-transaction OrderCancelledEvent carried them); the
                // additive change maps them onto the legacy closure event so
                // the Inventory fact cascade and the Analytics projections
                // see the return detail. Finance ignores the new fields.
                WarehouseId = 2,
                WasPaid = true,
                TotalAmount = 850m,
                Items = [new OrderLineSnapshot { ItemId = 7, Quantity = 2 }],
                OccurredAt = FactMoment,
            }));

        Assert.Equal(9, mapped.OrderId);
        Assert.Equal(2, mapped.WarehouseId);
        Assert.True(mapped.WasPaid);
        Assert.Equal(850m, mapped.TotalAmount);
        Assert.Equal(FactMoment, mapped.CancelledAt);

        var line = Assert.Single(mapped.Items);
        Assert.Equal(7, line.ItemId);
        Assert.Equal(2, line.Quantity);
    }

    [Fact]
    public void StockMovementRecorded_MapsEveryField_AndMomentsFallOnOccurredAt()
    {
        // Stage 31 Крок 3: the movements contract gains a legacy counterpart
        // so the InProcess/Dual MediatR halves feed the movements projection
        // without a bus. Type travels as a string; CreatedAt/OccurredAt are
        // the moment the inventory.StockMovements row was created.
        var mapped = Assert.IsType<StockMovementRecordedEvent>(
            _bridge.ToLegacyMessage(new StockMovementRecordedIntegrationEvent
            {
                MovementId = 42,
                SourceWarehouseId = 2,
                TargetWarehouseId = 5,
                ItemId = 7,
                Type = "Transfer",
                Quantity = 3,
                CreatedBy = "Тестовий склад",
                Reference = "TR-42",
                OccurredAt = FactMoment,
            }));

        Assert.Equal(42, mapped.MovementId);
        Assert.Equal(2, mapped.SourceWarehouseId);
        Assert.Equal(5, mapped.TargetWarehouseId);
        Assert.Equal(7, mapped.ItemId);
        Assert.Equal("Transfer", mapped.Type);
        Assert.Equal(3, mapped.Quantity);
        Assert.Equal("Тестовий склад", mapped.CreatedBy);
        Assert.Equal("TR-42", mapped.Reference);
        Assert.Equal(FactMoment, mapped.CreatedAt);
        Assert.Equal(FactMoment, mapped.OccurredAt);
    }

    [Fact]
    public void OrderStatusChanged_MapsEveryField_AndChangedAtFallsOnOccurredAt()
    {
        var mapped = Assert.IsType<OrderStatusChangedCommittedEvent>(
            _bridge.ToLegacyMessage(new OrderStatusChangedIntegrationEvent
            {
                OrderId = 9,
                CustomerId = 8,
                OldStatus = "Pending",
                NewStatus = "Cancelled",
                TotalAmount = 850m,
                PointsRedeemed = 50,
                OccurredAt = FactMoment,
            }));

        Assert.Equal(9, mapped.OrderId);
        Assert.Equal(8, mapped.CustomerId);
        Assert.Equal("Pending", mapped.OldStatus);
        Assert.Equal("Cancelled", mapped.NewStatus);
        Assert.Equal(850m, mapped.TotalAmount);
        Assert.Equal(50, mapped.PointsRedeemed);
        Assert.Equal(FactMoment, mapped.ChangedAt);
    }

    [Fact]
    public void OrderSubmitted_HasNoInProcessCounterpart()
    {
        // Decision D3: bus-only fact until the Stage 33 reservation saga keys
        // off it; the bridge returns null and the dispatcher logs + closes.
        Assert.Null(_bridge.ToLegacyMessage(new OrderSubmittedIntegrationEvent
        {
            OrderId = 9,
            WarehouseId = 2,
            Items = [new OrderLineSnapshot { ItemId = 7, Quantity = 2 }],
        }));
    }

    [Fact]
    public void UnknownEnumValues_ThrowVisibleRetryableErrors()
    {
        // A future contract value the bridge does not know must fail loudly
        // (row retried, Admin sees the error) instead of mapping silently.
        Assert.Throws<InvalidOperationException>(() => _bridge.ToLegacyMessage(
            new ItemChangedIntegrationEvent { ChangeType = (ContractItemChangeType)99 }));
        Assert.Throws<InvalidOperationException>(() => _bridge.ToLegacyMessage(
            new WarehouseChangedIntegrationEvent { ChangeType = (ContractWarehouseChangeType)99 }));
    }
}
