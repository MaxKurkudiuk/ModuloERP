using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Core.Data;
using ERP.Modules.Analytics.Data;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Sales.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

// Shared HTTP/DB helpers for the Stage 22 read-model suites. The integration
// container is shared, so every test tags its rows (WH-rm-*, SKU-RM-*) and
// asserts on deltas or on its own ids, never on absolute table counts.
internal static class ReadModelTestSupport
{
    /// <summary>
    /// Password used by every test account — both the role logins in
    /// <see cref="TestFixture"/> and per-test registrations. The accounts live
    /// in the throwaway Testcontainers database, so this is not a secret.
    /// </summary>
    public const string TestPassword = "Erp_Test123!";

    public static string NewTag() => Guid.NewGuid().ToString("N")[..12];

    public static async Task LoginAsManagerAsync(TestFixture fixture, HttpClient client)
        => await LoginAsync(client, await fixture.LoginAsManagerAsync());

    public static async Task LoginAsAdminAsync(TestFixture fixture, HttpClient client)
        => await LoginAsync(client, await fixture.LoginAsAdminAsync());

    public static async Task LoginAsWorkerAsync(TestFixture fixture, HttpClient client)
        => await LoginAsync(client, await fixture.LoginAsWarehouseWorkerAsync());

    public static void Logout(HttpClient client)
        => client.DefaultRequestHeaders.Authorization = null;

    private static Task LoginAsync(HttpClient client, string token)
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return Task.CompletedTask;
    }

    public static async Task<JsonElement> PostJsonAsync(
        HttpClient client, string url, object body)
    {
        var response = await client.PostAsJsonAsync(url, body);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>POST with no body (the rebuild default rebuilds everything).</summary>
    public static async Task<JsonElement> PostAsync(HttpClient client, string url)
    {
        var response = await client.PostAsync(url, null);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public static async Task<int> CreateWarehouseAsync(
        HttpClient client, string? name = null, string location = "Тест")
    {
        var tag = NewTag();
        var response = await client.PostAsJsonAsync(
            "/api/warehouses", new { name = name ?? $"WH-rm-{tag}", location });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();
    }

    public static async Task<int> CreateItemAsync(
        HttpClient client, string? name = null, decimal basePrice = 10m)
    {
        var tag = NewTag();
        var response = await client.PostAsJsonAsync("/api/items", new
        {
            code = $"SKU-RM-{tag}",
            name = name ?? $"Товар {tag}",
            basePrice,
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();
    }

    public static async Task AdjustAsync(
        HttpClient client, int warehouseId, int itemId, int quantity)
    {
        var response = await client.PostAsJsonAsync(
            "/api/stocks/adjust", new { warehouseId, itemId, quantity });
        response.EnsureSuccessStatusCode();
    }

    public static async Task<int> CreateOrderAsync(
        HttpClient client, int warehouseId, int customerId, int itemId, int quantity)
    {
        var response = await client.PostAsJsonAsync("/api/orders", new
        {
            warehouseId,
            customerId,
            redeemPoints = 0,
            items = new[] { new { itemId, quantity } },
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();
    }

    public static async Task<TResult> WithAnalyticsAsync<TResult>(
        TestFixture fixture, Func<AnalyticsDbContext, Task<TResult>> action)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>());
    }

    public static async Task WithAnalyticsAsync(
        TestFixture fixture, Func<AnalyticsDbContext, Task> action)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>());
    }

    public static async Task<TResult> WithInventoryAsync<TResult>(
        TestFixture fixture, Func<InventoryDbContext, Task<TResult>> action)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<InventoryDbContext>());
    }

    public static async Task<TResult> WithCoreAsync<TResult>(
        TestFixture fixture, Func<CoreDbContext, Task<TResult>> action)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<CoreDbContext>());
    }

    public static async Task<TResult> WithSalesAsync<TResult>(
        TestFixture fixture, Func<SalesDbContext, Task<TResult>> action)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<SalesDbContext>());
    }

    /// <summary>
    /// Simulates a fresh/lost read side: deletes every read row and resets the
    /// checkpoints exactly like a freshly migrated database.
    /// </summary>
    public static async Task ResetAnalyticsAsync(TestFixture fixture)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();

        await db.StockMovementReadModels.ExecuteDeleteAsync();
        await db.StockLevelReadModels.ExecuteDeleteAsync();
        await db.ItemReadModels.ExecuteDeleteAsync();
        await db.WarehouseReadModels.ExecuteDeleteAsync();
        await db.OrderReadModels.ExecuteDeleteAsync();

        await db.ProjectionCheckpoints.ExecuteUpdateAsync(setters => setters
            .SetProperty(c => c.IsInitialized, false)
            .SetProperty(c => c.LastSourceId, (int?)null)
            .SetProperty(c => c.LastSourceAt, (DateTime?)null)
            .SetProperty(c => c.LastSuccessAt, (DateTime?)null)
            .SetProperty(c => c.LastError, (string?)null)
            .SetProperty(c => c.UpdatedAt, DateTime.UtcNow));
    }
}
