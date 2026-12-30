using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace ERP.Gateway.Tests;

/// <summary>
/// Starts fake inventory/monolith downstreams plus the gateway in-process
/// (WebApplicationFactory). Every test owns its own environment: a fresh
/// gateway host has a fresh rate limiter and isolated routes.
/// </summary>
internal sealed class GatewayTestEnvironment : IAsyncDisposable
{
    // Port 1 is reserved/almost certainly closed: a connect fails immediately
    // instead of relying on a TOCTOU "unused port" probe.
    private const string UnavailableDownstreamAddress = "http://127.0.0.1:1/";

    private FakeDownstream? _inventory;
    private FakeDownstream? _monolith;
    private WebApplicationFactory<Program>? _factory;
    private HttpClient? _client;

    public FakeDownstream Inventory => _inventory
        ?? throw new InvalidOperationException("The fake inventory downstream was not started for this environment.");

    public FakeDownstream Monolith => _monolith
        ?? throw new InvalidOperationException("The fake monolith downstream is not running.");

    public HttpClient Client => _client
        ?? throw new InvalidOperationException("The gateway test client is not running.");

    public static async Task<GatewayTestEnvironment> CreateAsync(
        IDictionary<string, string?>? settings = null,
        bool startInventory = true,
        IConfigurationSource? additionalConfigurationSource = null)
    {
        FakeDownstream? inventory = null;
        FakeDownstream? monolith = null;
        GatewayFactory? factory = null;
        HttpClient? client = null;

        try
        {
            if (startInventory)
            {
                inventory = await FakeDownstream.StartAsync("inventory");
            }

            monolith = await FakeDownstream.StartAsync("monolith");

            var values = new Dictionary<string, string?>
            {
                ["JwtSettings:Secret"] = TestTokens.Secret,
                ["JwtSettings:Issuer"] = TestTokens.Issuer,
                ["JwtSettings:Audience"] = TestTokens.Audience,
                ["ReverseProxy:Clusters:inventory:Destinations:d1:Address"] =
                    inventory?.Address ?? UnavailableDownstreamAddress,
                ["ReverseProxy:Clusters:monolith:Destinations:d1:Address"] = monolith.Address,
                // Keep the defaults from tripping unrelated routing tests.
                ["Gateway:RateLimiting:Api:PermitLimit"] = "1000",
                ["Gateway:RateLimiting:OrdersPost:PermitLimit"] = "1000",
                ["Gateway:RateLimiting:Auth:PermitLimit"] = "1000",
            };

            if (settings is not null)
            {
                foreach (var (key, value) in settings)
                {
                    values[key] = value;
                }
            }

            factory = new GatewayFactory(values, additionalConfigurationSource);
            client = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false,
            });

            return new GatewayTestEnvironment
            {
                _inventory = inventory,
                _monolith = monolith,
                _client = client,
                _factory = factory,
            };
        }
        catch
        {
            client?.Dispose();
            if (factory is not null)
            {
                await factory.DisposeAsync();
            }

            if (inventory is not null)
            {
                await inventory.DisposeAsync();
            }

            if (monolith is not null)
            {
                await monolith.DisposeAsync();
            }

            throw;
        }
    }

    /// <summary>Stops the fake inventory downstream mid-test (e.g. to prove a cached readiness result).</summary>
    public async Task StopInventoryAsync()
    {
        var inventory = _inventory;
        _inventory = null;
        if (inventory is not null)
        {
            await inventory.DisposeAsync();
        }
    }

    public async ValueTask DisposeAsync()
    {
        _client?.Dispose();
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        if (_inventory is not null)
        {
            await _inventory.DisposeAsync();
        }

        if (_monolith is not null)
        {
            await _monolith.DisposeAsync();
        }
    }

    private sealed class GatewayFactory(
        Dictionary<string, string?> settings,
        IConfigurationSource? additionalConfigurationSource) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureLogging(logging => logging.SetMinimumLevel(
                Microsoft.Extensions.Logging.LogLevel.Warning));
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(settings);
                if (additionalConfigurationSource is not null)
                {
                    config.Add(additionalConfigurationSource);
                }
            });
            foreach (var (key, value) in settings)
            {
                builder.UseSetting(key, value);
            }
        }
    }
}
