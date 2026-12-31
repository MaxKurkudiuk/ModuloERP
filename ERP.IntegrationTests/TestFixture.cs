using System.Net.Http.Json;
using System.Text.Json;
using ERP.Core.Data;
using ERP.Core.Enums;
using ERP.Core.Services;
using ERP.Modules.Analytics.Data;
using ERP.Modules.CRM.Data;
using ERP.Modules.CRM.Entities;
using ERP.Modules.CRM.Enums;
using ERP.Modules.Delivery.Data;
using ERP.Modules.Delivery.Enums;
using ERP.Modules.Finance.Data;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Purchasing.Data;
using ERP.Modules.Sales.Data;
using ERP.Modules.Sales.Entities;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

namespace ERP.IntegrationTests;

[CollectionDefinition("integration")]
public class IntegrationCollection : ICollectionFixture<TestFixture> { }

/// <summary>
/// Shared fixture (Stage 12.2): throwaway PostgreSQL container + in-memory API
/// under <see cref="WebApplicationFactory{Program}"/>. Every test class in the
/// "integration" collection reuses the same container; the database is fresh
/// per test run and never touches dev secrets or the dev database.
/// </summary>
public class TestFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder("postgres:17-alpine")
        .WithDatabase("erp_test_db")
        .WithUsername("erp_test")
        .WithPassword(TestDbPassword)
        .Build();

    /// <summary>
    /// Stage 30 Крок 7: shared RabbitMQ broker for the messaging test classes.
    /// Publish/consume classes share it (queue isolation comes from the unique
    /// RabbitMq:ServiceName prefix each class configures); the retry/health
    /// suites build their own buses or dedicated containers.
    /// </summary>
    private readonly RabbitMqContainer _rabbitMq = new RabbitMqBuilder(RabbitMqImage)
        .WithUsername(RabbitMqTestUsername)
        .WithPassword(RabbitMqTestPassword)
        // The builder maps AMQP (5672) by default; the management plugin port
        // must be bound explicitly (Крок 7 admin endpoints read it). The
        // (port, assignRandomHostPort) overload — the (hostPort, containerPort)
        // overload has the arguments the other way around.
        .WithPortBinding(15672, assignRandomHostPort: true)
        .Build();

    /// <summary>Same image as the compose broker; the management plugin backs
    /// the Крок 7 admin endpoints' Management API reads.</summary>
    public const string RabbitMqImage = "rabbitmq:4-management-alpine";
    public const string RabbitMqTestUsername = "erp_test";
    public const string RabbitMqTestPassword = "erp_test_password";
    public const string TestDbPassword = "erp_test_password";

    public RabbitMqContainer RabbitMq => _rabbitMq;
    public string RabbitMqHost => _rabbitMq.Hostname;
    public int RabbitMqAmqpPort => _rabbitMq.GetMappedPublicPort(5672);
    public int RabbitMqManagementPort => _rabbitMq.GetMappedPublicPort(15672);

    public WebApplicationFactory<Program> Factory { get; private set; } = null!;
    public HttpClient Client { get; private set; } = null!;

    /// <summary>
    /// Container connection string, for tests that build their own host instead
    /// of the shared <see cref="Factory"/> (Stage 30 Крок 4: the bus outbox
    /// rollback test needs a bus-configured context, which the default
    /// InProcess factory does not register).
    /// </summary>
    public string ConnectionString => _db.GetConnectionString();

    /// <summary>
    /// Stage 28: local carrier API stub. Tests must never reach the real
    /// Nova Poshta / Ukrposhta endpoints, so both BaseUrls point here.
    /// </summary>
    public DeliveryApiStubServer DeliveryStub { get; } = new();

    /// <summary>
    /// Stage 28 step 3: local ПРРО API stub. Tests must never reach the real
    /// Checkbox / Вчасно.Каса endpoints, so the Fiscal BaseUrls point here.
    /// </summary>
    public FiscalApiStubServer FiscalStub { get; } = new();

    public async Task InitializeAsync()
    {
        await _db.StartAsync();
        // Must be up before the factory reads the Delivery:* / Fiscal:* BaseUrls.
        await DeliveryStub.StartAsync();
        await FiscalStub.StartAsync();
        // Stage 30 Крок 7: the broker backs the messaging test classes; the
        // InProcess suites never touch it.
        await _rabbitMq.StartAsync();

        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            // Hermetic config: container connection string + fixed JWT settings.
            // NOTE: ConfigureDbContext overwrites the connection-string password with
            // DatabaseSettings:Password, so the container password must be set here too.
            builder.UseSetting("ConnectionStrings:DefaultConnection", _db.GetConnectionString());
            // Stage 32 Крок 3: the monolith's InventoryDbContext reads its own
            // key (ConfigureDbContext throws InvalidOperationException when it
            // is missing). The inventory schema lives in the same test
            // database, so both keys point at the one container connection.
            builder.UseSetting("ConnectionStrings:Inventory", _db.GetConnectionString());
            builder.UseSetting("DatabaseSettings:Password", TestDbPassword);
            builder.UseSetting("JwtSettings:Secret", "integration-test-secret-min-32-chars-000000");
            builder.UseSetting("JwtSettings:Issuer", "ModuloERP.API");
            builder.UseSetting("JwtSettings:Audience", "ModuloERP.Angular");
            // Keep the reorder background worker out of the test run.
            builder.UseSetting("Purchasing:AutoReorderEnabled", "false");
            // RFM refresh must only happen through events or explicit calls.
            builder.UseSetting("Crm:SegmentRefreshEnabled", "false");
            // Stage 22: project inline so a GET after a POST sees the read model,
            // and keep the movement safety-net sweep/backfill out of the run.
            builder.UseSetting("Analytics:ProjectionMode", "Inline");
            builder.UseSetting("Analytics:MovementPollSeconds", "0");
            builder.UseSetting("Analytics:AutoBackfill", "false");
            // Stage 23: keep the outbox polling loop out of the test run; the
            // suites call OutboxProcessor.RunOnceAsync() explicitly.
            builder.UseSetting("Outbox:Enabled", "false");
            // Stage 28: carrier APIs point at the local stub; fixed test keys
            // so DeliveryService never trips its "key not configured" guard.
            builder.UseSetting("Delivery:NovaPoshta:BaseUrl", DeliveryStub.NovaPoshtaUrl);
            builder.UseSetting("Delivery:NovaPoshta:ApiKey", "test-np-key");
            builder.UseSetting("Delivery:Ukrposhta:BaseUrl", DeliveryStub.UkrposhtaUrl);
            builder.UseSetting("Delivery:Ukrposhta:ApiKey", "test-uk-key");
            // Stage 28 step 3: the ПРРО API points at the local stub with a
            // fixed test key; Checkbox is the active provider for the run.
            builder.UseSetting("Fiscal:ActiveProvider", "Checkbox");
            builder.UseSetting("Fiscal:Checkbox:BaseUrl", FiscalStub.Url);
            builder.UseSetting("Fiscal:Checkbox:ApiKey", "test-fiscal-key");

            // D5: the shared suite must stay on the MediatR flow regardless of a
            // developer's dev-stabilization override in ERP.API user secrets
            // (WebApplicationFactory runs in Development and loads them).
            builder.UseSetting("Messaging:Mode", "InProcess");
            builder.UseSetting("Messaging:OutboxEnabled", "false");
            builder.UseSetting("RabbitMq:Enabled", "false");
        });

        // MigrateAsync creates the database if missing, then applies all migrations.
        // Core goes first so core."OutboxMessages" exists before any Outbox use.
        using var scope = Factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        await services.GetRequiredService<CoreDbContext>().Database.MigrateAsync();
        await services.GetRequiredService<InventoryDbContext>().Database.MigrateAsync();
        // CRM goes before Sales: the Sales migration backfills crm tables.
        await services.GetRequiredService<CrmDbContext>().Database.MigrateAsync();
        await services.GetRequiredService<SalesDbContext>().Database.MigrateAsync();
        // Stage 28: delivery schema; ordered after Sales per the stage plan
        // (no FK dependency - Shipment.OrderId is a plain int).
        await services.GetRequiredService<DeliveryDbContext>().Database.MigrateAsync();
        await services.GetRequiredService<FinanceDbContext>().Database.MigrateAsync();
        await services.GetRequiredService<PurchasingDbContext>().Database.MigrateAsync();
        // Analytics goes last: its read models project the source schemas.
        await services.GetRequiredService<AnalyticsDbContext>().Database.MigrateAsync();

        Client = Factory.CreateDefaultClient(new DrainOutboxHandler(this));
    }

    /// <summary>
    /// Drains the journal. The polling loop is disabled in tests, so the
    /// HTTP client drains after every write to keep the Stage 22 assertion
    /// style ("a GET after a POST sees the projection") deterministic.
    /// Stage 31 Крок 3: a handler can journal further rows while a batch is
    /// being processed (the Inventory order fact cascade publishes the
    /// ORDER-/ORD- movement and level facts from the committed OrderCommitted/
    /// OrderCancelled row), so a single cycle is no longer quiescence - keep
    /// running cycles until the journal is empty. The cap only guards against
    /// a pathological producer; failing rows drop out of the batch once their
    /// retry limit is reached.
    /// </summary>
    public async Task DrainOutboxAsync()
    {
        const int maxCycles = 20;
        var processor = Factory.Services.GetRequiredService<OutboxProcessor>();

        for (var cycle = 0; cycle < maxCycles; cycle++)
        {
            var attempted = await processor.RunOnceAsync();
            if (attempted == 0)
            {
                return;
            }
        }
    }

    /// <summary>
    /// Stage 23 test shim: a real HTTP request has already committed its
    /// business transaction, so publishing the queued outbox rows before the
    /// test regains control is equivalent to an immediate process-now call.
    /// </summary>
    private sealed class DrainOutboxHandler(TestFixture fixture) : DelegatingHandler
    {
        private readonly TestFixture _fixture = fixture;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);

            if (request.Method != HttpMethod.Get && request.Method != HttpMethod.Head)
            {
                await _fixture.DrainOutboxAsync();
            }

            return response;
        }
    }

    public async Task DisposeAsync()
    {
        Client.Dispose();
        await Factory.DisposeAsync();
        await DeliveryStub.DisposeAsync();
        await FiscalStub.DisposeAsync();
        await _rabbitMq.DisposeAsync();
        await _db.DisposeAsync();
    }

    /// <summary>
    /// Resolves a seeded carrier's id (NovaPoshta/UkrPoshta rows are inserted
    /// by the AddDeliveryIntegrationFields migration) for delivery tests.
    /// </summary>
    public async Task<int> GetDeliveryProviderIdAsync(DeliveryProviderCode code)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DeliveryDbContext>();
        var provider = await db.DeliveryProviders.SingleAsync(p => p.Code == code);
        return provider.Id;
    }

    public async Task<string> LoginAsManagerAsync()
    {
        var email = $"manager-{Guid.NewGuid():N}@erp.local";
        const string password = ReadModelTestSupport.TestPassword;

        var register = await Client.PostAsJsonAsync("/api/auth/register", new
        {
            firstName = "Тест",
            lastName = "Менеджер",
            email,
            password,
            role = 1, // Manager
        });
        register.EnsureSuccessStatusCode();

        // Self-registration is pending since Stage 18.5; tests approve it
        // directly through the shared DbContext instead of an admin UI.
        await ActivateUserAsync(email);

        var login = await Client.PostAsJsonAsync("/api/auth/login", new { email, password });
        login.EnsureSuccessStatusCode();

        var body = await login.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("token").GetString()!;
    }

    public async Task<string> LoginAsAdminAsync()
    {
        var email = $"admin-{Guid.NewGuid():N}@erp.local";
        const string password = ReadModelTestSupport.TestPassword;

        var register = await Client.PostAsJsonAsync("/api/auth/register", new
        {
            firstName = "Тест",
            lastName = "Адмін",
            email,
            password,
            role = 0, // Admin
        });
        register.EnsureSuccessStatusCode();

        await ActivateUserAsync(email);

        var login = await Client.PostAsJsonAsync("/api/auth/login", new { email, password });
        login.EnsureSuccessStatusCode();

        var body = await login.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("token").GetString()!;
    }

    public async Task<string> LoginAsWarehouseWorkerAsync()
    {
        var email = $"worker-{Guid.NewGuid():N}@erp.local";
        const string password = ReadModelTestSupport.TestPassword;

        var register = await Client.PostAsJsonAsync("/api/auth/register", new
        {
            firstName = "Тест",
            lastName = "Складщик",
            email,
            password,
            role = 2, // WarehouseWorker
        });
        register.EnsureSuccessStatusCode();

        await ActivateUserAsync(email);

        var login = await Client.PostAsJsonAsync("/api/auth/login", new { email, password });
        login.EnsureSuccessStatusCode();

        var body = await login.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("token").GetString()!;
    }

    private static int _customerPhoneCounter = Random.Shared.Next(600_000_000, 900_000_000);

    /// <summary>
    /// Seeds an Active CRM customer for order tests (Stage 21). Inserted through
    /// the DbContext rather than HTTP so read-only tests do not need a manager
    /// token; the phone is unique per call, keeping the shared container clean.
    /// No loyalty account is created - CustomerDirectory must handle that.
    /// </summary>
    public async Task<int> CreateCustomerAsync(
        string? name = null,
        CustomerStatus status = CustomerStatus.Active)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();

        var phone = "+380" + (Interlocked.Increment(ref _customerPhoneCounter)
            % 1_000_000_000).ToString("D9");

        var customer = new Customer
        {
            Name = name ?? $"Тестовий клієнт {Guid.NewGuid():N}",
            Phone = phone,
            Status = status,
        };

        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer.Id;
    }

    /// <summary>
    /// Gives an existing customer a loyalty account (tier + balance) and,
    /// optionally, an RFM segment (Stage 21, Step 4 tests). The metrics service
    /// that normally assigns these arrives in Step 5, so tests seed them directly.
    /// </summary>
    public async Task SeedLoyaltyAsync(
        int customerId,
        LoyaltyTier tier = LoyaltyTier.Bronze,
        int pointsBalance = 0,
        RfmSegment? segment = null)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();

        var customer = await db.Customers
            .Include(c => c.LoyaltyAccount)
            .SingleAsync(c => c.Id == customerId);

        if (segment.HasValue)
        {
            customer.RfmSegment = segment.Value;
        }

        if (customer.LoyaltyAccount is null)
        {
            db.LoyaltyAccounts.Add(new LoyaltyAccount
            {
                CustomerId = customerId,
                Tier = tier,
                PointsBalance = pointsBalance,
                UpdatedAt = DateTime.UtcNow,
            });
        }
        else
        {
            customer.LoyaltyAccount.Tier = tier;
            customer.LoyaltyAccount.PointsBalance = pointsBalance;
            customer.LoyaltyAccount.UpdatedAt = DateTime.UtcNow;
        }

        await db.SaveChangesAsync();
    }

    private static int _syntheticOrderIdCounter = 900_000_000;

    /// <summary>
    /// Seeds a CRM <c>CustomerOrder</c> projection directly (Stage 21, Step 5
    /// metrics tests). Bypasses the event handlers so LTV/RFM thresholds can be
    /// pinned without creating real orders; <c>OrderId</c> uses a high synthetic
    /// range so it never collides with a real sales order. Stage 31 Крок 4: the
    /// status is the CRM-owned <see cref="CustomerOrderStatus"/> enum (member
    /// names identical to the Sales statuses, stored as string).
    /// </summary>
    public async Task<int> SeedCustomerOrderAsync(
        int customerId,
        decimal totalAmount,
        CustomerOrderStatus status = CustomerOrderStatus.Paid,
        DateTime? revenueAt = null,
        DateTime? orderedAt = null,
        int pointsRedeemed = 0)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();

        var now = DateTime.UtcNow;
        var order = new CustomerOrder
        {
            OrderId = Interlocked.Increment(ref _syntheticOrderIdCounter),
            CustomerId = customerId,
            TotalAmount = totalAmount,
            Status = status,
            OrderedAt = orderedAt ?? now,
            RevenueAt = status is CustomerOrderStatus.Paid or CustomerOrderStatus.Shipped
                ? revenueAt ?? now
                : null,
            CancelledAt = status == CustomerOrderStatus.Cancelled ? now : null,
            PointsRedeemed = pointsRedeemed,
            CreatedAt = now,
            UpdatedAt = now,
        };

        db.CustomerOrders.Add(order);
        await db.SaveChangesAsync();
        return order.OrderId;
    }

    /// <summary>
    /// Seeds a <c>sales."Orders"</c> row directly, without touching stock or
    /// publishing events (Stage 21, Step 5 reconcile tests). Use it to simulate
    /// an order CRM never saw.
    /// </summary>
    public async Task<int> SeedSalesOrderAsync(
        int customerId,
        decimal totalAmount,
        OrderStatus status = OrderStatus.Paid,
        DateTime? createdAt = null,
        int pointsRedeemed = 0)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SalesDbContext>();

        var order = new Order
        {
            UserId = 1,
            CustomerId = customerId,
            CustomerName = $"Тестовий клієнт {Guid.NewGuid():N}",
            CustomerPhone = "+380000000000",
            Subtotal = totalAmount,
            TotalAmount = totalAmount,
            Status = status,
            CreatedAt = createdAt ?? DateTime.UtcNow,
            PointsRedeemed = pointsRedeemed,
        };

        db.Orders.Add(order);
        await db.SaveChangesAsync();
        return order.Id;
    }

    /// <summary>
    /// Marks a self-registered account as approved, replacing the not-yet-built
    /// administrator approval screen in integration tests.
    /// </summary>
    public async Task ActivateUserAsync(string email)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        var user = await db.Users.SingleAsync(u => u.Email == email);
        user.Status = UserStatus.Active;
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Sets an account status directly (Stage 25). Used before the admin API
    /// exists in tests; later stages drive this through <c>UsersController</c>.
    /// </summary>
    public async Task SetUserStatusAsync(string email, UserStatus status)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        var user = await db.Users.SingleAsync(u => u.Email == email);
        user.Status = status;
        await db.SaveChangesAsync();
    }
}
