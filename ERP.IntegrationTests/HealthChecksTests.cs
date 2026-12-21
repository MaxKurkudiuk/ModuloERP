using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ERP.IntegrationTests;

// Stage 29 step 1: health endpoints. All three are Admin/Manager-only
// (anonymous 401, WarehouseWorker 403) and Healthy while the shared test
// database is up. The plan's "database down -> Unhealthy" scenario is
// deliberately not covered: the shared fixture cannot mint a token without a
// live database (login needs the DB), and anonymous callers are rejected by
// the auth gate before any health check runs.
[Collection("integration")]
public class HealthChecksTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task Admin_HealthEndpoints_AreHealthy()
    {
        var client = _fixture.Client;
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await _fixture.LoginAsAdminAsync());

        // Overall: both the API self-check and the database check run.
        var overall = await GetHealthReportAsync(client, "/health");
        Assert.Equal("Healthy", overall.Status);
        Assert.Contains("api", overall.Entries.Keys);
        Assert.Contains("db", overall.Entries.Keys);

        // Readiness: the database check only, healthy while the container is up.
        var ready = await GetHealthReportAsync(client, "/health/ready");
        Assert.Equal("Healthy", ready.Status);

        // Liveness: no checks, healthy while the process answers.
        var live = await GetHealthReportAsync(client, "/health/live");
        Assert.Equal("Healthy", live.Status);
    }

    [Fact]
    public async Task Manager_HealthEndpoints_AreHealthy()
    {
        var client = _fixture.Client;
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await _fixture.LoginAsManagerAsync());

        Assert.Equal("Healthy", (await GetHealthReportAsync(client, "/health")).Status);
        Assert.Equal("Healthy", (await GetHealthReportAsync(client, "/health/ready")).Status);
    }

    [Fact]
    public async Task Anonymous_HealthEndpoints_Return401()
    {
        var client = _fixture.Client;
        client.DefaultRequestHeaders.Authorization = null;

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/health")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/health/ready")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/health/live")).StatusCode);
    }

    [Fact]
    public async Task WarehouseWorker_HealthEndpoints_Return403()
    {
        var client = _fixture.Client;
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await _fixture.LoginAsWarehouseWorkerAsync());

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/health")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/health/ready")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/health/live")).StatusCode);
    }

    private static async Task<HealthReportDto> GetHealthReportAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(path);
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync();
        // Property names are matched case-insensitively so the test does not
        // depend on the writer's casing.
        return JsonSerializer.Deserialize<HealthReportDto>(json,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    }

    private sealed class HealthReportDto
    {
        [JsonPropertyName("status")]
        public string Status { get; set; } = "";

        [JsonPropertyName("entries")]
        public Dictionary<string, CheckDto> Entries { get; set; } = new();

        public sealed class CheckDto
        {
            [JsonPropertyName("status")]
            public string Status { get; set; } = "";
        }
    }
}
