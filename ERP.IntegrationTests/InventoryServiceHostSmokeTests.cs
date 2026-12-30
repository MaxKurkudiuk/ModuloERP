extern alias inventorysvc;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace ERP.IntegrationTests;

/// <summary>
/// Stage 32 Крок 2 (test plan: regression/smoke): the extracted
/// <c>ERP.Services.Inventory</c> host boots under
/// <see cref="WebApplicationFactory{TEntryPoint}"/> on the shared fixture
/// infrastructure — the same Testcontainers PostgreSQL (the inventory schema
/// is already migrated by <see cref="TestFixture"/>) and the shared RabbitMQ
/// broker (the service mandates the bus: <c>ConfigureInventoryMessaging</c>
/// refuses <c>Messaging:Mode=InProcess</c>), with a unique
/// <c>RabbitMq:ServiceName</c> so its queues cannot collide with the
/// monolith's. The entry point is referenced through the <c>inventorysvc</c>
/// assembly alias because both hosts declare a global <c>Program</c>.
/// <para>
/// Smoke scope only — anonymous infrastructure endpoints and the role gates:
/// <c>/health/live</c> (200 + version/correlation headers), <c>/metrics</c>
/// (Prometheus text), <c>/health/ready</c> (db + broker probes), 401 without
/// a token and the Admin/Manager vs WarehouseWorker parity on
/// <c>/api/warehouses</c> vs <c>/api/stocks/*</c>. Business parity (statuses,
/// Ukrainian texts, DTOs) belongs to the moved suites, not here; no business
/// rows are written by this class.
/// </para>
/// </summary>
[Collection("integration")]
public class InventoryServiceHostSmokeTests(TestFixture fixture) : IAsyncLifetime
{
    private readonly TestFixture _fixture = fixture;

    // Fixed per-class queue prefix (the Крок 7 isolation convention): the
    // factories below are created per test, but the DECLAREs stay idempotent.
    private const string ServiceName = "erp-int-inventory-smoke";

    private WebApplicationFactory<inventorysvc::Program> _factory = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        _factory = new WebApplicationFactory<inventorysvc::Program>()
            .WithWebHostBuilder(builder =>
            {
                // Hermetic config — mirrors TestFixture (same container,
                // JWT settings); the service owns only the Inventory
                // connection string (ConnectionStrings:Inventory).
                builder.UseSetting("ConnectionStrings:Inventory", _fixture.ConnectionString);
                builder.UseSetting("DatabaseSettings:Password", TestFixture.TestDbPassword);
                builder.UseSetting("JwtSettings:Secret", "integration-test-secret-min-32-chars-000000");
                builder.UseSetting("JwtSettings:Issuer", "ModuloERP.API");
                builder.UseSetting("JwtSettings:Audience", "ModuloERP.Angular");

                // Inert catalog: the smoke endpoints never read items, but
                // the host guard requires a configured BaseUrl. Never point
                // at a real monolith (dev machine port 5100).
                builder.UseSetting("Catalog:BaseUrl", "http://127.0.0.1:9/");

                // The bus is mandatory for this service (no InProcess
                // fallback): the shared broker, fast retry schedule, unique
                // queue prefix (Крок 7 convention).
                builder.UseSetting("Messaging:Mode", "Broker");
                builder.UseSetting("RabbitMq:Enabled", "true");
                builder.UseSetting("RabbitMq:Host", _fixture.RabbitMqHost);
                builder.UseSetting("RabbitMq:Port", _fixture.RabbitMqAmqpPort.ToString());
                builder.UseSetting("RabbitMq:ManagementPort", _fixture.RabbitMqManagementPort.ToString());
                builder.UseSetting("RabbitMq:Username", TestFixture.RabbitMqTestUsername);
                builder.UseSetting("RabbitMq:Password", TestFixture.RabbitMqTestPassword);
                builder.UseSetting("RabbitMq:ServiceName", ServiceName);
                builder.UseSetting("RabbitMq:RetryIntervalsMs:0", "50");
                builder.UseSetting("RabbitMq:RetryIntervalsMs:1", "50");
                builder.UseSetting("RabbitMq:RetryIntervalsMs:2", "50");
            });

        _client = _factory.CreateClient();
    }

    public Task DisposeAsync()
    {
        _client.Dispose();
        return _factory.DisposeAsync().AsTask();
    }

    [Fact]
    public async Task HealthLive_Anonymous_Healthy_WithVersionAndCorrelationHeaders()
    {
        _client.DefaultRequestHeaders.Add("X-Correlation-Id", "smoke-corr-0001");

        var response = await _client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        // Liveness carries no dependencies (predicate excludes every check).
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Healthy", body.GetProperty("status").GetString());

        // The gateway/operators contract: version stamp + correlation echo.
        Assert.Equal("stage-32",
            response.Headers.GetValues("X-Service-Version").Single());
        Assert.Equal("smoke-corr-0001",
            response.Headers.GetValues("X-Correlation-Id").Single());
    }

    [Fact]
    public async Task Metrics_Anonymous_ExposesPrometheusText()
    {
        var response = await _client.GetAsync("/metrics");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        // The default collector registry always emits process metrics.
        Assert.Contains("process_start_time_seconds", body);
    }

    [Fact]
    public async Task HealthReady_ReportsDatabaseAndBrokerChecks()
    {
        var response = await _client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Healthy", body.GetProperty("status").GetString());

        // The readiness predicate keeps exactly the db + rabbitmq probes
        // (the custom "inventory" liveness check stays out of it).
        var entries = body.GetProperty("entries");
        Assert.True(entries.TryGetProperty("db", out var db), "missing db check");
        Assert.True(entries.TryGetProperty("rabbitmq", out var broker), "missing rabbitmq check");
        Assert.Equal("Healthy", db.GetProperty("status").GetString());
        Assert.Equal("Healthy", broker.GetProperty("status").GetString());
    }

    [Fact]
    public async Task ApiEndpoints_Anonymous_Return401()
    {
        var warehouses = await _client.GetAsync("/api/warehouses");
        var stocks = await _client.GetAsync("/api/stocks/movements");

        // JWT validation is defense in depth: the gateway already validated,
        // the service re-validates (same issuer/audience/secret as ERP.API).
        Assert.Equal(HttpStatusCode.Unauthorized, warehouses.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, stocks.StatusCode);
    }

    [Fact]
    public async Task ManagerToken_AcceptsMonolithIssuedJwt_ForWarehouses()
    {
        // The token is issued by the monolith (same JWT settings); the
        // service's re-validation must accept it — cutover parity.
        var token = await _fixture.LoginAsManagerAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/warehouses");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Array, body.ValueKind);
    }

    [Fact]
    public async Task WarehouseWorker_RoleParity_StocksAllowed_WarehousesForbidden()
    {
        // Mirrors the monolith controller gates: stocks Admin,Manager,
        // WarehouseWorker; warehouses Admin,Manager.
        var token = await _fixture.LoginAsWarehouseWorkerAsync();

        using var stocks = new HttpRequestMessage(HttpMethod.Get, "/api/stocks/movements");
        stocks.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var stocksResponse = await _client.SendAsync(stocks);
        Assert.Equal(HttpStatusCode.OK, stocksResponse.StatusCode);

        using var warehouses = new HttpRequestMessage(HttpMethod.Get, "/api/warehouses");
        warehouses.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var warehousesResponse = await _client.SendAsync(warehouses);
        Assert.Equal(HttpStatusCode.Forbidden, warehousesResponse.StatusCode);
    }
}