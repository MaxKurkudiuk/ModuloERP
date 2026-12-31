using ERP.Gateway.Configuration;
using Microsoft.Extensions.Configuration;

namespace ERP.Gateway.Tests;

/// <summary>
/// Startup validation: a route pointing at an unregistered policy name would
/// fail open in YARP, so the gateway rejects it before starting.
/// </summary>
public class GatewayConfigurationTests
{
    private static IConfiguration ConfigWithRoute(
        string authorizationPolicy = GatewayPolicies.Authenticated,
        string rateLimiterPolicy = GatewayPolicies.RateLimitApi) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ReverseProxy:Routes:test:AuthorizationPolicy"] = authorizationPolicy,
                ["ReverseProxy:Routes:test:RateLimiterPolicy"] = rateLimiterPolicy,
            })
            .Build();

    [Fact]
    public void Validator_AcceptsRegisteredPolicies()
    {
        var configuration = ConfigWithRoute();

        GatewayConfigurationValidator.ValidateRoutePolicies(configuration);
    }

    [Fact]
    public void Validator_RejectsUnknownAuthorizationPolicy()
    {
        var configuration = ConfigWithRoute(authorizationPolicy: "AnonymousTypo");

        var exception = Assert.Throws<InvalidOperationException>(
            () => GatewayConfigurationValidator.ValidateRoutePolicies(configuration));
        Assert.Contains("test", exception.Message);
        Assert.Contains("AnonymousTypo", exception.Message);
    }

    [Fact]
    public void Validator_RejectsMissingAuthorizationPolicy()
    {
        var configuration = ConfigWithRoute(authorizationPolicy: string.Empty);

        var exception = Assert.Throws<InvalidOperationException>(
            () => GatewayConfigurationValidator.ValidateRoutePolicies(configuration));
        Assert.Contains("AuthorizationPolicy", exception.Message);
    }

    [Fact]
    public void Validator_RejectsUnknownRateLimiterPolicy()
    {
        var configuration = ConfigWithRoute(rateLimiterPolicy: "api-typo");

        var exception = Assert.Throws<InvalidOperationException>(
            () => GatewayConfigurationValidator.ValidateRoutePolicies(configuration));
        Assert.Contains("api-typo", exception.Message);
    }
}
