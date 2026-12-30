using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace ERP.Gateway.Tests;

/// <summary>
/// Stage 32 Крок 1 auth/cors/rate-limit contract at the gateway edge. Downstream
/// services validate the same token again (defense in depth); these tests also
/// assert that rejected requests never reach a downstream.
/// </summary>
public class GatewayAuthTests
{
    private static HttpRequestMessage Request(
        HttpMethod method,
        string path,
        string? token = null,
        string? origin = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (origin is not null)
        {
            request.Headers.TryAddWithoutValidation("Origin", origin);
        }

        return request;
    }

    private static async Task AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        string expectedTitle)
    {
        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.ReadJsonAsync();
        Assert.Equal((int)expectedStatus, body.GetProperty("status").GetInt32());
        Assert.Equal(expectedTitle, body.GetProperty("title").GetString());
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("detail").GetString()));
    }

    [Fact]
    public async Task NoToken_Returns401_AndNeverReachesDownstream()
    {
        await using var env = await GatewayTestEnvironment.CreateAsync();

        var response = await env.Client.SendAsync(Request(HttpMethod.Get, "/api/orders"));

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "Потрібна автентифікація.");
        Assert.Contains("Bearer", response.Headers.WwwAuthenticate.ToString());
        Assert.Empty(env.Monolith.Requests);
        Assert.Empty(env.Inventory.Requests);
    }

    [Fact]
    public async Task InvalidToken_Returns401_AndNeverReachesDownstream()
    {
        await using var env = await GatewayTestEnvironment.CreateAsync();

        var wrongKeyToken = TestTokens.Create("Admin", secret: "another_secret_0123456789abcdefghijklmnopqrstuvwxyz");
        var response = await env.Client.SendAsync(
            Request(HttpMethod.Get, "/api/stocks/1", wrongKeyToken));

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "Потрібна автентифікація.");
        Assert.Empty(env.Inventory.Requests);
        Assert.Empty(env.Monolith.Requests);
    }

    [Fact]
    public async Task ExpiredToken_Returns401_AndNeverReachesDownstream()
    {
        await using var env = await GatewayTestEnvironment.CreateAsync();

        var expiredToken = TestTokens.Create("Admin", expires: DateTime.UtcNow.AddMinutes(-10));
        var response = await env.Client.SendAsync(Request(HttpMethod.Get, "/api/orders", expiredToken));

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "Потрібна автентифікація.");
        Assert.Empty(env.Monolith.Requests);
    }

    [Fact]
    public async Task WarehouseWorker_CanAccessStocks_ButNotWarehouses()
    {
        await using var env = await GatewayTestEnvironment.CreateAsync();
        var workerToken = TestTokens.Create("WarehouseWorker");

        var stocks = await env.Client.SendAsync(Request(HttpMethod.Get, "/api/stocks/1", workerToken));
        var warehouses = await env.Client.SendAsync(Request(HttpMethod.Get, "/api/warehouses", workerToken));
        var warehousesV1 = await env.Client.SendAsync(Request(HttpMethod.Get, "/api/v1/warehouses", workerToken));

        Assert.Equal(HttpStatusCode.OK, stocks.StatusCode);
        Assert.Equal("inventory", (await stocks.ReadJsonAsync()).GetProperty("service").GetString());
        await AssertProblemAsync(warehouses, HttpStatusCode.Forbidden, "Доступ заборонено.");
        await AssertProblemAsync(warehousesV1, HttpStatusCode.Forbidden, "Доступ заборонено.");
        var inventoryRequest = Assert.Single(env.Inventory.Requests);
        Assert.Equal("/api/stocks/1", inventoryRequest.Path);
        Assert.Empty(env.Monolith.Requests);
    }

    [Fact]
    public async Task WrongIssuer_Returns401_AndNeverReachesDownstream()
    {
        await using var env = await GatewayTestEnvironment.CreateAsync();

        var token = TestTokens.Create("Admin", issuer: "SomeOtherIssuer");
        var response = await env.Client.SendAsync(Request(HttpMethod.Get, "/api/orders", token));

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "Потрібна автентифікація.");
        Assert.Empty(env.Monolith.Requests);
    }

    [Fact]
    public async Task WrongAudience_Returns401_AndNeverReachesDownstream()
    {
        await using var env = await GatewayTestEnvironment.CreateAsync();

        var token = TestTokens.Create("Admin", audience: "SomeOtherAudience");
        var response = await env.Client.SendAsync(Request(HttpMethod.Get, "/api/orders", token));

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "Потрібна автентифікація.");
        Assert.Empty(env.Monolith.Requests);
    }

    [Fact]
    public async Task AlgNoneToken_Returns401_AndNeverReachesDownstream()
    {
        await using var env = await GatewayTestEnvironment.CreateAsync();

        var response = await env.Client.SendAsync(
            Request(HttpMethod.Get, "/api/orders", TestTokens.CreateAlgNone()));

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "Потрібна автентифікація.");
        Assert.Empty(env.Monolith.Requests);
    }

    [Fact]
    public async Task TamperedSignature_Returns401_AndNeverReachesDownstream()
    {
        await using var env = await GatewayTestEnvironment.CreateAsync();

        var valid = TestTokens.Create("Admin");
        var last = valid[^1];
        var tampered = valid[..^1] + (last == 'A' ? 'B' : 'A');
        var response = await env.Client.SendAsync(Request(HttpMethod.Get, "/api/orders", tampered));

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "Потрібна автентифікація.");
        Assert.Empty(env.Monolith.Requests);
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("Manager")]
    public async Task AdminAndManager_CanAccessWarehousesAndStocks(string role)
    {
        await using var env = await GatewayTestEnvironment.CreateAsync();
        var token = TestTokens.Create(role);

        var warehouses = await env.Client.SendAsync(Request(HttpMethod.Get, "/api/warehouses", token));
        var stocks = await env.Client.SendAsync(Request(HttpMethod.Get, "/api/v1/stocks/2", token));

        Assert.Equal(HttpStatusCode.OK, warehouses.StatusCode);
        Assert.Equal(HttpStatusCode.OK, stocks.StatusCode);
        Assert.Equal(2, env.Inventory.Requests.Count);
    }

    [Fact]
    public async Task CorsPreflight_FromAngularDevOrigin_IsAllowed_WithoutAuthOrDownstream()
    {
        await using var env = await GatewayTestEnvironment.CreateAsync();

        var preflight = new HttpRequestMessage(HttpMethod.Options, "/api/orders");
        preflight.Headers.TryAddWithoutValidation("Origin", "http://localhost:4200");
        preflight.Headers.TryAddWithoutValidation("Access-Control-Request-Method", "POST");
        preflight.Headers.TryAddWithoutValidation("Access-Control-Request-Headers", "authorization,content-type");

        var response = await env.Client.SendAsync(preflight);

        Assert.True(
            response.StatusCode is HttpStatusCode.NoContent or HttpStatusCode.OK,
            $"Unexpected preflight status: {response.StatusCode}");
        Assert.Equal("http://localhost:4200", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Contains("POST", response.Headers.GetValues("Access-Control-Allow-Methods").Single());
        var allowedHeaders = response.Headers.GetValues("Access-Control-Allow-Headers").Single();
        Assert.Contains("authorization", allowedHeaders, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("content-type", allowedHeaders, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(env.Monolith.Requests);
    }

    [Fact]
    public async Task CorsActualRequest_AllowsOrigin_AndExposesCorrelationId()
    {
        await using var env = await GatewayTestEnvironment.CreateAsync();

        var response = await env.Client.SendAsync(
            Request(HttpMethod.Get, "/api/orders", TestTokens.Create("Admin"), "http://localhost:4200"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("http://localhost:4200", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Contains(
            "X-Correlation-Id",
            response.Headers.GetValues("Access-Control-Expose-Headers").Single(),
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RateLimit_Api_OverLimit_Returns429ProblemDetails()
    {
        await using var env = await GatewayTestEnvironment.CreateAsync(new Dictionary<string, string?>
        {
            ["Gateway:RateLimiting:Api:PermitLimit"] = "2",
            ["Gateway:RateLimiting:Api:WindowSeconds"] = "60",
        });
        var token = TestTokens.Create("Admin");

        var first = await env.Client.SendAsync(Request(HttpMethod.Get, "/api/orders", token));
        var second = await env.Client.SendAsync(Request(HttpMethod.Get, "/api/analytics/summary", token));
        var third = await env.Client.SendAsync(Request(HttpMethod.Get, "/api/orders", token));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        await AssertProblemAsync(third, HttpStatusCode.TooManyRequests, "Забагато запитів.");
        Assert.Equal(2, env.Monolith.Requests.Count);
    }

    [Fact]
    public async Task CorsActualRequest_DisallowedOrigin_GetsNoAllowOriginHeader()
    {
        await using var env = await GatewayTestEnvironment.CreateAsync();

        var response = await env.Client.SendAsync(
            Request(HttpMethod.Get, "/api/orders", TestTokens.Create("Admin"), "http://evil.example"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task RateLimit_Api_IsPartitionedPerAuthenticatedUser()
    {
        await using var env = await GatewayTestEnvironment.CreateAsync(new Dictionary<string, string?>
        {
            ["Gateway:RateLimiting:Api:PermitLimit"] = "2",
            ["Gateway:RateLimiting:Api:WindowSeconds"] = "60",
        });
        var firstUser = TestTokens.Create("Admin", subject: "101");
        var secondUser = TestTokens.Create("Admin", subject: "202");

        var first = await env.Client.SendAsync(Request(HttpMethod.Get, "/api/orders", firstUser));
        var second = await env.Client.SendAsync(Request(HttpMethod.Get, "/api/orders", firstUser));
        var third = await env.Client.SendAsync(Request(HttpMethod.Get, "/api/orders", firstUser));
        var otherUser = await env.Client.SendAsync(Request(HttpMethod.Get, "/api/orders", secondUser));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        await AssertProblemAsync(third, HttpStatusCode.TooManyRequests, "Забагато запитів.");
        Assert.Equal(HttpStatusCode.OK, otherUser.StatusCode);
        Assert.Equal(3, env.Monolith.Requests.Count);
    }

    [Fact]
    public async Task RateLimit_Auth_HasSeparateLimitForBothAuthRouteAliases()
    {
        await using var env = await GatewayTestEnvironment.CreateAsync(new Dictionary<string, string?>
        {
            ["Gateway:RateLimiting:Api:PermitLimit"] = "100",
            ["Gateway:RateLimiting:Auth:PermitLimit"] = "1",
            ["Gateway:RateLimiting:Auth:WindowSeconds"] = "60",
        });

        var first = await env.Client.PostAsync(
            "/api/auth/login",
            new StringContent("{}", Encoding.UTF8, "application/json"));
        var second = await env.Client.PostAsync(
            "/api/v1/auth/login",
            new StringContent("{}", Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        await AssertProblemAsync(second, HttpStatusCode.TooManyRequests, "Забагато запитів.");
        Assert.Single(env.Monolith.Requests);
    }

    [Fact]
    public async Task RateLimit_PostOrders_HasSeparateTighterLimit()
    {
        await using var env = await GatewayTestEnvironment.CreateAsync(new Dictionary<string, string?>
        {
            ["Gateway:RateLimiting:Api:PermitLimit"] = "100",
            ["Gateway:RateLimiting:Api:WindowSeconds"] = "60",
            ["Gateway:RateLimiting:OrdersPost:PermitLimit"] = "2",
            ["Gateway:RateLimiting:OrdersPost:WindowSeconds"] = "60",
        });
        var token = TestTokens.Create("Admin");

        async Task<HttpResponseMessage> PostOrderAsync(string path) =>
            await env.Client.SendAsync(new HttpRequestMessage(HttpMethod.Post, path)
            {
                Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) },
                Content = new StringContent("{}", Encoding.UTF8, "application/json"),
            });

        var first = await PostOrderAsync("/api/orders");
        var second = await PostOrderAsync("/api/orders");
        var third = await PostOrderAsync("/api/orders");
        var v1Third = await PostOrderAsync("/api/v1/orders");
        var read = await env.Client.SendAsync(Request(HttpMethod.Get, "/api/orders", token));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        await AssertProblemAsync(third, HttpStatusCode.TooManyRequests, "Забагато запитів.");
        await AssertProblemAsync(v1Third, HttpStatusCode.TooManyRequests, "Забагато запитів.");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal(3, env.Monolith.Requests.Count);
    }
}
