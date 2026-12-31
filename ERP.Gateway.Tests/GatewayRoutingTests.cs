using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ERP.Gateway.Tests;

/// <summary>
/// Stage 32 Крок 1 routing contract: Inventory paths (both /api/... and
/// /api/v1/... aliases) go to the inventory cluster with the v1 prefix
/// rewritten; everything else under /api goes to the monolith; paths outside
/// /api are not proxied; a dead downstream yields a Ukrainian 502
/// ProblemDetails; the rollback flag re-points Inventory routes at the
/// monolith; X-Correlation-Id is generated, forwarded and echoed.
/// </summary>
public class GatewayRoutingTests
{
    private static HttpRequestMessage Request(
        HttpMethod method,
        string path,
        string? token = null,
        string? correlationId = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (correlationId is not null)
        {
            request.Headers.TryAddWithoutValidation("X-Correlation-Id", correlationId);
        }

        return request;
    }

    private static Task<HttpResponseMessage> GetAsync(
        GatewayTestEnvironment env,
        string path,
        string? token = null) =>
        env.Client.SendAsync(Request(HttpMethod.Get, path, token ?? TestTokens.Create("Admin")));

    [Theory]
    [InlineData("/api/warehouses", "/api/warehouses")]
    [InlineData("/api/stocks/7", "/api/stocks/7")]
    [InlineData("/api/stocks/movements/export?format=csv", "/api/stocks/movements/export", "?format=csv")]
    [InlineData("/api/v1/warehouses", "/api/warehouses")]
    [InlineData("/api/v1/stocks/movements", "/api/stocks/movements")]
    public async Task InventoryRoutes_RouteToInventory_AndRewriteV1Paths(
        string requestPath,
        string expectedDownstreamPath,
        string? expectedQuery = null)
    {
        await using var env = await GatewayTestEnvironment.CreateAsync();

        var response = await GetAsync(env, requestPath);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.ReadJsonAsync();
        Assert.Equal("inventory", body.GetProperty("service").GetString());
        Assert.Equal(expectedDownstreamPath, body.GetProperty("path").GetString());
        if (expectedQuery is not null)
        {
            Assert.Equal(expectedQuery, body.GetProperty("query").GetString());
        }

        Assert.Empty(env.Monolith.Requests);
        var forwarded = Assert.Single(env.Inventory.Requests);
        Assert.Equal(expectedDownstreamPath, forwarded.Path);
        Assert.StartsWith("Bearer ", forwarded.Authorization);
    }

    [Theory]
    [InlineData("/api/orders")]
    [InlineData("/api/v1/orders")]
    [InlineData("/api/analytics/summary")]
    [InlineData("/api/v1/finance/invoices")]
    [InlineData("/api/unknown/route")]
    public async Task MonolithRoutes_RouteToMonolith_WithPathPreserved(string requestPath)
    {
        await using var env = await GatewayTestEnvironment.CreateAsync();

        var response = await GetAsync(env, requestPath);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.ReadJsonAsync();
        Assert.Equal("monolith", body.GetProperty("service").GetString());
        Assert.Equal(requestPath, body.GetProperty("path").GetString());
        Assert.Empty(env.Inventory.Requests);
        Assert.Single(env.Monolith.Requests);
    }

    [Theory]
    [InlineData("/api/auth/login")]
    [InlineData("/api/v1/auth/login")]
    public async Task AuthRoutes_AreAnonymous_AndReachMonolith(string requestPath)
    {
        await using var env = await GatewayTestEnvironment.CreateAsync();

        var content = new StringContent("{}", Encoding.UTF8, "application/json");
        var response = await env.Client.PostAsync(requestPath, content);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.ReadJsonAsync();
        Assert.Equal("monolith", body.GetProperty("service").GetString());
        Assert.Equal(requestPath, body.GetProperty("path").GetString());
        Assert.Equal("POST", body.GetProperty("method").GetString());
        Assert.Single(env.Monolith.Requests);
        Assert.Empty(env.Inventory.Requests);
    }

    [Fact]
    public async Task UnknownPathOutsideApi_Returns404_AndIsNotProxied()
    {
        await using var env = await GatewayTestEnvironment.CreateAsync();

        var response = await GetAsync(env, "/not-api/anything");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(env.Monolith.Requests);
        Assert.Empty(env.Inventory.Requests);
    }

    [Fact]
    public async Task UnavailableInventory_Returns502_WithUkrainianProblemDetails()
    {
        await using var env = await GatewayTestEnvironment.CreateAsync(startInventory: false);

        var response = await GetAsync(env, "/api/warehouses");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.ReadJsonAsync();
        Assert.Equal(502, body.GetProperty("status").GetInt32());
        Assert.Equal("Сервіс недоступний.", body.GetProperty("title").GetString());
        Assert.Equal(
            "Не вдалося з'єднатися із сервісом, що обслуговує запит. Спробуйте пізніше.",
            body.GetProperty("detail").GetString());
        Assert.True(response.Headers.Contains("X-Correlation-Id"));
        Assert.Empty(env.Monolith.Requests);
    }

    [Fact]
    public async Task RollbackFlag_RePointsInventoryRoutesToMonolith()
    {
        await using var env = await GatewayTestEnvironment.CreateAsync(new Dictionary<string, string?>
        {
            ["Gateway:Routes:inventory:Enabled"] = "false",
        });

        var workerToken = TestTokens.Create("WarehouseWorker");
        var warehouses = await GetAsync(env, "/api/warehouses");
        var stocksV1 = await GetAsync(env, "/api/v1/stocks/9", workerToken);

        Assert.Equal(HttpStatusCode.OK, warehouses.StatusCode);
        Assert.Equal(HttpStatusCode.OK, stocksV1.StatusCode);
        Assert.Empty(env.Inventory.Requests);

        var requests = env.Monolith.Requests.ToArray();
        Assert.Equal(2, requests.Length);
        Assert.Equal("/api/warehouses", requests[0].Path);
        Assert.Equal("/api/stocks/9", requests[1].Path);
    }

    [Fact]
    public async Task RollbackFlag_ReloadsLive_WithoutRestart()
    {
        var provider = new ReloadableConfigurationProvider();
        var source = new ReloadableConfigurationSource(provider);
        await using var env = await GatewayTestEnvironment.CreateAsync(
            startInventory: true,
            additionalConfigurationSource: source);

        var before = await GetAsync(env, "/api/warehouses");
        Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        Assert.Equal("inventory", (await before.ReadJsonAsync()).GetProperty("service").GetString());

        provider.SetValue("Gateway:Routes:inventory:Enabled", "false");

        // YARP reloads asynchronously after the config change token fires.
        var deadline = DateTime.UtcNow.AddSeconds(10);
        JsonElement? body = null;
        while (DateTime.UtcNow < deadline)
        {
            var after = await GetAsync(env, "/api/warehouses");
            if (after.StatusCode == HttpStatusCode.OK)
            {
                body = await after.ReadJsonAsync();
                if (body.Value.GetProperty("service").GetString() == "monolith")
                {
                    break;
                }
            }

            await Task.Delay(100);
        }

        Assert.NotNull(body);
        Assert.Equal("monolith", body.Value.GetProperty("service").GetString());
        var monolithRequest = Assert.Single(env.Monolith.Requests);
        Assert.Equal("/api/warehouses", monolithRequest.Path);

        provider.SetValue("Gateway:Routes:inventory:Enabled", "true");

        deadline = DateTime.UtcNow.AddSeconds(10);
        string? serviceAfterRestore = null;
        while (DateTime.UtcNow < deadline)
        {
            var restored = await GetAsync(env, "/api/warehouses");
            if (restored.StatusCode == HttpStatusCode.OK)
            {
                serviceAfterRestore = (await restored.ReadJsonAsync()).GetProperty("service").GetString();
                if (serviceAfterRestore == "inventory")
                {
                    break;
                }
            }

            await Task.Delay(100);
        }

        Assert.Equal("inventory", serviceAfterRestore);
    }

    [Fact]
    public async Task SpoofedForwardedHeaders_AreReplaced_WithGatewayConnectionValues()
    {
        await using var env = await GatewayTestEnvironment.CreateAsync();
        var request = Request(HttpMethod.Get, "/api/orders", TestTokens.Create("Admin"));
        request.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.7");
        request.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
        request.Headers.TryAddWithoutValidation("X-Forwarded-Host", "evil.example");
        request.Headers.TryAddWithoutValidation("X-Forwarded-Prefix", "/evil");

        var response = await env.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var forwarded = Assert.Single(env.Monolith.Requests);
        Assert.DoesNotContain("203.0.113.7", forwarded.ForwardedFor);
        Assert.Equal("http", forwarded.ForwardedProto);
        Assert.Equal("localhost", forwarded.ForwardedHost);
    }

    [Fact]
    public async Task ForwardedHeaders_EnabledWithAllowlist_HostStartsAndSpoofIsStillSanitized()
    {
        // Stage 32 Крок 5: the compose wiring (Enabled=true + KnownNetworks)
        // must start cleanly with the middleware wired. The TestServer peer
        // (127.0.0.1) is in the allowlist, so it acts as the trusted nginx:
        // ForwardLimit=1 consumes only the RIGHTMOST XFF entry — the one the
        // trusted proxy appended — so a client-spoofed leftmost entry must
        // never reach downstream, while the appended real client does.
        await using var env = await GatewayTestEnvironment.CreateAsync(new Dictionary<string, string?>
        {
            ["ForwardedHeaders:Enabled"] = "true",
            ["ForwardedHeaders:KnownProxies:0"] = "127.0.0.1",
        });

        var request = Request(HttpMethod.Get, "/api/orders", TestTokens.Create("Admin"));
        request.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.7, 198.51.100.9");

        var response = await env.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var forwarded = Assert.Single(env.Monolith.Requests);
        Assert.DoesNotContain("203.0.113.7", forwarded.ForwardedFor);
        Assert.Contains("198.51.100.9", forwarded.ForwardedFor);
    }

    [Fact]
    public async Task ForwardedHeaders_EnabledWithoutAllowlist_FailsFastAtStartup()
    {
        // Stage 32 Крок 5 (security review): trust without an explicit proxy
        // allowlist must throw while the host builds — not on the first request.
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await GatewayTestEnvironment.CreateAsync(new Dictionary<string, string?>
            {
                ["ForwardedHeaders:Enabled"] = "true",
            }));

        Assert.Contains("proxy allowlist", ex.Message);
    }

    [Fact]
    public async Task CorrelationId_IsGenerated_WhenAbsent()
    {
        await using var env = await GatewayTestEnvironment.CreateAsync();

        var response = await GetAsync(env, "/api/orders");

        Assert.True(response.Headers.TryGetValues("X-Correlation-Id", out var values));
        var generated = Assert.Single(values);
        Assert.True(Guid.TryParse(generated, out _));
        var forwarded = Assert.Single(env.Monolith.Requests);
        Assert.Equal(generated, forwarded.CorrelationId);
    }

    [Fact]
    public async Task CorrelationId_IsEchoedAndForwarded_WhenValid()
    {
        await using var env = await GatewayTestEnvironment.CreateAsync();

        var response = await env.Client.SendAsync(
            Request(HttpMethod.Get, "/api/orders", TestTokens.Create("Admin"), "client-corr_1.2"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("client-corr_1.2", response.Headers.GetValues("X-Correlation-Id").Single());
        var forwarded = Assert.Single(env.Monolith.Requests);
        Assert.Equal("client-corr_1.2", forwarded.CorrelationId);
    }

    [Theory]
    [InlineData("bad value!")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public async Task CorrelationId_IsReplaced_WhenInvalid(string invalidHeader)
    {
        await using var env = await GatewayTestEnvironment.CreateAsync();

        var response = await env.Client.SendAsync(
            Request(HttpMethod.Get, "/api/orders", TestTokens.Create("Admin"), invalidHeader));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var echoed = response.Headers.GetValues("X-Correlation-Id").Single();
        Assert.NotEqual(invalidHeader, echoed);
        Assert.Matches(new Regex("^[A-Za-z0-9._-]{1,128}$"), echoed);
        var forwarded = Assert.Single(env.Monolith.Requests);
        Assert.Equal(echoed, forwarded.CorrelationId);
    }
}
