using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace ERP.IntegrationTests;

// Stage 21.2: interaction history - append-only timeline, newest first, author
// taken from the JWT, 404 for an unknown customer and the Admin/Manager write
// restriction. Reads stay open to every authenticated role.
[Collection("integration")]
public class CrmInteractionTests(TestFixture fixture)
{
    private static int _phoneCounter = Random.Shared.Next(200_000_000, 400_000_000);

    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task AddInteractions_ListNewestFirstWithJwtAuthor()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var customerId = await CreateCustomerAsync(client, $"Історія {tag}");

        var older = DateTime.UtcNow.AddDays(-2);
        var newer = DateTime.UtcNow.AddHours(-1);

        var first = await client.PostAsJsonAsync(
            $"/api/crm/customers/{customerId}/interactions",
            new { type = 0, subject = "Дзвінок", notes = "Обговорили ціни", occurredAt = older });
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        var second = await client.PostAsJsonAsync(
            $"/api/crm/customers/{customerId}/interactions",
            new { type = 3, subject = "Нотатка", occurredAt = newer });
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);

        var created = await second.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Нотатка", created.GetProperty("subject").GetString());
        Assert.Equal("Тест Менеджер", created.GetProperty("createdBy").GetString());

        var list = await client.GetFromJsonAsync<JsonElement>(
            $"/api/crm/customers/{customerId}/interactions");
        var rows = list.EnumerateArray().ToList();

        Assert.Equal(2, rows.Count);
        Assert.Equal("Нотатка", rows[0].GetProperty("subject").GetString());
        Assert.Equal("Дзвінок", rows[1].GetProperty("subject").GetString());
    }

    [Fact]
    public async Task Interactions_UnknownCustomer_Returns404()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var list = await client.GetAsync("/api/crm/customers/999999/interactions");
        Assert.Equal(HttpStatusCode.NotFound, list.StatusCode);

        var create = await client.PostAsJsonAsync(
            "/api/crm/customers/999999/interactions",
            new { type = 0, subject = "Дзвінок" });
        Assert.Equal(HttpStatusCode.NotFound, create.StatusCode);
    }

    [Fact]
    public async Task AddInteraction_RejectsEmptySubjectAndFutureDate()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var customerId = await CreateCustomerAsync(client, $"Валідація {NewTag()}");

        var emptySubject = await client.PostAsJsonAsync(
            $"/api/crm/customers/{customerId}/interactions",
            new { type = 0, subject = "   " });
        Assert.Equal(HttpStatusCode.BadRequest, emptySubject.StatusCode);

        var future = await client.PostAsJsonAsync(
            $"/api/crm/customers/{customerId}/interactions",
            new { type = 0, subject = "Майбутнє", occurredAt = DateTime.UtcNow.AddHours(2) });
        Assert.Equal(HttpStatusCode.BadRequest, future.StatusCode);

        var badType = await client.PostAsJsonAsync(
            $"/api/crm/customers/{customerId}/interactions",
            new { type = 99, subject = "Невідомий тип" });
        Assert.Equal(HttpStatusCode.BadRequest, badType.StatusCode);
    }

    [Fact]
    public async Task WorkerCanReadTimelineButCannotAdd()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var customerId = await CreateCustomerAsync(client, $"Ролі {NewTag()}");

        var token = await _fixture.LoginAsWarehouseWorkerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var read = await client.GetAsync($"/api/crm/customers/{customerId}/interactions");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);

        var write = await client.PostAsJsonAsync(
            $"/api/crm/customers/{customerId}/interactions",
            new { type = 0, subject = "Заборонено" });
        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
    }

    private async Task AuthenticateAsManagerAsync(HttpClient client)
    {
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    private async Task<int> CreateCustomerAsync(HttpClient client, string name)
    {
        var response = await client.PostAsJsonAsync("/api/crm/customers", new
        {
            name,
            phone = NewPhone(),
            email = (string?)null,
            address = "Київ, вул. Тестова 1",
            notes = (string?)null,
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();
    }

    // 9 random digits keep the +380XXXXXXXXX shape while staying unique per row.
    private static string NewPhone()
    {
        var value = Interlocked.Increment(ref _phoneCounter) % 1_000_000_000;
        return "+380" + value.ToString("D9");
    }

    private static string NewTag() => Guid.NewGuid().ToString("N")[..12];
}
