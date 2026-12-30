using Yarp.ReverseProxy.Configuration;

namespace ERP.Gateway.Configuration;

/// <summary>
/// Stage 32 Крок 1: rollback switch <c>Gateway:Routes:inventory:Enabled</c>.
/// When the flag is <c>false</c> every Inventory route (both the
/// <c>/api/v1/...</c> canonical routes and the <c>/api/...</c> aliases) is
/// re-pointed at the <c>monolith</c> cluster — which still hosts the Inventory
/// controllers during the transition period — so the rollback needs no
/// rebuild. YARP re-runs this filter whenever the configuration reloads: in
/// host dev the reloadable appsettings file flips the route live; an env
/// override (compose) is not reloadable and takes effect on process restart.
/// JWT/CORS/rate-limit policies are untouched by the flag.
/// </summary>
public sealed class InventoryRouteRollbackFilter(
    IConfiguration configuration,
    ILogger<InventoryRouteRollbackFilter> logger) : IProxyConfigFilter
{
    public static string? ResolveClusterId(string? clusterId, bool inventoryRoutesEnabled) =>
        !inventoryRoutesEnabled
        && string.Equals(clusterId, GatewayPolicies.InventoryCluster, StringComparison.Ordinal)
            ? GatewayPolicies.MonolithCluster
            : clusterId;

    public ValueTask<ClusterConfig> ConfigureClusterAsync(
        ClusterConfig cluster,
        CancellationToken cancel) => ValueTask.FromResult(cluster);

    public ValueTask<RouteConfig> ConfigureRouteAsync(
        RouteConfig route,
        ClusterConfig? cluster,
        CancellationToken cancel)
    {
        if (!string.Equals(route.ClusterId, GatewayPolicies.InventoryCluster, StringComparison.Ordinal))
        {
            return ValueTask.FromResult(route);
        }

        if (configuration.GetValue(GatewayPolicies.InventoryEnabledKey, true))
        {
            return ValueTask.FromResult(route);
        }

        var targetCluster = ResolveClusterId(route.ClusterId, inventoryRoutesEnabled: false)!;
        logger.LogWarning(
            "Gateway rollback active ({Flag}=false): route {RouteId} is routed to the {Cluster} cluster.",
            GatewayPolicies.InventoryEnabledKey,
            route.RouteId,
            targetCluster);

        return ValueTask.FromResult(route with { ClusterId = targetCluster });
    }
}
