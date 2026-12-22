using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.RabbitMq;

namespace ERP.IntegrationTests;

/// <summary>
/// Stage 30 Крок 7: the broker half of /health/ready. A dedicated broker
/// container (the shared fixture broker serves the other classes) is stopped
/// and restarted around the probes: the host boots while the broker is up, so
/// the unhealthy verdict comes from the probe-time connection — never from a
/// host that failed to start against a dead broker. Testcontainers reassigns
/// the random host ports on the restart, so the factory is rebuilt against
/// the new endpoint for the healthy phase.
/// </summary>
[Collection("integration")]
public class MessagingHealthTests : IAsyncLifetime
{
    private const string QueuePrefix = "health-tests";

    private readonly TestFixture _fixture;

    private readonly RabbitMqContainer _broker = new RabbitMqBuilder(TestFixture.RabbitMqImage)
        .WithUsername(TestFixture.RabbitMqTestUsername)
        .WithPassword(TestFixture.RabbitMqTestPassword)
        // Same binding as the fixture broker: AMQP is mapped by default, the
        // management port needs the (port, assignRandomHostPort) overload.
        .WithPortBinding(15672, assignRandomHostPort: true)
        .Build();

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;
    private string _token = null!;

    public MessagingHealthTests(TestFixture fixture) => _fixture = fixture;

    public async Task InitializeAsync()
    {
        await _broker.StartAsync();

        _factory = MessagingTestSupport.CreateBrokerFactory(
            _fixture, QueuePrefix,
            _broker.Hostname,
            _broker.GetMappedPublicPort(5672),
            _broker.GetMappedPublicPort(15672));

        // The token comes from the shared fixture: same database and JWT
        // settings, so it is valid against this factory's host too.
        _token = await _fixture.LoginAsManagerAsync();
        _client = _factory.CreateClient();
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _token);

        // Warm-up: the host boots (and the bus declares its topology) while
        // the broker is up — the healthy baseline for the restart cycle.
        var warmup = await _client.GetAsync("/health/ready");
        warmup.EnsureSuccessStatusCode();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        await _broker.DisposeAsync();
    }

    [Fact]
    public async Task Readiness_TurnsUnhealthyWithTheBrokerDown_AndHealthyAfterRestart()
    {
        // Broker down → the probe's fresh AMQP connection is refused → the
        // rabbitmq entry is Unhealthy and the overall verdict is Unhealthy (503).
        // (Per-entry status is the HealthStatus name, not the Management UI's
        // Down/Up vocabulary.)
        await _broker.StopAsync();

        using (var down = await ProbeAsync())
        {
            Assert.Equal("Unhealthy", down.RootElement.GetProperty("status").GetString());
            Assert.Equal("Unhealthy",
                down.RootElement.GetProperty("entries").GetProperty("rabbitmq")
                    .GetProperty("status").GetString());
        }

        // Broker back up → healthy again. The factory's config is frozen at
        // creation and Testcontainers reassigned the random host ports on the
        // restart, so it is rebuilt against the new endpoint.
        await _broker.StartAsync();

        _client.Dispose();
        await _factory.DisposeAsync();

        _factory = MessagingTestSupport.CreateBrokerFactory(
            _fixture, QueuePrefix,
            _broker.Hostname,
            _broker.GetMappedPublicPort(5672),
            _broker.GetMappedPublicPort(15672));
        _client = _factory.CreateClient();
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _token);

        // RabbitMQ needs a few seconds to boot after the restart; poll instead
        // of sleeping a fixed delay.
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(60);
        var lastStatus = string.Empty;
        while (DateTime.UtcNow < deadline)
        {
            using var report = await ProbeAsync();
            lastStatus = report.RootElement.GetProperty("status").GetString() ?? string.Empty;
            if (lastStatus == "Healthy")
                break;
            await Task.Delay(500);
        }

        Assert.Equal("Healthy", lastStatus);

        using var up = await ProbeAsync();
        Assert.Equal("Healthy", up.RootElement.GetProperty("status").GetString());
        Assert.Equal("Healthy",
            up.RootElement.GetProperty("entries").GetProperty("rabbitmq")
                .GetProperty("status").GetString());
    }

    /// <summary>
    /// /health/ready answers 503 for an unhealthy verdict — the JSON report
    /// still describes it, so the status code is never thrown away.
    /// </summary>
    private async Task<JsonDocument> ProbeAsync()
    {
        var response = await _client.GetAsync("/health/ready");
        var json = await response.Content.ReadAsStringAsync();
        return JsonDocument.Parse(json);
    }
}
