using System.Net;
using System.Net.Http.Headers;

namespace ERP.IntegrationTests;

// Stage 29 step 2: the /metrics scraping endpoint. Anonymous by decision —
// the Prometheus scraper cannot authenticate and the metrics carry no
// secrets. The runtime families (CPU/memory/GC via the default Meters and
// EventCounter integrations) publish on their own interval, so the test
// asserts the deterministic HTTP families instead; runtime coverage was
// verified against the running API.
[Collection("integration")]
public class MetricsTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task Metrics_Anonymous_ReturnsPrometheusText()
    {
        var client = _fixture.Client;
        client.DefaultRequestHeaders.Authorization = null;

        // Generate a request first so the HTTP metric families are populated
        // no matter which tests ran before this one. The 401 still records
        // the method/status labels.
        await client.GetAsync("/health");

        var response = await client.GetAsync("/metrics");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/plain", response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadAsStringAsync();
        Assert.False(string.IsNullOrWhiteSpace(body));
        Assert.Contains("http_requests_received_total", body);
        Assert.Contains("http_requests_in_progress", body);
        Assert.Contains("http_request_duration_seconds", body);
    }
}
