using System.Net.Sockets;
using ERP.Gateway.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Yarp.ReverseProxy.Configuration;

namespace ERP.Gateway.HealthChecks;

/// <summary>
/// Stage 32 Крок 1: readiness of every cluster currently referenced by the
/// active YARP routes. The check is a short TCP connect to each cluster
/// destination — it never calls the role-gated <c>/health/*</c> endpoints of
/// the downstream services. When the rollback switch re-points the Inventory
/// routes at the monolith, the unreferenced <c>inventory</c> cluster is no
/// longer checked. Any unreachable destination makes the report Unhealthy.
/// Results are cached briefly so an anonymous probe cannot trigger an
/// outbound connect on every request; the public description omits internal
/// host/port details (those stay in the server log).
/// </summary>
public sealed class ClusterDestinationsHealthCheck(
    IProxyConfigProvider proxyConfigProvider,
    IConfiguration configuration,
    ILogger<ClusterDestinationsHealthCheck> logger) : IHealthCheck
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(5);

    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private volatile CachedReport? _cached;
    private string? _lastFailureDescription;

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var cached = _cached;
        if (cached is not null && cached.ExpiresAt > DateTimeOffset.UtcNow)
        {
            return cached.Result;
        }

        await _refreshLock.WaitAsync(cancellationToken);
        try
        {
            cached = _cached;
            if (cached is not null && cached.ExpiresAt > DateTimeOffset.UtcNow)
            {
                return cached.Result;
            }

            var result = await ProbeAsync(context, cancellationToken);
            _cached = new CachedReport(result, DateTimeOffset.UtcNow.Add(CacheDuration));
            return result;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private async Task<HealthCheckResult> ProbeAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken)
    {
        var config = proxyConfigProvider.GetConfig();
        var clusters = config.Clusters.ToDictionary(c => c.ClusterId, StringComparer.Ordinal);
        var inventoryRoutesEnabled = configuration.GetValue(GatewayPolicies.InventoryEnabledKey, true);
        // The provider exposes the raw config; the rollback filter is applied
        // inside YARP's config manager, so reuse its remap rule here to avoid
        // probing a cluster that currently receives no traffic.
        var referencedClusterIds = config.Routes
            .Select(route => InventoryRouteRollbackFilter.ResolveClusterId(route.ClusterId, inventoryRoutesEnabled))
            .Where(id => !string.IsNullOrEmpty(id))
            .Select(id => id!)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var failures = new List<string>();
        var failedClusters = new HashSet<string>(StringComparer.Ordinal);
        var checkedDestinations = 0;

        foreach (var clusterId in referencedClusterIds)
        {
            if (!clusters.TryGetValue(clusterId, out var cluster) || cluster.Destinations is null)
            {
                failures.Add($"{clusterId}: кластер не налаштовано");
                failedClusters.Add(clusterId);
                continue;
            }

            foreach (var (destinationId, destination) in cluster.Destinations)
            {
                checkedDestinations++;
                if (!Uri.TryCreate(destination.Address, UriKind.Absolute, out var uri)
                    || string.IsNullOrWhiteSpace(uri.Host))
                {
                    failures.Add($"{clusterId}/{destinationId}: некоректна адреса");
                    failedClusters.Add(clusterId);
                    continue;
                }

                if (!await CanConnectAsync(uri.Host, uri.Port, cancellationToken))
                {
                    failures.Add($"{clusterId}/{destinationId} ({uri.Host}:{uri.Port})");
                    failedClusters.Add(clusterId);
                }
            }
        }

        if (failures.Count > 0)
        {
            var description = "Недоступні кластери: " + string.Join(", ", failedClusters.OrderBy(
                id => id,
                StringComparer.Ordinal));
            if (!string.Equals(_lastFailureDescription, description, StringComparison.Ordinal))
            {
                logger.LogWarning("Gateway readiness failed: {Details}", string.Join("; ", failures));
                _lastFailureDescription = description;
            }

            return new HealthCheckResult(context.Registration.FailureStatus, description);
        }

        if (_lastFailureDescription is not null)
        {
            logger.LogInformation("Gateway readiness recovered.");
            _lastFailureDescription = null;
        }

        return HealthCheckResult.Healthy(
            $"Кластери доступні ({referencedClusterIds.Length}, призначень: {checkedDestinations}).");
    }

    private static async Task<bool> CanConnectAsync(
        string host,
        int port,
        CancellationToken cancellationToken)
    {
        try
        {
            using var client = new TcpClient();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(ConnectTimeout);
            await client.ConnectAsync(host, port, timeout.Token);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException or TimeoutException or ArgumentException)
        {
            return false;
        }
    }

    private sealed record CachedReport(HealthCheckResult Result, DateTimeOffset ExpiresAt);
}
