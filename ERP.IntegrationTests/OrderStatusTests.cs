using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Modules.Sales.Data;
using ERP.Modules.Sales.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

[Collection("integration")]
public class OrderStatusTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task PatchStatus_AsManager_UpdatesStatus()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Arrange: own order row (direct insert — status change touches no stock).
        int orderId;
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var sales = scope.ServiceProvider.GetRequiredService<SalesDbContext>();
            var order = new Order { UserId = 1, CustomerInfo = "{}", TotalAmount = 100m };
            sales.Orders.Add(order);
            await sales.SaveChangesAsync();
            orderId = order.Id;
        }

        // Act: Pending (0) -> Paid (1).
        var patch = await client.PatchAsJsonAsync(
            $"/api/orders/{orderId}/status", new { status = 1 });

        // Assert: 200 with the new numeric status, visible on re-fetch too.
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        var body = await patch.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, body.GetProperty("status").GetInt32());

        var refetch = await client.GetFromJsonAsync<JsonElement>($"/api/orders/{orderId}");
        Assert.Equal(1, refetch.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task PatchStatus_UnknownStatus_Returns400()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var patch = await client.PatchAsJsonAsync("/api/orders/1/status", new { status = 99 });

        Assert.Equal(HttpStatusCode.BadRequest, patch.StatusCode);
    }

    [Fact]
    public async Task PatchStatus_UnknownId_Returns404()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var patch = await client.PatchAsJsonAsync("/api/orders/999999/status", new { status = 1 });

        Assert.Equal(HttpStatusCode.NotFound, patch.StatusCode);
    }

    [Fact]
    public async Task PatchStatus_AsWarehouseWorker_Returns403()
    {
        var client = _fixture.Client;
        var token = await LoginAsWorkerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var patch = await client.PatchAsJsonAsync("/api/orders/1/status", new { status = 1 });

        Assert.Equal(HttpStatusCode.Forbidden, patch.StatusCode);
    }

    private async Task<string> LoginAsWorkerAsync()
    {
        var client = _fixture.Client;
        var email = $"worker-{Guid.NewGuid():N}@erp.local";
        const string password = "Erp_Test123!";

        var register = await client.PostAsJsonAsync("/api/auth/register", new
        {
            username = "test-worker",
            email,
            password,
            role = 2, // WarehouseWorker
        });
        register.EnsureSuccessStatusCode();

        var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password });
        login.EnsureSuccessStatusCode();

        var body = await login.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("token").GetString()!;
    }
}
