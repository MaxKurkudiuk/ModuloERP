using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Contracts.Delivery;
using ERP.Modules.Delivery.Data;
using ERP.Modules.Delivery.Entities;
using ERP.Modules.Delivery.Enums;
using ERP.Modules.Sales.Data;
using ERP.Modules.Sales.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

// Stage 28 step 2: ТТН creation against the local carrier stub (never the real
// Nova Poshta / Ukrposhta APIs), idempotency, filters and error mapping.
// Delta-based assertions on the shared container; NP-/UK- prefixes come from
// the stub's generated document numbers.
// Stage 31 Крок 4: the order mirror is no longer a synchronous Sales call —
// the shipment commits first and the fact rides the journal (post-commit
// ShipmentSyncedIntegrationEvent); the InProcess drain feeds it to the Sales
// handler, so the mirror assertions below hold with the mirror applied.
[Collection("integration")]
public class DeliveryShipmentTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    private async Task<int> SeedOrderAsync()
    {
        var customerId = await _fixture.CreateCustomerAsync($"Доставка {Guid.NewGuid():N}");
        return await _fixture.SeedSalesOrderAsync(customerId, 1000m);
    }

    private static HttpRequestMessage ShipmentRequest(
        int orderId, int providerId, string phone = "+380501112233") => new(HttpMethod.Post, "/api/delivery/shipments")
    {
        Content = JsonContent.Create(new
        {
            orderId,
            providerId,
            senderCity = "Львів",
            recipientCity = "Київ",
            recipientAddress = "вул. Хрещатик, 1",
            recipientPhone = phone,
            weightKg = 1.5m,
            cost = 120m,
        }),
    };

    [Fact]
    public async Task CreateShipment_CreatesShipmentAndMirrorsOntoOrder()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var orderId = await SeedOrderAsync();
        var providerId = await _fixture.GetDeliveryProviderIdAsync(DeliveryProviderCode.NovaPoshta);

        var response = await client.SendAsync(ShipmentRequest(orderId, providerId));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var shipmentId = body.GetProperty("id").GetInt32();
        var trackingNumber = body.GetProperty("trackingNumber").GetString()!;
        Assert.StartsWith("NP-", trackingNumber);
        Assert.Equal((int)ShipmentStatus.Created, body.GetProperty("status").GetInt32());
        Assert.Equal(1, body.GetProperty("tracking").GetArrayLength());

        using var scope = _fixture.Factory.Services.CreateScope();
        var delivery = scope.ServiceProvider.GetRequiredService<DeliveryDbContext>();
        var sales = scope.ServiceProvider.GetRequiredService<SalesDbContext>();

        var shipment = await delivery.Shipments.SingleAsync(s => s.Id == shipmentId);
        Assert.Equal(orderId, shipment.OrderId);
        Assert.Equal(providerId, shipment.ProviderId);
        Assert.Equal(trackingNumber, shipment.TrackingNumber);
        Assert.Equal("UAH", shipment.Currency);
        Assert.NotNull(shipment.ProviderShipmentId);

        var history = await delivery.ShipmentTrackings
            .Where(t => t.ShipmentId == shipmentId)
            .ToListAsync();
        var row = Assert.Single(history);
        Assert.Equal(ShipmentStatus.Created, row.Status);
        Assert.Equal("ТТН створено", row.StatusDescription);

        var order = await sales.Orders.SingleAsync(o => o.Id == orderId);
        Assert.Equal(trackingNumber, order.TrackingNumber);
        Assert.Equal(providerId, order.ShippingProviderId);
        Assert.Equal(120m, order.DeliveryCost);
        Assert.Equal(DeliveryStatus.Created, order.DeliveryStatus);
        // ShippedAt belongs to Крок 4's Shipped transition, not to ТТН creation.
        Assert.Null(order.ShippedAt);

        // Stage 31 Крок 4: the mirror fact is journaled post-commit with the
        // exact shipment payload — the contract row the InProcess drain feeds
        // to the Sales handler above. Filtered by this test's own OrderId:
        // the shared container also carries other tests' journal rows.
        var synced = await MessagingTestSupport.LoadJournaledContractsAsync<ShipmentSyncedIntegrationEvent>(
            _fixture.Factory);
        var journalRow = Assert.Single(synced, e => e.OrderId == orderId);
        Assert.Equal(trackingNumber, journalRow.TrackingNumber);
        Assert.Equal(providerId, journalRow.ProviderId);
        Assert.Equal(120m, journalRow.DeliveryCost);
        Assert.Equal("Created", journalRow.DeliveryStatus);
    }

    [Fact]
    public async Task CreateShipment_DuplicateOrder_Returns409()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var orderId = await SeedOrderAsync();
        var providerId = await _fixture.GetDeliveryProviderIdAsync(DeliveryProviderCode.NovaPoshta);

        var first = await client.SendAsync(ShipmentRequest(orderId, providerId));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        var second = await client.SendAsync(ShipmentRequest(orderId, providerId));
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);

        using var scope = _fixture.Factory.Services.CreateScope();
        var delivery = scope.ServiceProvider.GetRequiredService<DeliveryDbContext>();
        Assert.Equal(1, await delivery.Shipments.CountAsync(s => s.OrderId == orderId));
    }

    [Fact]
    public async Task CreateShipment_InvalidRequest_Returns400WithUkrainianErrors()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var orderId = await SeedOrderAsync();
        var providerId = await _fixture.GetDeliveryProviderIdAsync(DeliveryProviderCode.NovaPoshta);

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/delivery/shipments")
        {
            Content = JsonContent.Create(new
            {
                orderId,
                providerId,
                senderCity = "Львів",
                recipientCity = "Київ",
                recipientAddress = "вул. Хрещатик, 1",
                recipientPhone = "", // required
                weightKg = 0m, // must be > 0
                cost = 120m,
            }),
        };
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        var errors = problem.GetProperty("errors");
        Assert.True(errors.TryGetProperty("RecipientPhone", out _));
        Assert.True(errors.TryGetProperty("WeightKg", out _));
    }

    [Fact]
    public async Task CreateShipment_UnknownOrder_Returns404()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var providerId = await _fixture.GetDeliveryProviderIdAsync(DeliveryProviderCode.NovaPoshta);
        var response = await client.SendAsync(ShipmentRequest(987_654_321, providerId));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task CreateShipment_UnknownProvider_Returns400()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var orderId = await SeedOrderAsync();
        var response = await client.SendAsync(ShipmentRequest(orderId, 999_999));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateShipment_CarrierRejects_Returns502AndLeavesNoShipment()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var orderId = await SeedOrderAsync();
        var providerId = await _fixture.GetDeliveryProviderIdAsync(DeliveryProviderCode.NovaPoshta);

        _fixture.DeliveryStub.RejectCreates = true;
        try
        {
            var response = await client.SendAsync(ShipmentRequest(orderId, providerId));
            Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        }
        finally
        {
            _fixture.DeliveryStub.RejectCreates = false;
        }

        using var scope = _fixture.Factory.Services.CreateScope();
        var delivery = scope.ServiceProvider.GetRequiredService<DeliveryDbContext>();
        var sales = scope.ServiceProvider.GetRequiredService<SalesDbContext>();

        Assert.Equal(0, await delivery.Shipments.CountAsync(s => s.OrderId == orderId));
        var order = await sales.Orders.SingleAsync(o => o.Id == orderId);
        Assert.Null(order.TrackingNumber);
        Assert.Equal(DeliveryStatus.None, order.DeliveryStatus);
    }

    [Fact]
    public async Task GetShipments_FiltersAndPaginates()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var npProviderId = await _fixture.GetDeliveryProviderIdAsync(DeliveryProviderCode.NovaPoshta);
        var ukProviderId = await _fixture.GetDeliveryProviderIdAsync(DeliveryProviderCode.UkrPoshta);

        var npOrderId = await SeedOrderAsync();
        var ukOrderId = await SeedOrderAsync();

        var np = await client.SendAsync(ShipmentRequest(npOrderId, npProviderId));
        Assert.Equal(HttpStatusCode.Created, np.StatusCode);
        var uk = await client.SendAsync(ShipmentRequest(ukOrderId, ukProviderId));
        Assert.Equal(HttpStatusCode.Created, uk.StatusCode);

        var npId = (await np.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        var ukId = (await uk.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        // Filter by order: exactly one row.
        var byOrder = await client.GetFromJsonAsync<JsonElement>(
            $"/api/delivery/shipments?orderId={npOrderId}");
        Assert.Equal(1, byOrder.GetProperty("totalCount").GetInt32());
        Assert.Equal(npId, byOrder.GetProperty("items")[0].GetProperty("id").GetInt32());

        // Filter by provider: the Ukrposhta shipment is present.
        var byProvider = await client.GetFromJsonAsync<JsonElement>(
            $"/api/delivery/shipments?providerId={ukProviderId}&pageSize=100");
        Assert.Contains(byProvider.GetProperty("items").EnumerateArray(),
            item => item.GetProperty("id").GetInt32() == ukId);

        // Paging: a page of one still reports the full total.
        var page = await client.GetFromJsonAsync<JsonElement>("/api/delivery/shipments?pageSize=1");
        Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.True(page.GetProperty("totalCount").GetInt32() >= 2);
        Assert.Equal(1, page.GetProperty("page").GetInt32());
    }

    [Fact]
    public async Task GetShipment_UnknownId_Returns404()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await client.GetAsync("/api/delivery/shipments/999999");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetProviders_ListsCarriersAndNeverLeaksKeys()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await client.GetAsync("/api/delivery/providers");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var json = await response.Content.ReadAsStringAsync();
        var providers = JsonSerializer.Deserialize<JsonElement[]>(json)!;

        var codes = providers
            .Select(p => (DeliveryProviderCode)p.GetProperty("code").GetInt32())
            .ToList();
        Assert.Contains(DeliveryProviderCode.NovaPoshta, codes);
        Assert.Contains(DeliveryProviderCode.UkrPoshta, codes);

        foreach (var provider in providers)
        {
            Assert.True(provider.GetProperty("isActive").GetBoolean());
            Assert.True(provider.GetProperty("hasApiKey").GetBoolean());
        }

        // The configured test keys must never appear in the payload.
        Assert.False(json.Contains("test-np-key", StringComparison.OrdinalIgnoreCase));
        Assert.False(json.Contains("test-uk-key", StringComparison.OrdinalIgnoreCase));
    }
}
