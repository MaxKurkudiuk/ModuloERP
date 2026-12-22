using ERP.Messaging.Options;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace ERP.Messaging.HealthChecks;

/// <summary>
/// Broker readiness probe (Stage 30, Крок 3). Opens a short-lived AMQP
/// connection with the configured credentials, so <c>/health/ready</c> turns
/// unhealthy when RabbitMQ is unreachable — the stage's acceptance signal
/// ("stop RabbitMQ → /health/ready unhealthy"). MassTransit ships no built-in
/// health check (source-verified), so the probe talks to the broker directly
/// through the same RabbitMQ.Client the bus uses. Registered only when the
/// bus is enabled; the check name joins the readiness predicate in
/// <c>HealthChecksExtension</c>.
/// </summary>
public sealed class RabbitMqHealthCheck(IOptions<RabbitMqOptions> options) : IHealthCheck
{
    public const string CheckName = "rabbitmq";

    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(5);

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var cfg = options.Value;
        var endpoint = $"{cfg.Host}:{cfg.Port}{cfg.VirtualHost}";

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ProbeTimeout);

        try
        {
            var factory = new ConnectionFactory
            {
                HostName = cfg.Host,
                Port = (ushort)cfg.Port,
                VirtualHost = cfg.VirtualHost,
                UserName = cfg.Username,
                Password = cfg.Password,
                ClientProvidedName = "erp-api-health",
            };

            await using var connection = await factory.CreateConnectionAsync(timeout.Token);
            return HealthCheckResult.Healthy($"RabbitMQ доступний ({endpoint})");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The probe timeout fired (the caller did not cancel): report it as
            // unhealthy instead of letting the exception escape the runner.
            return HealthCheckResult.Unhealthy($"RabbitMQ недоступний — timeout після {ProbeTimeout.TotalSeconds}s ({endpoint})");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Caller shutdown: propagate like every other cooperative path.
            throw;
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy($"RabbitMQ недоступний ({endpoint}): {ex.Message}", ex);
        }
    }
}
