namespace ERP.Gateway.Configuration;

/// <summary>
/// Stage 32 Крок 1: YARP silently treats an unknown AuthorizationPolicy or
/// RateLimiterPolicy name as "no policy", so a typo in a route would fail
/// open. Validate every configured route against the policy names the gateway
/// actually registers at startup. <c>Anonymous</c> is YARP's reserved route
/// value (not a registered policy) that intentionally allows anonymous calls
/// on the auth endpoints.
/// </summary>
public static class GatewayConfigurationValidator
{
    public static readonly IReadOnlySet<string> KnownAuthorizationPolicies =
        new HashSet<string>(StringComparer.Ordinal)
        {
            GatewayPolicies.Anonymous,
            GatewayPolicies.Authenticated,
            GatewayPolicies.InventoryWarehouses,
            GatewayPolicies.InventoryStocks,
        };

    public static readonly IReadOnlySet<string> RegisteredRateLimiterPolicies =
        new HashSet<string>(StringComparer.Ordinal)
        {
            GatewayPolicies.RateLimitApi,
            GatewayPolicies.RateLimitOrdersPost,
            GatewayPolicies.RateLimitAuth,
        };

    public static void ValidateRoutePolicies(IConfiguration configuration)
    {
        foreach (var route in configuration.GetSection("ReverseProxy:Routes").GetChildren())
        {
            var authorizationPolicy = route["AuthorizationPolicy"];
            if (string.IsNullOrWhiteSpace(authorizationPolicy)
                || !KnownAuthorizationPolicies.Contains(authorizationPolicy))
            {
                throw new InvalidOperationException(
                    $"YARP route '{route.Path}' references unregistered AuthorizationPolicy " +
                    $"'{authorizationPolicy ?? "(null)"}'.");
            }

            var rateLimiterPolicy = route["RateLimiterPolicy"];
            if (string.IsNullOrWhiteSpace(rateLimiterPolicy)
                || !RegisteredRateLimiterPolicies.Contains(rateLimiterPolicy))
            {
                throw new InvalidOperationException(
                    $"YARP route '{route.Path}' references unregistered RateLimiterPolicy " +
                    $"'{rateLimiterPolicy ?? "(null)"}'.");
            }
        }
    }
}
