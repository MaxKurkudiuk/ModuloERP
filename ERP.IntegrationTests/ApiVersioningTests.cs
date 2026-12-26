using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ERP.IntegrationTests;

// Stage 31 Крок 6: API version prefix. Every controller declares canonical
// /api/v1/... routes; ApiVersioningMiddleware rewrites the compatibility
// alias /api/... onto /api/v1/... before endpoint routing, so:
//   - both prefixes serve the same endpoints (alias parity);
//   - /api/v2|v3|... pass through to 404 — a future version is never folded
//     into v1 (a folded path would hit the [Authorize] route and answer 401);
//   - paths that only look like /api (e.g. /apiary/...) are not rewritten
//     (StartsWithSegments matches whole path segments);
//   - non-/api paths (/metrics, /health, /swagger) stay untouched.
[Collection("integration")]
public class ApiVersioningTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task V1_Prefix_Serves_Same_As_Alias()
    {
        var client = _fixture.Client;
        client.DefaultRequestHeaders.Authorization = null;

        // Anonymous GET on the [Authorize] catalog: 401 on both prefixes —
        // the rewrite reaches endpoint routing identically.
        var aliasGet = await client.GetAsync("/api/items");
        var canonicalGet = await client.GetAsync("/api/v1/items");
        Assert.Equal(HttpStatusCode.Unauthorized, aliasGet.StatusCode);
        Assert.Equal(aliasGet.StatusCode, canonicalGet.StatusCode);

        // Empty login body: [ApiController] validation answers 400 on both.
        var aliasLogin = await client.PostAsJsonAsync("/api/auth/login", new { });
        var canonicalLogin = await client.PostAsJsonAsync("/api/v1/auth/login", new { });
        Assert.Equal(HttpStatusCode.BadRequest, aliasLogin.StatusCode);
        Assert.Equal(aliasLogin.StatusCode, canonicalLogin.StatusCode);
    }

    [Fact]
    public async Task Unknown_Version_Passes_Through_To404()
    {
        // If /api/v2/... were folded into v1, the [Authorize] items route
        // would answer 401; 404 proves it reached routing unmatched.
        var client = _fixture.Client;
        client.DefaultRequestHeaders.Authorization = null;

        var response = await client.GetAsync("/api/v2/items");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Versioned_Prefix_v3_Passes_Through()
    {
        // Any ^v\d+$ segment passes through untouched, not just v2.
        var response = await _fixture.Client.GetAsync("/api/v3/items");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Legacy_Alias_NonApiSegment_Not_Rewritten()
    {
        // /apiary/... starts with the characters "/api" but is not the /api
        // segment: the rewrite must not touch it. The 404 comes from the
        // unmatched route, never from a folded /api/v1ary/... path.
        var response = await _fixture.Client.GetAsync("/apiary/test");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("/api")]
    [InlineData("/api/")]
    public async Task Bare_Api_Path_Returns404_Not500(string path)
    {
        // No segment after /api: the rewrite yields /api/v1 (empty
        // remainder), which matches no endpoint — 404, never a 500.
        var response = await _fixture.Client.GetAsync(path);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task NonApi_Paths_Unaffected()
    {
        // /metrics sits outside /api and stays anonymous (Stage 29
        // decision): the version rewrite must not touch it.
        var client = _fixture.Client;
        client.DefaultRequestHeaders.Authorization = null;

        var response = await client.GetAsync("/metrics");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/plain", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Create_Returns_V1_LocationHeader()
    {
        // Admin flow through the ALIAS path: the 201 Location must point at
        // the canonical /api/v1 route (ReorderRulesController), and the
        // created rule must be served by the canonical prefix as well.
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsAdminAsync(_fixture, client);

        var tag = ReadModelTestSupport.NewTag();
        var warehouseId = await ReadModelTestSupport.CreateWarehouseAsync(client, $"WH-ver-{tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-ver-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-ver-{tag}", $"Товар {tag}");

        var response = await client.PostAsJsonAsync("/api/purchasing/reorder-rules", new
        {
            warehouseId,
            itemId,
            supplierId,
            minQuantity = 5,
            targetQuantity = 20,
            isActive = true,
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var ruleId = body.GetProperty("id").GetInt32();

        var location = response.Headers.Location?.ToString();
        Assert.NotNull(location);
        Assert.StartsWith($"/api/v1/purchasing/reorder-rules/{ruleId}", location);

        // The created rule is readable through the canonical prefix too.
        var list = await client.GetFromJsonAsync<JsonElement>("/api/v1/purchasing/reorder-rules");
        Assert.Contains(list.EnumerateArray(),
            r => r.GetProperty("id").GetInt32() == ruleId);
    }

    // Supplier/item helpers mirror ReorderTests' private shapes: every test
    // owns a unique (warehouse, item, supplier) triple in the shared
    // container and asserts only on its own rows.
    private static async Task<int> CreateSupplierAsync(
        HttpClient client, string code, string name)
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

    private static async Task<int> CreateItemAsync(HttpClient client, string code, string name)
    {
        var response = await client.PostAsJsonAsync(
            "/api/items", new { code, name, basePrice = 10m });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();
    }
}
