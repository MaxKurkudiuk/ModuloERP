namespace ERP.Messaging.Options;

/// <summary>
/// Transport settings for the integration bus (Stage 30, Крок 3), bound from
/// the <c>RabbitMq</c> section in <c>appsettings.json</c> (the section landed
/// with the Крок 1 infrastructure). Connection details and transport tuning
/// live here; the bus behaviour switch lives in <see cref="MessagingOptions"/>
/// — every knob has exactly one home.
/// </summary>
public class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";

    /// <summary>Broker hostname.</summary>
    public string Host { get; set; } = "localhost";

    /// <summary>AMQP port.</summary>
    public int Port { get; set; } = 5672;

    /// <summary>Virtual host the bus connects to.</summary>
    public string VirtualHost { get; set; } = "/";

    /// <summary>
    /// Queue-name namespace prefix (<c>{serviceName}-{consumer}</c>), Stage 30
    /// Крок 7: the kebab-case endpoint formatter joins it with the consumer
    /// name. Defaults to the compose service name; integration tests override
    /// it per test class so parallel classes never share a queue.
    /// </summary>
    public string ServiceName { get; set; } = "erp-api";

    /// <summary>AMQP username.</summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>
    /// AMQP password; the dev default comes from the RabbitMq user secret
    /// (synced with the compose <c>RABBITMQ_PASSWORD</c> fallback).
    /// </summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>
    /// Management plugin HTTP port (15672 by default) — the read source for the
    /// Stage 30 Крок 7 admin queue/DLQ endpoints. The Management API
    /// authenticates with the same AMQP credentials (<see cref="Username"/> /
    /// <see cref="Password"/>); the base URL is <c>http://{Host}:{port}</c>.
    /// </summary>
    public int ManagementPort { get; set; } = 15672;

    /// <summary>Number of unacked messages per consumer.</summary>
    public int PrefetchCount { get; set; } = 16;

    /// <summary>
    /// Retry schedule in milliseconds — one entry per retry attempt (Stage 30
    /// Крок 7). The default runs three fast "immediate" retries (100/300/500 ms)
    /// then five exponential-backoff retries (1 s doubling to 16 s); once the
    /// schedule is exhausted the message moves to the <c>_error</c> queue.
    /// MassTransit's <c>IRetryConfigurator</c> exposes a single policy slot
    /// (each <c>Immediate</c>/<c>Exponential</c>/<c>Intervals</c> call replaces
    /// it — verified against v8.5.13), so both phases are expressed as one
    /// <c>Intervals</c> array rather than two competing configurator calls.
    /// </summary>
    public int[] RetryIntervalsMs { get; set; } = [100, 300, 500, 1000, 2000, 4000, 8000, 16000];

    /// <summary>Circuit-breaker fault-counting window, in seconds.</summary>
    public int CircuitBreakerTrackingPeriodSeconds { get; set; } = 10;

    /// <summary>
    /// Minimum attempts inside the tracking window before the trip percentage
    /// is evaluated, so a tiny sample cannot open the breaker.
    /// </summary>
    public int CircuitBreakerActiveThreshold { get; set; } = 10;

    /// <summary>
    /// Fault percentage (0–100) within the tracking window that trips the
    /// breaker. This is a cascade guard, not the primary DLQ path — the retry
    /// schedule above is what moves a poisoned message to <c>_error</c>.
    /// </summary>
    public int CircuitBreakerTripThreshold { get; set; } = 50;

    /// <summary>How long the breaker stays open before testing traffic (seconds).</summary>
    public int CircuitBreakerResetIntervalSeconds { get; set; } = 30;

    /// <summary>
    /// Per-message consume timeout in seconds; a handler that overruns it is
    /// faulted into the retry / <c>_error</c> path instead of stalling the bus.
    /// </summary>
    public int ConsumerTimeoutSeconds { get; set; } = 30;

    /// <summary>
    /// Kill switch: <c>false</c> forces the InProcess behaviour regardless of
    /// <see cref="MessagingOptions.Mode"/>, so environments without a broker
    /// (and the integration tests) keep the MediatR-only flow.
    /// </summary>
    public bool Enabled { get; set; } = true;
}
