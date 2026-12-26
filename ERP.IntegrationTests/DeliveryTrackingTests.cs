using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Contracts.Delivery;
using ERP.Modules.Delivery.Data;
using ERP.Modules.Delivery.Enums;
using ERP.Modules.Sales.Data;
using ERP.Modules.Sales.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

// Stage 28 step 2/4: status synchronisation against the local carrier stub.
// Stage 31 Крок 4: the mirror onto the order's delivery fields and the
// Delivered -> Shipped transition travel as post-commit journal facts
// (ShipmentSyncedIntegrationEvent / ShipmentDeliveredIntegrationEvent) that
// the InProcess drain feeds to the Sales handlers - no synchronous Sales call.
// A non-Paid order survives the Delivered report: Sales' own transition rule
// rejects the Shipped move and the handler logs at information level
// (expected, not an alarm); the delivery fields still mirror.
[Collection("integration")]
public class DeliveryTrackingTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    private async Task<int> SeedOrderAsync()
    {
        var customerId = await _fixture.CreateCustomerAsync($"Доставка {Guid.NewGuid():N}");
        return await _fixture.SeedSalesOrderAsync(customerId, 1000m);
    }

    private async Task<int> CreateShipmentAsync(DeliveryProviderCode provider, int orderId)
    {
        var providerId = await _fixture.GetDeliveryProviderIdAsync(provider);
        var response = await _fixture.Client.SendAsync(new HttpRequestMessage(
            HttpMethod.Post, "/api/delivery/shipments")
        {
            Content = JsonContent.Create(new
            {
                orderId,
                providerId,
                senderCity = "Львів",
                recipientCity = "Київ",
                recipientAddress = "вул. Хрещатик, 1",
                recipientPhone = "+380501112233",
                weightKg = 2m,
                cost = 150m,
            }),
        });

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("id").GetInt32();
    }

    private async Task<JsonElement> SyncAsync(int shipmentId)
    {
        var response = await _fixture.Client.PostAsync(
            $"/api/delivery/shipments/{shipmentId}/sync", null);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task AuthorizeAsManagerAsync()
    {
        var token = await _fixture.LoginAsManagerAsync();
        _fixture.Client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token);
    }

    [Fact]
    public async Task SyncTrackingStatus_UpdatesShipmentAndMirrorsOrder()
    {
        await AuthorizeAsManagerAsync();

        var orderId = await SeedOrderAsync();
        var shipmentId = await CreateShipmentAsync(DeliveryProviderCode.NovaPoshta, orderId);

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var sales = scope.ServiceProvider.GetRequiredService<SalesDbContext>();
            // AsNoTracking: a tracked re-query would hand back the same
            // instance and make the before/after comparison a tautology.
            var before = await sales.Orders.AsNoTracking().SingleAsync(o => o.Id == orderId);
            // ShippedAt stays null until Крок 4's Shipped transition; a poll
            // must not touch it.
            Assert.Null(before.ShippedAt);

            _fixture.DeliveryStub.NovaPoshtaStatusText = "in transit";
            try
            {
                var body = await SyncAsync(shipmentId);
                Assert.Equal((int)ShipmentStatus.InTransit, body.GetProperty("status").GetInt32());
                Assert.Equal(2, body.GetProperty("tracking").GetArrayLength());
            }
            finally
            {
                _fixture.DeliveryStub.NovaPoshtaStatusText = "accepted";
            }

            var after = await sales.Orders.AsNoTracking().SingleAsync(o => o.Id == orderId);
            Assert.Null(after.ShippedAt);
        }

        using var assertScope = _fixture.Factory.Services.CreateScope();
        var delivery = assertScope.ServiceProvider.GetRequiredService<DeliveryDbContext>();
        var salesDb = assertScope.ServiceProvider.GetRequiredService<SalesDbContext>();

        var shipment = await delivery.Shipments.SingleAsync(s => s.Id == shipmentId);
        Assert.Equal(ShipmentStatus.InTransit, shipment.Status);
        Assert.NotNull(shipment.LastSyncedAt);

        var order = await salesDb.Orders.SingleAsync(o => o.Id == orderId);
        Assert.Equal(DeliveryStatus.InTransit, order.DeliveryStatus);
        // The order lifecycle itself must not change in step 2.
        Assert.Equal(OrderStatus.Paid, order.Status);
    }

    [Fact]
    public async Task SyncTrackingStatus_Delivered_ShipsTheOrder()
    {
        await AuthorizeAsManagerAsync();

        var orderId = await SeedOrderAsync();
        var shipmentId = await CreateShipmentAsync(DeliveryProviderCode.NovaPoshta, orderId);

        _fixture.DeliveryStub.NovaPoshtaStatusText = "Delivered";
        try
        {
            await SyncAsync(shipmentId);
        }
        finally
        {
            _fixture.DeliveryStub.NovaPoshtaStatusText = "accepted";
        }

        using var scope = _fixture.Factory.Services.CreateScope();
        var delivery = scope.ServiceProvider.GetRequiredService<DeliveryDbContext>();
        var sales = scope.ServiceProvider.GetRequiredService<SalesDbContext>();

        var shipment = await delivery.Shipments.SingleAsync(s => s.Id == shipmentId);
        Assert.Equal(ShipmentStatus.Delivered, shipment.Status);

        var order = await sales.Orders.SingleAsync(o => o.Id == orderId);
        Assert.Equal(DeliveryStatus.Delivered, order.DeliveryStatus);
        // Крок 4: the Delivered report ships the Paid order and stamps ShippedAt.
        Assert.Equal(OrderStatus.Shipped, order.Status);
        Assert.NotNull(order.ShippedAt);

        // Stage 31 Крок 4: both delivery facts are journaled post-commit - the
        // contract rows the InProcess drain fed to the Sales handlers above.
        // Filtered by this test's own OrderId (the shared container also
        // carries other tests' journal rows); the order saw one Delivered
        // sync, so exactly one row of each kind belongs to it.
        var synced = await MessagingTestSupport.LoadJournaledContractsAsync<ShipmentSyncedIntegrationEvent>(
            _fixture.Factory);
        Assert.Single(synced, e => e.OrderId == orderId && e.DeliveryStatus == "Delivered");

        var delivered = await MessagingTestSupport.LoadJournaledContractsAsync<ShipmentDeliveredIntegrationEvent>(
            _fixture.Factory);
        var deliveredRow = Assert.Single(delivered, e => e.OrderId == orderId);
        Assert.Equal(shipmentId, deliveredRow.ShipmentId);
    }

    [Fact]
    public async Task SyncTrackingStatus_Delivered_NonPaidOrder_StaysUnshipped()
    {
        await AuthorizeAsManagerAsync();

        // ТТН creation has no order-status gate, but Sales only allows
        // Paid -> Shipped: a Pending order must survive the Delivered report.
        var customerId = await _fixture.CreateCustomerAsync($"Доставка {Guid.NewGuid():N}");
        var orderId = await _fixture.SeedSalesOrderAsync(customerId, 1000m, OrderStatus.Pending);
        var shipmentId = await CreateShipmentAsync(DeliveryProviderCode.NovaPoshta, orderId);

        _fixture.DeliveryStub.NovaPoshtaStatusText = "Delivered";
        try
        {
            // The sync itself still answers 200: the refused transition is
            // logged, never returned to the caller.
            await SyncAsync(shipmentId);
        }
        finally
        {
            _fixture.DeliveryStub.NovaPoshtaStatusText = "accepted";
        }

        using var scope = _fixture.Factory.Services.CreateScope();
        var delivery = scope.ServiceProvider.GetRequiredService<DeliveryDbContext>();
        var sales = scope.ServiceProvider.GetRequiredService<SalesDbContext>();

        var shipment = await delivery.Shipments.SingleAsync(s => s.Id == shipmentId);
        Assert.Equal(ShipmentStatus.Delivered, shipment.Status);

        var order = await sales.Orders.SingleAsync(o => o.Id == orderId);
        Assert.Equal(OrderStatus.Pending, order.Status);
        Assert.Null(order.ShippedAt);
        Assert.Equal(DeliveryStatus.Delivered, order.DeliveryStatus);
    }

    [Fact]
    public async Task SyncTrackingStatus_KnownStatusCode_LocalizesDescription()
    {
        await AuthorizeAsManagerAsync();

        var orderId = await SeedOrderAsync();
        var shipmentId = await CreateShipmentAsync(DeliveryProviderCode.NovaPoshta, orderId);

        // The NP stub's default answer is the English code "accepted": the
        // tracking history must show the Ukrainian label, never the raw code.
        _fixture.DeliveryStub.NovaPoshtaStatusText = "accepted";
        try
        {
            var body = await SyncAsync(shipmentId);
            var tracking = body.GetProperty("tracking").EnumerateArray().ToList();
            Assert.Contains(tracking, t =>
                t.GetProperty("statusDescription").GetString() == "Прийнято"
                && t.GetProperty("status").GetInt32() == (int)ShipmentStatus.Created);
            Assert.DoesNotContain(tracking, t =>
                t.GetProperty("statusDescription").GetString() == "accepted");
        }
        finally
        {
            _fixture.DeliveryStub.NovaPoshtaStatusText = "accepted";
        }
    }

    [Fact]
    public async Task OrderShipped_AdvancesCreatedShipmentToInTransit()
    {
        await AuthorizeAsManagerAsync();

        // Крок 4: the Delivery module listens for the committed Shipped event
        // (outbox drained by the test client after the PATCH) and advances a
        // Created shipment locally - no carrier call involved.
        var orderId = await SeedOrderAsync();
        var shipmentId = await CreateShipmentAsync(DeliveryProviderCode.NovaPoshta, orderId);

        var patch = await _fixture.Client.PatchAsJsonAsync(
            $"/api/orders/{orderId}/status", new { status = (int)OrderStatus.Shipped });
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);

        using var scope = _fixture.Factory.Services.CreateScope();
        var delivery = scope.ServiceProvider.GetRequiredService<DeliveryDbContext>();

        var shipment = await delivery.Shipments.SingleAsync(s => s.Id == shipmentId);
        Assert.Equal(ShipmentStatus.InTransit, shipment.Status);
    }

    [Fact]
    public async Task SyncTrackingStatus_Ukrposhta_UsesItsOwnClient()
    {
        await AuthorizeAsManagerAsync();

        var orderId = await SeedOrderAsync();
        var shipmentId = await CreateShipmentAsync(DeliveryProviderCode.UkrPoshta, orderId);

        _fixture.DeliveryStub.UkrposhtaStatusText = "в дорозі";
        try
        {
            var body = await SyncAsync(shipmentId);
            Assert.Equal((int)ShipmentStatus.InTransit, body.GetProperty("status").GetInt32());
            // The UP stub's own description passes through localization unchanged.
            Assert.Contains(body.GetProperty("tracking").EnumerateArray().ToList(), t =>
                t.GetProperty("statusDescription").GetString() == "Статус із заглушки");
        }
        finally
        {
            _fixture.DeliveryStub.UkrposhtaStatusText = "accept";
        }

        using var scope = _fixture.Factory.Services.CreateScope();
        var delivery = scope.ServiceProvider.GetRequiredService<DeliveryDbContext>();
        var shipment = await delivery.Shipments.SingleAsync(s => s.Id == shipmentId);
        Assert.Equal(ShipmentStatus.InTransit, shipment.Status);
        Assert.NotNull(shipment.LastSyncedAt);
    }

    [Fact]
    public async Task SyncTrackingStatus_Ukrposhta_Delivered_ShipsTheOrder()
    {
        await AuthorizeAsManagerAsync();

        // Крок 4: the Delivered -> Shipped auto-path is carrier-agnostic
        // (shared SyncTrackingStatusAsync), so the second carrier gets the
        // same treatment - verified with the Ukrposhta stub wording.
        var orderId = await SeedOrderAsync();
        var shipmentId = await CreateShipmentAsync(DeliveryProviderCode.UkrPoshta, orderId);

        _fixture.DeliveryStub.UkrposhtaStatusText = "Delivered";
        try
        {
            await SyncAsync(shipmentId);
        }
        finally
        {
            _fixture.DeliveryStub.UkrposhtaStatusText = "accept";
        }

        using var scope = _fixture.Factory.Services.CreateScope();
        var delivery = scope.ServiceProvider.GetRequiredService<DeliveryDbContext>();
        var sales = scope.ServiceProvider.GetRequiredService<SalesDbContext>();

        var shipment = await delivery.Shipments.SingleAsync(s => s.Id == shipmentId);
        Assert.Equal(ShipmentStatus.Delivered, shipment.Status);

        var order = await sales.Orders.SingleAsync(o => o.Id == orderId);
        Assert.Equal(OrderStatus.Shipped, order.Status);
        Assert.NotNull(order.ShippedAt);
    }

    [Fact]
    public async Task SyncAllPending_SyncsOwnShipment()
    {
        await AuthorizeAsManagerAsync();

        var orderId = await SeedOrderAsync();
        var shipmentId = await CreateShipmentAsync(DeliveryProviderCode.NovaPoshta, orderId);

        // Default stub text maps to Created; give the sweep a moving status so
        // "synced" is observable.
        _fixture.DeliveryStub.NovaPoshtaStatusText = "in transit";
        try
        {
            var response = await _fixture.Client.PostAsync("/api/delivery/sync-all", null);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            // The shared container may hold other suites' pending shipments too,
            // so assert the delta on our own row instead of the exact count.
            Assert.True(body.GetProperty("syncedCount").GetInt32() >= 1);
        }
        finally
        {
            _fixture.DeliveryStub.NovaPoshtaStatusText = "accepted";
        }

        using var scope = _fixture.Factory.Services.CreateScope();
        var delivery = scope.ServiceProvider.GetRequiredService<DeliveryDbContext>();
        var shipment = await delivery.Shipments.SingleAsync(s => s.Id == shipmentId);
        Assert.NotNull(shipment.LastSyncedAt);
        Assert.NotEqual(ShipmentStatus.Created, shipment.Status);
    }

    [Fact]
    public async Task SyncAllPending_Delivered_ShipsTheOrder()
    {
        await AuthorizeAsManagerAsync();

        // The sweep goes through the same SyncTrackingStatusAsync, so a
        // Delivered answer during sync-all ships the order too.
        var orderId = await SeedOrderAsync();
        var shipmentId = await CreateShipmentAsync(DeliveryProviderCode.NovaPoshta, orderId);

        _fixture.DeliveryStub.NovaPoshtaStatusText = "Delivered";
        try
        {
            var response = await _fixture.Client.PostAsync("/api/delivery/sync-all", null);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        finally
        {
            _fixture.DeliveryStub.NovaPoshtaStatusText = "accepted";
        }

        using var scope = _fixture.Factory.Services.CreateScope();
        var delivery = scope.ServiceProvider.GetRequiredService<DeliveryDbContext>();
        var sales = scope.ServiceProvider.GetRequiredService<SalesDbContext>();

        var shipment = await delivery.Shipments.SingleAsync(s => s.Id == shipmentId);
        Assert.Equal(ShipmentStatus.Delivered, shipment.Status);

        var order = await sales.Orders.SingleAsync(o => o.Id == orderId);
        Assert.Equal(OrderStatus.Shipped, order.Status);
        Assert.NotNull(order.ShippedAt);
    }

    [Fact]
    public async Task SyncTrackingStatus_UnknownShipment_Returns404()
    {
        await AuthorizeAsManagerAsync();

        var response = await _fixture.Client.PostAsync("/api/delivery/shipments/999999/sync", null);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task SyncTrackingStatus_UkraineNegativeStatus_MapsToException()
    {
        await AuthorizeAsManagerAsync();

        var orderId = await SeedOrderAsync();
        var shipmentId = await CreateShipmentAsync(DeliveryProviderCode.UkrPoshta, orderId);

        // Contains "достав" inside "не доставлено": the negative guard must win.
        _fixture.DeliveryStub.UkrposhtaStatusText = "Не доставлено";
        try
        {
            var body = await SyncAsync(shipmentId);
            Assert.Equal((int)ShipmentStatus.Exception, body.GetProperty("status").GetInt32());
        }
        finally
        {
            _fixture.DeliveryStub.UkrposhtaStatusText = "accept";
        }

        using var scope = _fixture.Factory.Services.CreateScope();
        var delivery = scope.ServiceProvider.GetRequiredService<DeliveryDbContext>();
        var sales = scope.ServiceProvider.GetRequiredService<SalesDbContext>();

        var shipment = await delivery.Shipments.SingleAsync(s => s.Id == shipmentId);
        Assert.Equal(ShipmentStatus.Exception, shipment.Status);

        var order = await sales.Orders.SingleAsync(o => o.Id == orderId);
        Assert.Equal(DeliveryStatus.Exception, order.DeliveryStatus);
    }

    [Fact]
    public async Task SyncTrackingStatus_Delivered_StalePollDoesNotRegress()
    {
        await AuthorizeAsManagerAsync();

        var orderId = await SeedOrderAsync();
        var shipmentId = await CreateShipmentAsync(DeliveryProviderCode.NovaPoshta, orderId);

        _fixture.DeliveryStub.NovaPoshtaStatusText = "Delivered";
        try
        {
            await SyncAsync(shipmentId);
        }
        finally
        {
            _fixture.DeliveryStub.NovaPoshtaStatusText = "accepted";
        }

        // A stale "accepted" answer must keep the terminal Delivered state.
        var body = await SyncAsync(shipmentId);
        Assert.Equal((int)ShipmentStatus.Delivered, body.GetProperty("status").GetInt32());
        Assert.Equal(3, body.GetProperty("tracking").GetArrayLength());

        using var scope = _fixture.Factory.Services.CreateScope();
        var delivery = scope.ServiceProvider.GetRequiredService<DeliveryDbContext>();
        var sales = scope.ServiceProvider.GetRequiredService<SalesDbContext>();

        var shipment = await delivery.Shipments.SingleAsync(s => s.Id == shipmentId);
        Assert.Equal(ShipmentStatus.Delivered, shipment.Status);

        var order = await sales.Orders.SingleAsync(o => o.Id == orderId);
        Assert.Equal(DeliveryStatus.Delivered, order.DeliveryStatus);
    }

    [Fact]
    public async Task SyncTrackingStatus_CarrierDown_Returns502()
    {
        await AuthorizeAsManagerAsync();

        var orderId = await SeedOrderAsync();
        var shipmentId = await CreateShipmentAsync(DeliveryProviderCode.NovaPoshta, orderId);

        _fixture.DeliveryStub.RejectStatusPolls = true;
        try
        {
            var response = await _fixture.Client.PostAsync(
                $"/api/delivery/shipments/{shipmentId}/sync", null);
            Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        }
        finally
        {
            _fixture.DeliveryStub.RejectStatusPolls = false;
        }

        using var scope = _fixture.Factory.Services.CreateScope();
        var delivery = scope.ServiceProvider.GetRequiredService<DeliveryDbContext>();
        var shipment = await delivery.Shipments.SingleAsync(s => s.Id == shipmentId);
        // A failed poll must not corrupt the stored state.
        Assert.Equal(ShipmentStatus.Created, shipment.Status);
        Assert.Null(shipment.LastSyncedAt);
    }
}
