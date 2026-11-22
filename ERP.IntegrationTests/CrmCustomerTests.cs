using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Modules.CRM.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

// Stage 21.2: customer base - create/update/status, phone normalization,
// duplicate handling, search/filter/paging and the read-vs-write role split.
// Shared container: rows are isolated by a unique phone/email tag and
// assertions are delta-based.
[Collection("integration")]
public class CrmCustomerTests(TestFixture fixture)
{
    private static int _phoneCounter = Random.Shared.Next(1, 100_000_000);

    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task CreateCustomer_GeneratesSequentialCodeAndLoyaltyAccount()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var first = await CreateCustomerAsync(
            client, $"Клієнт А {tag}", NewPhone(), $"crm-a-{tag}@erp.local");
        var second = await CreateCustomerAsync(
            client, $"Клієнт Б {tag}", NewPhone(), $"crm-b-{tag}@erp.local");

        var firstCode = first.GetProperty("code").GetString()!;
        var secondCode = second.GetProperty("code").GetString()!;

        // The code comes from crm."CustomerCodeSeq" via the column default; an
        // empty string here would mean EF bypassed the default and the unique
        // index would already be broken.
        Assert.StartsWith("CUS-", firstCode);
        Assert.Equal(10, firstCode.Length);
        Assert.True(
            int.Parse(secondCode[4..]) > int.Parse(firstCode[4..]),
            $"{secondCode} should follow {firstCode}");

        Assert.Equal(0, first.GetProperty("status").GetInt32()); // Active
        Assert.Equal("New", first.GetProperty("rfmSegment").GetString());

        var loyalty = first.GetProperty("loyalty");
        Assert.Equal(0, loyalty.GetProperty("tier").GetInt32()); // Bronze
        Assert.Equal(0, loyalty.GetProperty("pointsBalance").GetInt32());

        // The account really exists in the crm schema, not just in the DTO.
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
        var customerId = first.GetProperty("id").GetInt32();
        var account = await db.LoyaltyAccounts.AsNoTracking()
            .SingleAsync(a => a.CustomerId == customerId);
        Assert.Equal(0, account.PointsBalance);
    }

    [Fact]
    public async Task CreateCustomer_DuplicatePhoneInAnotherFormat_Returns409()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var phone = NewPhone(); // +380XXXXXXXXX
        await CreateCustomerAsync(client, $"Оригінал {tag}", phone, $"crm-dup-{tag}@erp.local");

        // Same number written the way people type it locally.
        var localFormat = "0" + phone[4..];

        var duplicate = await client.PostAsJsonAsync(
            "/api/crm/customers", CustomerPayload($"Дубль {tag}", localFormat, null));

        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
    }

    [Fact]
    public async Task CreateCustomer_DuplicateEmailInAnotherCase_Returns409()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var email = $"crm-case-{tag}@erp.local";
        await CreateCustomerAsync(client, $"Оригінал {tag}", NewPhone(), email);

        var duplicate = await client.PostAsJsonAsync(
            "/api/crm/customers", CustomerPayload($"Дубль {tag}", NewPhone(), email.ToUpperInvariant()));

        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
    }

    [Fact]
    public async Task CreateCustomer_InvalidPhone_Returns400()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var response = await client.PostAsJsonAsync(
            "/api/crm/customers", CustomerPayload($"Поганий телефон {tag}", "12345", null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetCustomers_SearchesByTagPhoneAndFilters()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var phone = NewPhone();
        await CreateCustomerAsync(client, $"Пошук {tag}", phone, $"crm-find-{tag}@erp.local");
        await CreateCustomerAsync(client, $"Інший {NewTag()}", NewPhone(), null);

        var byName = await client.GetFromJsonAsync<JsonElement>($"/api/crm/customers?query={tag}");
        Assert.Equal(1, byName.GetProperty("totalCount").GetInt32());

        // The stored phone is normalized, so a typed +380... term still matches.
        var byPhone = await client.GetFromJsonAsync<JsonElement>(
            $"/api/crm/customers?query={Uri.EscapeDataString(phone)}");
        Assert.Equal(1, byPhone.GetProperty("totalCount").GetInt32());

        var byStatus = await client.GetFromJsonAsync<JsonElement>(
            $"/api/crm/customers?query={tag}&status=0");
        Assert.Equal(1, byStatus.GetProperty("totalCount").GetInt32());

        // Tier comes from the joined loyalty account.
        var byTier = await client.GetFromJsonAsync<JsonElement>(
            $"/api/crm/customers?query={tag}&tier=0");
        Assert.Equal(1, byTier.GetProperty("totalCount").GetInt32());

        // RfmSegment binds by name from the query string.
        var bySegment = await client.GetFromJsonAsync<JsonElement>(
            $"/api/crm/customers?query={tag}&rfmSegment=New");
        Assert.Equal(1, bySegment.GetProperty("totalCount").GetInt32());

        var paged = await client.GetFromJsonAsync<JsonElement>(
            $"/api/crm/customers?query={tag}&pageSize=1");
        Assert.Equal(1, paged.GetProperty("pageSize").GetInt32());
        Assert.Single(paged.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task UpdateCustomer_ChangesProfileAndNormalizesPhone()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var created = await CreateCustomerAsync(
            client, $"До оновлення {tag}", NewPhone(), $"crm-upd-{tag}@erp.local");
        var id = created.GetProperty("id").GetInt32();

        var phone = NewPhone();
        var localFormat = "0" + phone[4..];
        var update = await client.PutAsJsonAsync(
            $"/api/crm/customers/{id}",
            CustomerPayload($"Оновлений {tag}", localFormat, $"crm-upd-new-{tag}@erp.local"));

        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var body = await update.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal($"Оновлений {tag}", body.GetProperty("name").GetString());
        Assert.Equal(phone, body.GetProperty("phone").GetString());
        Assert.Equal($"crm-upd-new-{tag}@erp.local", body.GetProperty("email").GetString());
    }

    [Fact]
    public async Task UpdateCustomer_DuplicateEmail_Returns409()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var takenEmail = $"crm-taken-{tag}@erp.local";
        await CreateCustomerAsync(client, $"Зайнятий {tag}", NewPhone(), takenEmail);
        var other = await CreateCustomerAsync(client, $"Вільний {tag}", NewPhone(), null);

        var update = await client.PutAsJsonAsync(
            $"/api/crm/customers/{other.GetProperty("id").GetInt32()}",
            CustomerPayload($"Вільний {tag}", NewPhone(), takenEmail));

        Assert.Equal(HttpStatusCode.Conflict, update.StatusCode);
    }

    [Fact]
    public async Task PatchStatus_BlocksCustomerAndKeepsHistory()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var created = await CreateCustomerAsync(
            client, $"Блокування {tag}", NewPhone(), $"crm-block-{tag}@erp.local");
        var id = created.GetProperty("id").GetInt32();

        var patch = await client.PatchAsJsonAsync(
            $"/api/crm/customers/{id}/status", new { status = 2 }); // Blocked

        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        var body = await patch.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, body.GetProperty("status").GetInt32());

        // No DELETE path: the row is still readable by id.
        var card = await client.GetFromJsonAsync<JsonElement>($"/api/crm/customers/{id}");
        Assert.Equal(2, card.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task GetLoyalty_ReturnsEmptyLedgerForNewCustomer()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var created = await CreateCustomerAsync(
            client, $"Лояльність {NewTag()}", NewPhone(), null);
        var id = created.GetProperty("id").GetInt32();

        var ledger = await client.GetFromJsonAsync<JsonElement>($"/api/crm/customers/{id}/loyalty");

        Assert.Equal(0, ledger.GetProperty("pointsBalance").GetInt32());
        Assert.Equal(0, ledger.GetProperty("tier").GetInt32());
        Assert.Equal(0, ledger.GetProperty("transactions").GetArrayLength());
    }

    [Fact]
    public async Task AnonymousGets401_WorkerCanReadButNotWrite()
    {
        var client = _fixture.Client;

        client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/crm/customers")).StatusCode);

        // The Sales order form needs the picker for every role.
        var token = await _fixture.LoginAsWarehouseWorkerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/crm/customers")).StatusCode);

        var write = await client.PostAsJsonAsync(
            "/api/crm/customers", CustomerPayload($"Заборонено {NewTag()}", NewPhone(), null));
        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
    }

    private async Task AuthenticateAsManagerAsync(HttpClient client)
    {
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    private static async Task<JsonElement> CreateCustomerAsync(
        HttpClient client, string name, string phone, string? email)
    {
        var response = await client.PostAsJsonAsync(
            "/api/crm/customers", CustomerPayload(name, phone, email));
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static object CustomerPayload(string name, string phone, string? email) => new
    {
        name,
        phone,
        email,
        address = "Київ, вул. Тестова 1",
        notes = "Тестовий клієнт",
    };

    // 9 random digits keep the +380XXXXXXXXX shape while staying unique per row.
    private static string NewPhone()
    {
        var value = Interlocked.Increment(ref _phoneCounter) % 1_000_000_000;
        return "+380" + value.ToString("D9");
    }

    private static string NewTag() => Guid.NewGuid().ToString("N")[..12];
}
