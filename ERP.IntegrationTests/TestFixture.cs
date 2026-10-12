using System.Net.Http.Json;
using System.Text.Json;
using ERP.Core.Data;
using ERP.Modules.Inventory.Data;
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
        });

        // MigrateAsync creates the database if missing, then applies all migrations.
        using var scope = Factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        await services.GetRequiredService<CoreDbContext>().Database.MigrateAsync();
        await services.GetRequiredService<InventoryDbContext>().Database.MigrateAsync();
        await services.GetRequiredService<SalesDbContext>().Database.MigrateAsync();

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
            username = "test-manager",
            email,
            password,
            role = 1, // Manager
        });
        register.EnsureSuccessStatusCode();

        var login = await Client.PostAsJsonAsync("/api/auth/login", new { email, password });
        login.EnsureSuccessStatusCode();

        var body = await login.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("token").GetString()!;
    }
}
