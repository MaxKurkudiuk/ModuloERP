using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Modules.Purchasing.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

// Stage 20.2: supplier CRUD, soft deactivation, price lists and role checks.
// Shared container — every row is isolated by a unique SUP-/SKU- tag and
// assertions are delta-based.
[Collection("integration")]
public class SupplierTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task CreateSupplier_NormalizesCodeAndAppearsInSearch()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var code = $"SUP-{tag}";
        var name = $"Постачальник {tag}";

        var create = await client.PostAsJsonAsync(
            "/api/purchasing/suppliers", SupplierPayload(code.ToLowerInvariant(), name));

        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var created = await create.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(code.ToUpperInvariant(), created.GetProperty("code").GetString());
        Assert.True(created.GetProperty("isActive").GetBoolean());

        var list = await client.GetFromJsonAsync<JsonElement>(
            $"/api/purchasing/suppliers?query={tag}&active=true");

        var row = list.GetProperty("items").EnumerateArray()
            .Single(r => r.GetProperty("code").GetString() == code.ToUpperInvariant());
        Assert.Equal(name, row.GetProperty("name").GetString());
        Assert.Equal("UAH", row.GetProperty("currency").GetString());

        // The search term is actually applied, and paging binds from the query string.
        var none = await client.GetFromJsonAsync<JsonElement>(
            $"/api/purchasing/suppliers?query=zzz-no-{tag}-match");
        Assert.Equal(0, none.GetProperty("totalCount").GetInt32());

        var paged = await client.GetFromJsonAsync<JsonElement>(
            $"/api/purchasing/suppliers?query={tag}&pageSize=1");
        Assert.Equal(1, paged.GetProperty("pageSize").GetInt32());
    }

    [Fact]
    public async Task CreateSupplier_DuplicateCodeInDifferentCase_Returns400()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        await CreateSupplierAsync(client, $"SUP-DUP-{tag}", "Перший");

        var duplicate = await client.PostAsJsonAsync(
            "/api/purchasing/suppliers", SupplierPayload($"sup-dup-{tag}", "Другий"));

        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
    }

    [Fact]
    public async Task UpdateSupplier_ChangesTermsAndCurrency()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var id = await CreateSupplierAsync(client, $"SUP-UPD-{tag}", "До оновлення");

        var payload = new
        {
            code = $"SUP-UPD-{tag}",
            name = $"Оновлений {tag}",
            contactPerson = "Марія",
            email = "new@example.com",
            phone = "+380501112233",
            address = "Львів",
            paymentTermsDays = 30,
            deliveryTerms = "Самовивіз",
            minOrderAmount = 5000m,
            currency = "usd",
            leadTimeDays = 10,
            notes = "Оновлені умови",
        };

        var update = await client.PutAsJsonAsync($"/api/purchasing/suppliers/{id}", payload);

        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var body = await update.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal($"Оновлений {tag}", body.GetProperty("name").GetString());
        Assert.Equal("USD", body.GetProperty("currency").GetString());
        Assert.Equal(30, body.GetProperty("paymentTermsDays").GetInt32());
    }

    [Fact]
    public async Task GetSupplier_ReturnsPriceListJoinedWithCatalog()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var itemId = await CreateItemAsync(client, $"SKU-SUP-{tag}", $"Товар {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-PRICE-{tag}", $"Прайс {tag}");

        var upsert = await client.PutAsJsonAsync(
            $"/api/purchasing/suppliers/{supplierId}/items/{itemId}",
            new { unitCost = 12.5m, minOrderQuantity = 3, leadTimeDays = 2 });

        Assert.Equal(HttpStatusCode.OK, upsert.StatusCode);
        var price = await upsert.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal($"SKU-SUP-{tag}", price.GetProperty("itemCode").GetString());
        Assert.Equal($"Товар {tag}", price.GetProperty("itemName").GetString());
        Assert.Equal("UAH", price.GetProperty("currency").GetString());
        Assert.Equal(3, price.GetProperty("minOrderQuantity").GetInt32());

        var details = await client.GetFromJsonAsync<JsonElement>(
            $"/api/purchasing/suppliers/{supplierId}");

        var row = details.GetProperty("items").EnumerateArray()
            .Single(i => i.GetProperty("itemId").GetInt32() == itemId);
        Assert.Equal(12.5m, row.GetProperty("unitCost").GetDecimal());
        Assert.True(row.GetProperty("isActive").GetBoolean());
    }

    [Fact]
    public async Task DeleteSupplier_SoftDeactivatesAndHidesFromActiveFilter()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var code = $"SUP-DEL-{tag}";
        var id = await CreateSupplierAsync(client, code, $"Видалення {tag}");

        var delete = await client.DeleteAsync($"/api/purchasing/suppliers/{id}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);

        // Persisted soft delete: the row stays with IsActive = false.
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PurchasingDbContext>();
            var row = await db.Suppliers.AsNoTracking().SingleAsync(s => s.Id == id);
            Assert.False(row.IsActive);
        }

        var active = await client.GetFromJsonAsync<JsonElement>(
            $"/api/purchasing/suppliers?query={tag}&active=true&pageSize=1");
        Assert.Equal(0, active.GetProperty("totalCount").GetInt32());

        var inactive = await client.GetFromJsonAsync<JsonElement>(
            $"/api/purchasing/suppliers?query={tag}&active=false");
        Assert.Contains(inactive.GetProperty("items").EnumerateArray(),
            r => r.GetProperty("code").GetString() == code.ToUpperInvariant());

        // History remains readable by id; only the flag changed.
        var card = await client.GetFromJsonAsync<JsonElement>(
            $"/api/purchasing/suppliers/{id}");
        Assert.False(card.GetProperty("isActive").GetBoolean());
        Assert.Equal(code.ToUpperInvariant(), card.GetProperty("code").GetString());
    }

    [Fact]
    public async Task UpsertPriceForUnknownItem_Returns404()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var supplierId = await CreateSupplierAsync(client, $"SUP-404-{tag}", $"Невідомий товар {tag}");

        var upsert = await client.PutAsJsonAsync(
            $"/api/purchasing/suppliers/{supplierId}/items/999999",
            new { unitCost = 10m, minOrderQuantity = 1 });

        Assert.Equal(HttpStatusCode.NotFound, upsert.StatusCode);
    }

    [Fact]
    public async Task DeletePriceRow_DeactivatesIt()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var itemId = await CreateItemAsync(client, $"SKU-SUP-DEL-{tag}", "Позиція");
        var supplierId = await CreateSupplierAsync(client, $"SUP-PRICEDEL-{tag}", "Прайс");

        var upsert = await client.PutAsJsonAsync(
            $"/api/purchasing/suppliers/{supplierId}/items/{itemId}",
            new { unitCost = 7m, minOrderQuantity = 1 });
        upsert.EnsureSuccessStatusCode();

        var delete = await client.DeleteAsync(
            $"/api/purchasing/suppliers/{supplierId}/items/{itemId}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);

        var items = await client.GetFromJsonAsync<JsonElement>(
            $"/api/purchasing/suppliers/{supplierId}/items");
        var row = items.EnumerateArray()
            .Single(i => i.GetProperty("itemId").GetInt32() == itemId);
        Assert.False(row.GetProperty("isActive").GetBoolean());
    }

    [Fact]
    public async Task CreateSupplier_InvalidPayload_Returns400()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var badEmail = await client.PostAsJsonAsync(
            "/api/purchasing/suppliers",
            new
            {
                code = $"SUP-BAD-{tag}",
                name = "Bad email",
                email = "not-an-email",
                currency = "UAH",
            });
        Assert.Equal(HttpStatusCode.BadRequest, badEmail.StatusCode);

        var badCurrency = await client.PostAsJsonAsync(
            "/api/purchasing/suppliers",
            SupplierPayload($"SUP-BADCUR-{tag}", "Bad currency", "GBP"));
        Assert.Equal(HttpStatusCode.BadRequest, badCurrency.StatusCode);

        var badCost = await client.PutAsJsonAsync(
            "/api/purchasing/suppliers/1/items/1",
            new { unitCost = 0m, minOrderQuantity = 0 });
        Assert.Equal(HttpStatusCode.BadRequest, badCost.StatusCode);
    }

    [Fact]
    public async Task WarehouseWorker_Returns403()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsWarehouseWorkerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var list = await client.GetAsync("/api/purchasing/suppliers");
        Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);

        var create = await client.PostAsJsonAsync(
            "/api/purchasing/suppliers", SupplierPayload($"SUP-403-{NewTag()}", "Заборонено"));
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
    }

    [Fact]
    public async Task Anonymous_Returns401()
    {
        var client = _fixture.Client;
        client.DefaultRequestHeaders.Authorization = null;

        var list = await client.GetAsync("/api/purchasing/suppliers");
        Assert.Equal(HttpStatusCode.Unauthorized, list.StatusCode);
    }

    private async Task AuthenticateAsManagerAsync(HttpClient client)
    {
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    private static string NewTag() => Guid.NewGuid().ToString("N")[..12];

    private static object SupplierPayload(string code, string name, string currency = "UAH") => new
    {
        code,
        name,
        contactPerson = "Іван Петренко",
        email = "buyer@example.com",
        phone = "+380441234567",
        address = "Київ, вул. Тестова 1",
        paymentTermsDays = 14,
        deliveryTerms = "Нова Пошта",
        minOrderAmount = 1000m,
        currency,
        leadTimeDays = 5,
        notes = "Тестовий постачальник",
    };

    private async Task<int> CreateSupplierAsync(HttpClient client, string code, string name)
    {
        var response = await client.PostAsJsonAsync(
            "/api/purchasing/suppliers", SupplierPayload(code, name));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();
    }

    private static async Task<int> CreateItemAsync(HttpClient client, string code, string name)
    {
        var response = await client.PostAsJsonAsync(
            "/api/items", new { code, name, basePrice = 10m });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();
    }
}
