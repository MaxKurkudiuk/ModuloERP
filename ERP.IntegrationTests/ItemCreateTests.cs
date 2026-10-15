using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Core.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

[Collection("integration")]
public class ItemCreateTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task CreateItem_ValidData_Returns201AndStoresRow()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var code = $"SKU-NEW-{Guid.NewGuid():N}";

        var response = await client.PostAsJsonAsync("/api/items", new
        {
            code,
            name = "New test item",
            basePrice = 250.5m,
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(code, body.GetProperty("code").GetString());

        using var scope = _fixture.Factory.Services.CreateScope();
        var stored = await scope.ServiceProvider.GetRequiredService<CoreDbContext>().Items
            .SingleAsync(i => i.Code == code);
        Assert.Equal("New test item", stored.Name);
        Assert.Equal(250.5m, stored.BasePrice);
    }

    [Fact]
    public async Task CreateItem_DuplicateCode_Returns400()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var code = $"SKU-DUP-{Guid.NewGuid():N}";
        var first = await client.PostAsJsonAsync("/api/items", new
        {
            code,
            name = "First item",
            basePrice = 10m,
        });
        first.EnsureSuccessStatusCode();

        var second = await client.PostAsJsonAsync("/api/items", new
        {
            code,
            name = "Second item",
            basePrice = 20m,
        });

        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
        var body = await second.Content.ReadAsStringAsync();
        Assert.Contains("Товар з таким артикулом уже існує", body);
    }

    [Theory]
    [InlineData("", "Valid name", 10)] // empty code
    [InlineData("SKU-X", "ab", 10)] // name too short
    [InlineData("SKU-X", "Valid name", -5)] // negative price
    public async Task CreateItem_InvalidData_Returns400(string code, string name, decimal price)
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await client.PostAsJsonAsync("/api/items", new
        {
            code = string.IsNullOrEmpty(code) ? code : $"{code}-{Guid.NewGuid():N}",
            name,
            basePrice = price,
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateItem_Anonymous_Returns401()
    {
        var client = _fixture.Client;
        client.DefaultRequestHeaders.Authorization = null;

        var response = await client.PostAsJsonAsync("/api/items", new
        {
            code = $"SKU-ANON-{Guid.NewGuid():N}",
            name = "Anon item",
            basePrice = 10m,
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
