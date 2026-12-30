using ERP.API.Extensions;
using ERP.Core.Data;
using ERP.Modules.Inventory.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

/// <summary>
/// Stage 32 Крок 3 regression (review finding L2): the monolith's
/// <see cref="InventoryDbContext"/> must be wired from its own
/// <c>ConnectionStrings:Inventory</c> key — never from
/// <c>ConnectionStrings:DefaultConnection</c>. Before Крок 3 every context
/// shared DefaultConnection, and a regression back to that would keep the
/// whole HTTP-level suite green (the test database hosts both schemas, so
/// every functional test would still pass against the wrong database).
/// <para>
/// The wiring is therefore pinned directly on
/// <see cref="DbContextExtension.ConfigureDbContext"/> — the single place
/// the two registrations happen — with a hermetic builder whose
/// configuration carries distinguishable values for the two keys (the
/// in-memory source is added last, so it wins over any appsettings.json or
/// environment value in the test content root). The registered connection
/// strings are read back through the resolved contexts'
/// <c>Database.GetConnectionString()</c>: constructing a DbContext never
/// opens a connection, only the registration is observed. The suite has no
/// other DbContext-options inspection pattern to follow (checked: no test
/// reads DbContext options or connection strings today).
/// </para>
/// </summary>
[Collection("integration")]
public class InventoryConnectionWiringTests
{
    // Sentinel templates: same host/port, distinguishable database names.
    // NpgsqlConnectionStringBuilder only parses them — nothing connects.
    private const string DefaultTemplate =
        "Host=localhost;Port=5432;Database=erp_wiring_default;Username=wiring_test";
    private const string InventoryTemplate =
        "Host=localhost;Port=5432;Database=erp_wiring_inventory;Username=wiring_test";
    private const string TestPassword = "wiring-test-password";

    /// <summary>
    /// A builder configured the way the production guard expects:
    /// DatabaseSettings:Password set; the Inventory key either present with
    /// the given value or absent when <c>null</c>.
    /// </summary>
    private static WebApplicationBuilder CreateConfiguredBuilder(string? inventoryTemplate)
    {
        var values = new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = DefaultTemplate,
            ["DatabaseSettings:Password"] = TestPassword,
        };
        // Always set the key — including an explicit null for the
        // absent-key case: the in-memory source is added last (highest
        // precedence), so the null outranks any appsettings.json value in
        // the test content root and GetConnectionString then yields null,
        // exactly like a truly missing key.
        values["ConnectionStrings:Inventory"] = inventoryTemplate;

        // WebApplication.CreateBuilder returns a WebApplication, which IS a
        // WebApplicationBuilder — the type ConfigureDbContext takes.
        var builder = WebApplication.CreateBuilder(Array.Empty<string>());
        builder.Configuration.AddInMemoryCollection(values);
        return builder;
    }

    [Fact]
    public void InventoryDbContext_ResolvesItsOwnKey_DistinctFromDefaultConnection()
    {
        var builder = CreateConfiguredBuilder(InventoryTemplate);
        builder.ConfigureDbContext();

        using var provider = builder.Services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var coreConnectionString = scope.ServiceProvider
            .GetRequiredService<CoreDbContext>().Database.GetConnectionString()!;
        var inventoryConnectionString = scope.ServiceProvider
            .GetRequiredService<InventoryDbContext>().Database.GetConnectionString()!;

        // Each context carries its own key's template (the Крок 3 split).
        Assert.Contains("Database=erp_wiring_default", coreConnectionString);
        Assert.Contains("Database=erp_wiring_inventory", inventoryConnectionString);
        Assert.NotEqual(coreConnectionString, inventoryConnectionString);

        // Both registrations overwrite the password from the shared key.
        Assert.Contains($"Password={TestPassword}", coreConnectionString);
        Assert.Contains($"Password={TestPassword}", inventoryConnectionString);
    }

    [Theory]
    // The guard is IsNullOrWhiteSpace, not `?? throw`: a present-but-empty
    // value would otherwise reach NpgsqlConnectionStringBuilder, which
    // silently yields defaults instead of failing (production comment).
    [InlineData(null)]   // key absent
    [InlineData("")]     // present but empty
    [InlineData("   ")]  // present but whitespace
    public void ConfigureDbContext_FailsFast_WhenInventoryKeyMissingOrBlank(string? inventoryTemplate)
    {
        var builder = CreateConfiguredBuilder(inventoryTemplate);

        var exception = Assert.Throws<InvalidOperationException>(
            () => builder.ConfigureDbContext());

        Assert.Contains("ConnectionStrings:Inventory", exception.Message);
    }
}