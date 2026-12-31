using System.Net.Http.Json;
using System.Text.Json;
using ERP.Contracts.Common;
using ERP.Core.Data;
using ERP.Core.Entities;
using ERP.Core.Services;
using ERP.Messaging.Admin;
using ERP.Messaging.Options;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ERP.IntegrationTests;

/// <summary>
/// Stage 30 Крок 7: shared helpers for the broker-backed messaging test
/// classes. Builds a <see cref="WebApplicationFactory{Program}"/> with the
/// bus enabled against a Testcontainers RabbitMQ (same hermetic settings as
/// <see cref="TestFixture"/>, plus the RabbitMq section), a unique queue
/// prefix per class and polling/drain utilities so tests never sleep on
/// fixed delays (Крок 7 test plan).
/// </summary>
internal static class MessagingTestSupport
{
    /// <summary>Bus mode for the Крок 7 broker tests: the bus half only
    /// (Крок 6's dispatcher matrix already covers Dual/InProcess).</summary>
    public const string BrokerMode = "Broker";

    public static WebApplicationFactory<Program> CreateBrokerFactory(
        TestFixture fixture,
        string serviceName,
        string rabbitMqHost,
        int amqpPort,
        int managementPort)
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            // Hermetic base config — mirrors TestFixture (same database,
            // JWT settings and background-worker kill switches).
            builder.UseSetting("ConnectionStrings:DefaultConnection", fixture.ConnectionString);
            // Stage 32 Крок 3: same dedicated key as TestFixture (the monolith
            // fails fast without it); the inventory schema shares the test DB.
            builder.UseSetting("ConnectionStrings:Inventory", fixture.ConnectionString);
            builder.UseSetting("DatabaseSettings:Password", TestFixture.TestDbPassword);
            builder.UseSetting("JwtSettings:Secret", "integration-test-secret-min-32-chars-000000");
            builder.UseSetting("JwtSettings:Issuer", "ModuloERP.API");
            builder.UseSetting("JwtSettings:Audience", "ModuloERP.Angular");
            builder.UseSetting("Purchasing:AutoReorderEnabled", "false");
            builder.UseSetting("Crm:SegmentRefreshEnabled", "false");
            builder.UseSetting("Analytics:ProjectionMode", "Inline");
            builder.UseSetting("Analytics:MovementPollSeconds", "0");
            builder.UseSetting("Analytics:AutoBackfill", "false");
            builder.UseSetting("Outbox:Enabled", "false");
            builder.UseSetting("Delivery:NovaPoshta:BaseUrl", fixture.DeliveryStub.NovaPoshtaUrl);
            builder.UseSetting("Delivery:NovaPoshta:ApiKey", "test-np-key");
            builder.UseSetting("Delivery:Ukrposhta:BaseUrl", fixture.DeliveryStub.UkrposhtaUrl);
            builder.UseSetting("Delivery:Ukrposhta:ApiKey", "test-uk-key");
            builder.UseSetting("Fiscal:ActiveProvider", "Checkbox");
            builder.UseSetting("Fiscal:Checkbox:BaseUrl", fixture.FiscalStub.Url);
            builder.UseSetting("Fiscal:Checkbox:ApiKey", "test-fiscal-key");

            // Stage 30 Крок 7: bus on against the test broker, unique queue
            // prefix per test class, fast retry schedule (the production
            // default — 8 retries over ~31 s — is for real traffic).
            builder.UseSetting("Messaging:Mode", BrokerMode);
            builder.UseSetting("Messaging:OutboxEnabled", "false");
            builder.UseSetting("RabbitMq:Enabled", "true");
            builder.UseSetting("RabbitMq:Host", rabbitMqHost);
            builder.UseSetting("RabbitMq:Port", amqpPort.ToString());
            builder.UseSetting("RabbitMq:ManagementPort", managementPort.ToString());
            builder.UseSetting("RabbitMq:Username", TestFixture.RabbitMqTestUsername);
            builder.UseSetting("RabbitMq:Password", TestFixture.RabbitMqTestPassword);
            builder.UseSetting("RabbitMq:ServiceName", serviceName);
            builder.UseSetting("RabbitMq:RetryIntervalsMs:0", "50");
            builder.UseSetting("RabbitMq:RetryIntervalsMs:1", "50");
            builder.UseSetting("RabbitMq:RetryIntervalsMs:2", "50");
        });
    }

    /// <summary>Runs one Stage 23 journal cycle on the given factory's host
    /// (the polling loop is off in tests, like TestFixture).</summary>
    public static async Task DrainOutboxAsync(WebApplicationFactory<Program> factory)
    {
        var processor = factory.Services.GetRequiredService<OutboxProcessor>();
        await processor.RunOnceAsync();
    }

    /// <summary>The production admin service pointed at the test broker —
    /// the real Крок 7 endpoint logic, not a test double.</summary>
    public static MessagingAdminService CreateAdminService(
        string host,
        int amqpPort,
        int managementPort,
        string username = TestFixture.RabbitMqTestUsername,
        string password = TestFixture.RabbitMqTestPassword)
        => new(Options.Create(new RabbitMqOptions
        {
            Host = host,
            Port = amqpPort,
            ManagementPort = managementPort,
            Username = username,
            Password = password,
        }));

    /// <summary>
    /// Polls <paramref name="predicate"/> every 250 ms until it returns true
    /// or the timeout expires, then fails the test with
    /// <paramref name="failure"/>. Replaces Thread.Sleep-style waits.
    /// </summary>
    public static async Task WaitUntilAsync(
        Func<Task<bool>> predicate, TimeSpan timeout, string failure)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (await predicate())
                return;
            await Task.Delay(250);
        }

        if (!await predicate())
            Assert.Fail(failure);
    }

    /// <summary>
    /// Seeds a sale-shaped context the SuccessfulSaleTests way: a catalog item
    /// (unique code), a warehouse and a stock row, through the given factory's
    /// DbContext + HTTP client.
    /// </summary>
    public static async Task<(int ItemId, int WarehouseId)> SeedSaleContextAsync(
        WebApplicationFactory<Program> factory, HttpClient client, int stock, string codePrefix)
    {
        int itemId;
        using (var scope = factory.Services.CreateScope())
        {
            var core = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            var item = new CoreItem
            {
                Code = $"{codePrefix}-{Guid.NewGuid():N}",
                Name = "Messaging test item",
                Type = "Product",
                BasePrice = 100m,
            };
            core.Items.Add(item);
            await core.SaveChangesAsync();
            itemId = item.Id;
        }

        var warehouseResponse = await client.PostAsJsonAsync(
            "/api/warehouses", new { name = $"{codePrefix} WH {Guid.NewGuid():N}", location = "Test" });
        warehouseResponse.EnsureSuccessStatusCode();
        var warehouseId = (await warehouseResponse.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();

        var stockResponse = await client.PostAsJsonAsync(
            "/api/stocks/adjust", new { warehouseId, itemId, quantity = stock });
        stockResponse.EnsureSuccessStatusCode();

        return (itemId, warehouseId);
    }

    /// <summary>
    /// Reads the Stage 23 journal rows of one contract type and deserializes
    /// them with the journal's web-defaults JSON settings (the payload format
    /// <c>Outbox.EnqueueAsync</c> writes).
    /// </summary>
    public static async Task<List<TContract>> LoadJournaledContractsAsync<TContract>(
        WebApplicationFactory<Program> factory)
        where TContract : IntegrationEvent
    {
        using var scope = factory.Services.CreateScope();
        var core = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        var rows = await core.OutboxMessages
            .Where(m => m.Type == typeof(TContract).FullName)
            .ToListAsync();

        return rows
            .Select(r => JsonSerializer.Deserialize<TContract>(r.Payload, JournalJson)!)
            .ToList();
    }

    public static async Task<int> CountJournaledAsync(
        WebApplicationFactory<Program> factory, Type contractType)
    {
        using var scope = factory.Services.CreateScope();
        var core = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        return await core.OutboxMessages.CountAsync(m => m.Type == contractType.FullName);
    }

    /// <summary>Matches the journal payload format (JsonSerializerDefaults.Web).</summary>
    private static readonly JsonSerializerOptions JournalJson = new(JsonSerializerDefaults.Web);
}
