using ERP.Messaging.HealthChecks;
using ERP.Messaging.Options;
using MassTransit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.Messaging;

/// <summary>
/// Composition root for the integration bus (Stage 30, Крок 3). One call from
/// <c>Program.cs</c> wires MassTransit + RabbitMQ, the retry policy, the queue
/// naming convention and the broker readiness check. MassTransit 8.5.13 allows
/// a single <c>AddMassTransit</c> call per container (a second one throws
/// <c>ConfigurationException</c>, verified against the v8.5.13 tag), so every
/// later contribution composes inside this one call via the
/// <c>busRegistrations</c> parameter (Крок 4: per-context EF outbox
/// scaffolding; Крок 5: module consumer assemblies).
/// </summary>
public static class MessagingExtensions
{
    public static IServiceCollection AddErpMessaging(
        this IServiceCollection services, IConfiguration configuration,
        params Action<IBusRegistrationConfigurator>[] busRegistrations)
    {
        // Options are bound even when the bus stays off: Крок 6's publisher
        // switch reads Messaging:Mode without the bus being registered.
        services.Configure<RabbitMqOptions>(
            configuration.GetSection(RabbitMqOptions.SectionName));
        services.Configure<MessagingOptions>(
            configuration.GetSection(MessagingOptions.SectionName));

        var rabbitMq = configuration
            .GetSection(RabbitMqOptions.SectionName).Get<RabbitMqOptions>() ?? new();
        var messaging = configuration
            .GetSection(MessagingOptions.SectionName).Get<MessagingOptions>() ?? new();

        // Fail fast on a config typo: the unchecked (ushort) casts in the bus
        // and in the admin service would otherwise wrap silently (70000 → 4464),
        // and a degenerate retry schedule only fails mid-flight. The admin
        // service reads these options in every mode (InProcess included), so
        // the checks run before the bus-enabled early return below.
        if (rabbitMq.Port is < 1 or > 65535)
            throw new InvalidOperationException(
                $"Некоректний RabbitMq:Port = {rabbitMq.Port} — очікується діапазон 1–65535.");
        if (rabbitMq.ManagementPort is < 1 or > 65535)
            throw new InvalidOperationException(
                $"Некоректний RabbitMq:ManagementPort = {rabbitMq.ManagementPort} — очікується діапазон 1–65535.");
        if (rabbitMq.RetryIntervalsMs.Length == 0 || rabbitMq.RetryIntervalsMs.Any(ms => ms < 0))
            throw new InvalidOperationException(
                "Некоректний RabbitMq:RetryIntervalsMs — очікується непорожній масив невід'ємних затримок у мілісекундах.");

        // InProcess is the default and the emergency switch; RabbitMq:Enabled
        // is the kill switch on top of it. Both leave the MediatR-only flow
        // (and the integration tests) untouched.
        if (messaging.Mode == MessagingMode.InProcess || !rabbitMq.Enabled)
            return services;

        services.AddMassTransit(x =>
        {
            // SetEndpointNameFormatter (not the parameterless kebab-case
            // helper): the prefix token keeps queue names namespaced per
            // service ({service}-{consumer}); RabbitMq:ServiceName carries it
            // (Крок 7: tests override it per class for queue isolation).
            x.SetEndpointNameFormatter(new KebabCaseEndpointNameFormatter(rabbitMq.ServiceName));

            // Крок 4+ contributions (EF outbox per context, Крок 5 consumers)
            // compose inside this single call — MassTransit allows only one
            // AddMassTransit per container.
            foreach (var register in busRegistrations)
                register(x);

            x.UsingRabbitMq((ctx, cfg) =>
            {
                cfg.Host(rabbitMq.Host, (ushort)rabbitMq.Port, rabbitMq.VirtualHost, h =>
                {
                    h.Username(rabbitMq.Username);
                    h.Password(rabbitMq.Password);
                });

                cfg.PrefetchCount = rabbitMq.PrefetchCount;

                // Stage 30 Крок 7: one unified retry schedule. IRetryConfigurator
                // holds a single policy slot (each Immediate/Exponential/Intervals
                // call replaces it — verified against v8.5.13), so the plan's
                // immediate + exponential phases collapse into one Intervals array.
                // Exhausted retries move the message to the _error queue (the
                // default RabbitMQ error transport), never dropping it.
                cfg.UseMessageRetry(r => r.Intervals(
                    rabbitMq.RetryIntervalsMs
                        .Select(ms => TimeSpan.FromMilliseconds(ms))
                        .ToArray()));

                // Cascade guard + per-message timeout. Both fault into the same
                // retry/_error path: the circuit breaker rethrows (source-verified
                // — CircuitBreakerFilter never swallows a message), so a failing
                // consumer degrades to the DLQ instead of stalling or losing work.
                cfg.UseCircuitBreaker(cb =>
                {
                    cb.TrackingPeriod = TimeSpan.FromSeconds(rabbitMq.CircuitBreakerTrackingPeriodSeconds);
                    cb.ActiveThreshold = rabbitMq.CircuitBreakerActiveThreshold;
                    cb.TripThreshold = rabbitMq.CircuitBreakerTripThreshold;
                    cb.ResetInterval = TimeSpan.FromSeconds(rabbitMq.CircuitBreakerResetIntervalSeconds);
                });
                cfg.UseTimeout(t => t.Timeout = TimeSpan.FromSeconds(rabbitMq.ConsumerTimeoutSeconds));

                cfg.ConfigureEndpoints(ctx);
            });
        });

        // The broker check joins /health/ready (Stage 29 endpoint); the
        // predicate in HealthChecksExtension only sees it when registered.
        services.AddHealthChecks()
            .AddCheck<RabbitMqHealthCheck>(RabbitMqHealthCheck.CheckName);

        return services;
    }
}
