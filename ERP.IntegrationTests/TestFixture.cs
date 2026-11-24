using System.Net.Http.Json;
using System.Text.Json;
using ERP.Core.Data;
using ERP.Core.Enums;
using ERP.Modules.CRM.Data;
using ERP.Modules.CRM.Entities;
using ERP.Modules.CRM.Enums;
using ERP.Modules.Finance.Data;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Purchasing.Data;
using ERP.Modules.Sales.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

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
        .WithPassword("erp_test_password")
        .Build();

    public WebApplicationFactory<Program> Factory { get; private set; } = null!;
    public HttpClient Client { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await _db.StartAsync();

        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            // Hermetic config: container connection string + fixed JWT settings.
            // NOTE: ConfigureDbContext overwrites the connection-string password with
            // DatabaseSettings:Password, so the container password must be set here too.
            builder.UseSetting("ConnectionStrings:DefaultConnection", _db.GetConnectionString());
            builder.UseSetting("DatabaseSettings:Password", "erp_test_password");
            builder.UseSetting("JwtSettings:Secret", "integration-test-secret-min-32-chars-000000");
            builder.UseSetting("JwtSettings:Issuer", "ModuloERP.API");
            builder.UseSetting("JwtSettings:Audience", "ModuloERP.Angular");
            // Keep the reorder background worker out of the test run.
            builder.UseSetting("Purchasing:AutoReorderEnabled", "false");
            // RFM refresh must only happen through events or explicit calls.
            builder.UseSetting("Crm:SegmentRefreshEnabled", "false");
        });

        // MigrateAsync creates the database if missing, then applies all migrations.
        using var scope = Factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        await services.GetRequiredService<CoreDbContext>().Database.MigrateAsync();
        await services.GetRequiredService<InventoryDbContext>().Database.MigrateAsync();
        // CRM goes before Sales: the Sales migration backfills crm tables.
        await services.GetRequiredService<CrmDbContext>().Database.MigrateAsync();
        await services.GetRequiredService<SalesDbContext>().Database.MigrateAsync();
        await services.GetRequiredService<FinanceDbContext>().Database.MigrateAsync();
        await services.GetRequiredService<PurchasingDbContext>().Database.MigrateAsync();

        Client = Factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        Client.Dispose();
        await Factory.DisposeAsync();
        await _db.DisposeAsync();
    }

    public async Task<string> LoginAsManagerAsync()
    {
        var email = $"manager-{Guid.NewGuid():N}@erp.local";
        const string password = "Erp_Test123!";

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
        const string password = "Erp_Test123!";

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
        const string password = "Erp_Test123!";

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
}
