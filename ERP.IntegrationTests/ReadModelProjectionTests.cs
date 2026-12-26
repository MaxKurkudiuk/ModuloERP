using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Modules.Analytics.Data;
using ERP.Modules.Analytics.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

// Stage 22, Step 4: the analytics event handlers project the read models
// inline (TestFixture sets Analytics:ProjectionMode=Inline), so after every
// write the projected rows are visible immediately. Stage 31 Крок 3: the
// read models own their enums (OrderStatus/StockMovementType mirrors of the
// Sales/Inventory ones), and the order stock facts arrive through the
// Inventory post-commit cascade. Shared container: every test uses its own
// tagged warehouse/item and assertions are scoped to those rows (deltas),
// never absolute counts.
[Collection("integration")]
public class ReadModelProjectionTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task CreateItem_ProjectsItemReadModel()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var itemId = await CreateItemAsync(client, $"SKU-RM-{tag}", $"Товар {tag}", 10m);

        var model = await GetItemReadModelAsync(itemId);
        Assert.NotNull(model);
        Assert.Equal(itemId, model.ItemId);
        Assert.Equal($"SKU-RM-{tag}", model.Code);
        Assert.Equal($"Товар {tag}", model.Name);
        Assert.Equal(10m, model.BasePrice);
    }

    [Fact]
    public async Task CreateWarehouse_ProjectsWarehouseReadModel()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH-rm-{tag}", "Львів");

        var model = await GetWarehouseReadModelAsync(warehouseId);
        Assert.NotNull(model);
        Assert.Equal(warehouseId, model.WarehouseId);
        Assert.Equal($"WH-rm-{tag}", model.Name);
        Assert.Equal("Львів", model.Location);
    }

    [Fact]
    public async Task AdjustStock_ProjectsStockLevelAndInboundMovement()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH-rm-{tag}", "Львів");
        var itemId = await CreateItemAsync(client, $"SKU-RM-{tag}", $"Товар {tag}", 10m);

        var adjust = await client.PostAsJsonAsync(
            "/api/stocks/adjust", new { warehouseId, itemId, quantity = 5 });
        adjust.EnsureSuccessStatusCode();

        var level = await GetStockLevelReadModelAsync(warehouseId, itemId);
        Assert.NotNull(level);
        Assert.Equal(5, level.Quantity);
        Assert.Equal($"WH-rm-{tag}", level.WarehouseName);
        Assert.Equal($"SKU-RM-{tag}", level.ItemCode);
        Assert.Equal($"Товар {tag}", level.ItemName);

        var movement = await GetMovementReadModelAsync(
            itemId, m => m.Type == StockMovementType.Inbound && m.SourceWarehouseId == warehouseId);
        Assert.NotNull(movement);
        Assert.Equal(5, movement.Quantity);
        Assert.Equal($"SKU-RM-{tag}", movement.ItemCode);
        Assert.Equal($"Товар {tag}", movement.ItemName);
        Assert.Equal($"WH-rm-{tag}", movement.SourceWarehouseName);
        Assert.Equal("Тест Менеджер", movement.CreatedBy);
        Assert.Null(movement.Reference);
    }

    [Fact]
    public async Task TransferStock_ProjectsBothStockLevelsAndTransferMovement()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var fromId = await CreateWarehouseAsync(client, $"WH-rm-{tag}", "Львів");
        var toId = await CreateWarehouseAsync(client, $"WH-rm-{tag}-B", "Одес");
        var itemId = await CreateItemAsync(client, $"SKU-RM-{tag}", $"Товар {tag}", 10m);
        await AdjustStockAsync(client, fromId, itemId, 5);

        var transfer = await client.PostAsJsonAsync("/api/stocks/transfer", new
        {
            fromWarehouseId = fromId,
            toWarehouseId = toId,
            itemId,
            quantity = 3,
        });
        transfer.EnsureSuccessStatusCode();

        var fromLevel = await GetStockLevelReadModelAsync(fromId, itemId);
        Assert.NotNull(fromLevel);
        Assert.Equal(2, fromLevel.Quantity);

        var toLevel = await GetStockLevelReadModelAsync(toId, itemId);
        Assert.NotNull(toLevel);
        Assert.Equal(3, toLevel.Quantity);
        Assert.Equal($"WH-rm-{tag}-B", toLevel.WarehouseName);

        var movement = await GetMovementReadModelAsync(
            itemId, m => m.Type == StockMovementType.Transfer && m.SourceWarehouseId == fromId);
        Assert.NotNull(movement);
        Assert.Equal(3, movement.Quantity);
        Assert.Equal(fromId, movement.SourceWarehouseId);
        Assert.Equal(toId, movement.TargetWarehouseId);
        Assert.Equal($"WH-rm-{tag}", movement.SourceWarehouseName);
        Assert.Equal($"WH-rm-{tag}-B", movement.TargetWarehouseName);
    }

    [Fact]
    public async Task CreateOrder_ProjectsOrderReadModelAndStockLevel()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH-rm-{tag}", "Львів");
        var itemId = await CreateItemAsync(client, $"SKU-RM-{tag}", $"Товар {tag}", 150m);
        await AdjustStockAsync(client, warehouseId, itemId, 10);

        var customerName = $"Клієнт {tag}";
        var customerId = await _fixture.CreateCustomerAsync(customerName);

        var response = await client.PostAsJsonAsync("/api/orders", new
        {
            warehouseId,
            customerId,
            redeemPoints = 0,
            items = new[] { new { itemId, quantity = 2 } },
        });
        response.EnsureSuccessStatusCode();
        var orderId = (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();

        var order = await GetOrderReadModelAsync(orderId);
        Assert.NotNull(order);
        Assert.Equal(OrderStatus.Pending, order.Status);
        Assert.Equal(customerId, order.CustomerId);
        Assert.Equal(customerName, order.CustomerName);
        Assert.StartsWith("+380", order.CustomerPhone);
        Assert.Equal(300m, order.TotalAmount);
        Assert.Equal(1, order.ItemsCount);
        Assert.Equal(warehouseId, order.WarehouseId);
        Assert.Equal($"WH-rm-{tag}", order.WarehouseName);

        // The order's outbound deduction was committed inside the Sales
        // transaction; the Inventory post-commit cascade (OrderCommitted ->
        // ORDER-{orderId} facts) journals the StockLevelChanged fact with the
        // absolute post-deduction quantity, so the level row shows 8.
        var level = await GetStockLevelReadModelAsync(warehouseId, itemId);
        Assert.NotNull(level);
        Assert.Equal(8, level.Quantity);
    }

    [Fact]
    public async Task CancelOrder_ProjectsCancelledStatusAndRestoresStock()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH-rm-{tag}", "Львів");
        var itemId = await CreateItemAsync(client, $"SKU-RM-{tag}", $"Товар {tag}", 150m);
        await AdjustStockAsync(client, warehouseId, itemId, 10);

        var customerId = await _fixture.CreateCustomerAsync($"Клієнт {tag}");
        var orderId = await CreateOrderAsync(client, warehouseId, customerId, itemId, 2);

        var cancel = await client.PatchAsJsonAsync(
            $"/api/orders/{orderId}/status", new { status = (int)OrderStatus.Cancelled });
        cancel.EnsureSuccessStatusCode();

        var order = await GetOrderReadModelAsync(orderId);
        Assert.NotNull(order);
        Assert.Equal(OrderStatus.Cancelled, order.Status);

        // The cancellation's inbound return is committed before the
        // committed events project; the Inventory cancellation cascade
        // journals the ORD-{orderId} facts, so the level shows the restored
        // stock and the return movement is projected from its fact.
        var level = await GetStockLevelReadModelAsync(warehouseId, itemId);
        Assert.NotNull(level);
        Assert.Equal(10, level.Quantity);

        var movement = await GetMovementReadModelAsync(
            itemId, m => m.Type == StockMovementType.Inbound
                && m.SourceWarehouseId == warehouseId
                && m.CreatedBy == $"Замовлення #{orderId}");
        Assert.NotNull(movement);
        Assert.Equal(2, movement.Quantity);
    }

    [Fact]
    public async Task ReceivePurchaseOrder_ProjectsStockLevelAndInboundMovement()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH-rm-{tag}", "Львів");
        var supplierId = await CreateSupplierAsync(client, $"SUP-RM-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-RM-{tag}", $"Товар {tag}", 10m);
        await SetPriceAsync(client, supplierId, itemId, 7.5m);

        var purchaseOrder = await CreatePurchaseOrderAsync(client, supplierId, warehouseId, new { itemId, quantity = 3 });
        var purchaseOrderId = purchaseOrder.GetProperty("id").GetInt32();
        (await client.PostAsync($"/api/purchasing/orders/{purchaseOrderId}/order", null)).EnsureSuccessStatusCode();
        var receive = await client.PostAsync($"/api/purchasing/orders/{purchaseOrderId}/receive", null);
        Assert.Equal(HttpStatusCode.OK, receive.StatusCode);

        var level = await GetStockLevelReadModelAsync(warehouseId, itemId);
        Assert.NotNull(level);
        Assert.Equal(3, level.Quantity);

        var movement = await GetMovementReadModelAsync(
            itemId, m => m.Reference == $"PO-{purchaseOrderId}");
        Assert.NotNull(movement);
        Assert.Equal(StockMovementType.Inbound, movement.Type);
        Assert.Equal(3, movement.Quantity);
        Assert.Equal(warehouseId, movement.SourceWarehouseId);
        Assert.Null(movement.TargetWarehouseId);
    }

    [Fact]
    public async Task RenameWarehouse_UpdatesReadModelKeepingSnapshots()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var oldName = $"WH-rm-{tag}";
        var newName = $"WH-rm-{tag}-renamed";
        var warehouseId = await CreateWarehouseAsync(client, oldName, "Львів");
        var itemId = await CreateItemAsync(client, $"SKU-RM-{tag}", $"Товар {tag}", 10m);
        await AdjustStockAsync(client, warehouseId, itemId, 5);

        var level = await GetStockLevelReadModelAsync(warehouseId, itemId);
        Assert.NotNull(level);
        Assert.Equal(oldName, level.WarehouseName);

        var movement = await GetMovementReadModelAsync(
            itemId, m => m.SourceWarehouseId == warehouseId);
        Assert.NotNull(movement);
        Assert.Equal(oldName, movement.SourceWarehouseName);

        var rename = await client.PutAsJsonAsync(
            $"/api/warehouses/{warehouseId}", new { name = newName, location = "Львів" });
        rename.EnsureSuccessStatusCode();

        // The warehouse read model is refreshed by WarehouseChangedEvent, but
        // the snapshot policy keeps the already-projected stock-level and
        // movement rows on the old name: ProjectWarehouseAsync does not
        // rewrite stock rows, and movements are never rewritten on replay.
        var warehouse = await GetWarehouseReadModelAsync(warehouseId);
        Assert.NotNull(warehouse);
        Assert.Equal(newName, warehouse.Name);

        var levelAfter = await GetStockLevelReadModelAsync(warehouseId, itemId);
        Assert.NotNull(levelAfter);
        Assert.Equal(oldName, levelAfter.WarehouseName);

        var movementAfter = await GetMovementReadModelAsync(
            itemId, m => m.SourceWarehouseId == warehouseId);
        Assert.NotNull(movementAfter);
        Assert.Equal(oldName, movementAfter.SourceWarehouseName);
    }

    private async Task AuthenticateAsManagerAsync(HttpClient client)
    {
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    private static string NewTag() => Guid.NewGuid().ToString("N")[..12];

    private async Task<ItemReadModel?> GetItemReadModelAsync(int itemId)
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();
        return await db.ItemReadModels.AsNoTracking()
            .FirstOrDefaultAsync(r => r.ItemId == itemId);
    }

    private async Task<WarehouseReadModel?> GetWarehouseReadModelAsync(int warehouseId)
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();
        return await db.WarehouseReadModels.AsNoTracking()
            .FirstOrDefaultAsync(r => r.WarehouseId == warehouseId);
    }

    private async Task<StockLevelReadModel?> GetStockLevelReadModelAsync(int warehouseId, int itemId)
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();
        return await db.StockLevelReadModels.AsNoTracking()
            .FirstOrDefaultAsync(r => r.WarehouseId == warehouseId && r.ItemId == itemId);
    }

    private async Task<OrderReadModel?> GetOrderReadModelAsync(int orderId)
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();
        return await db.OrderReadModels.AsNoTracking()
            .FirstOrDefaultAsync(r => r.OrderId == orderId);
    }

    private async Task<StockMovementReadModel?> GetMovementReadModelAsync(
        int itemId, Func<StockMovementReadModel, bool> predicate)
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();
        var movements = await db.StockMovementReadModels.AsNoTracking()
            .Where(m => m.ItemId == itemId)
            .ToListAsync();
        return movements.FirstOrDefault(predicate);
    }

    private static async Task<int> CreateItemAsync(HttpClient client, string code, string name, decimal basePrice)
    {
        var response = await client.PostAsJsonAsync(
            "/api/items", new { code, name, basePrice });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();
    }

    private static async Task<int> CreateWarehouseAsync(HttpClient client, string name, string location)
    {
        var response = await client.PostAsJsonAsync(
            "/api/warehouses", new { name, location });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();
    }

    private static async Task AdjustStockAsync(HttpClient client, int warehouseId, int itemId, int quantity)
    {
        var response = await client.PostAsJsonAsync(
            "/api/stocks/adjust", new { warehouseId, itemId, quantity });
        response.EnsureSuccessStatusCode();
    }

    private static async Task<int> CreateOrderAsync(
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

    private static async Task<int> CreateSupplierAsync(HttpClient client, string code, string name)
    {
        var response = await client.PostAsJsonAsync("/api/purchasing/suppliers", new
        {
            code,
            name,
            contactPerson = "Іван Петренко",
            email = "buyer@example.com",
            phone = "+380441234567",
            address = "Київ",
            paymentTermsDays = 14,
            deliveryTerms = "Нова Пошта",
            minOrderAmount = 1000m,
            currency = "UAH",
            leadTimeDays = 5,
            notes = "Тест",
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();
    }

    private static async Task SetPriceAsync(
        HttpClient client, int supplierId, int itemId, decimal unitCost, int minOrderQuantity = 1)
    {
        var response = await client.PutAsJsonAsync(
            $"/api/purchasing/suppliers/{supplierId}/items/{itemId}",
            new { unitCost, minOrderQuantity });
        response.EnsureSuccessStatusCode();
    }

    private static async Task<JsonElement> CreatePurchaseOrderAsync(
        HttpClient client, int supplierId, int warehouseId, params object[] items)
    {
        var response = await client.PostAsJsonAsync("/api/purchasing/orders", new
        {
            supplierId,
            warehouseId,
            notes = "Тестове отримання",
            items,
        });
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
