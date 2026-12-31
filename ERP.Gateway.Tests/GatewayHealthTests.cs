using System.Net;

namespace ERP.Gateway.Tests;

/// <summary>
/// Stage 32 Крок 1 operations contract: gateway health probes are anonymous
/// (unlike the ERP.API role-gated /health* endpoints), liveness has no
/// dependency, readiness checks cluster reachability, /metrics is exposed.
/// </summary>
public class GatewayHealthTests
{
    [Fact]
    public async Task Live_IsAnonymousHealthy()
    {
        await using var env = await GatewayTestEnvironment.CreateAsync(startInventory: false);

        var response = await env.Client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.ReadJsonAsync();
        Assert.Equal("Healthy", body.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Ready_IsHealthy_WhenReferencedClustersAreReachable()
    {
        await using var env = await GatewayTestEnvironment.CreateAsync();

        var response = await env.Client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.ReadJsonAsync();
        Assert.Equal("Healthy", body.GetProperty("status").GetString());
        Assert.Equal(
            "Healthy",
            body.GetProperty("entries").GetProperty("destinations").GetProperty("status").GetString());
    }

    [Fact]
    public async Task Ready_Is503_WhenInventoryClusterIsUnreachable()
    {
        await using var env = await GatewayTestEnvironment.CreateAsync(startInventory: false);

        var response = await env.Client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await response.ReadJsonAsync();
        Assert.Equal("Unhealthy", body.GetProperty("status").GetString());
        var entry = body.GetProperty("entries").GetProperty("destinations");
        Assert.Equal("Unhealthy", entry.GetProperty("status").GetString());
        // Public readiness must not leak internal host:port details.
        Assert.DoesNotContain("127.0.0.1", entry.GetProperty("description").GetString()!);
        Assert.DoesNotContain(":1", entry.GetProperty("description").GetString()!);
    }

    [Fact]
    public async Task Ready_IgnoresInventoryCluster_WhenRollbackIsActive()
    {
        await using var env = await GatewayTestEnvironment.CreateAsync(
            new Dictionary<string, string?> { ["Gateway:Routes:inventory:Enabled"] = "false" },
            startInventory: false);

        var response = await env.Client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.ReadJsonAsync();
        Assert.Equal("Healthy", body.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Ready_ResultIsCached_AcrossProbes_SoInventoryOutageInsideTtlIsNotReprobed()
    {
        await using var env = await GatewayTestEnvironment.CreateAsync();

        var first = await env.Client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        // Stop the downstream inside the 5s cache window: a fresh check
        // instance would probe and fail, the singleton cache still reports
        // the previous Healthy result.
        await env.StopInventoryAsync();

        var second = await env.Client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var body = await second.ReadJsonAsync();
        Assert.Equal("Healthy", body.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Metrics_IsAnonymous_AndExposesHttpMetrics()
    {
        await using var env = await GatewayTestEnvironment.CreateAsync();

        var response = await env.Client.GetAsync("/metrics");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.Contains("http_requests_received_total", text);
    }
}
