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
    /// <summary>
    /// Service token for queue names ({service}-{consumer}); the kebab-case
    /// formatter joins it with its own separator. Matches the compose service
    /// name <c>erp_api</c>.
    /// </summary>
    private const string ServiceName = "erp-api";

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

        // InProcess is the default and the emergency switch; RabbitMq:Enabled
        // is the kill switch on top of it. Both leave the MediatR-only flow
        // (and the integration tests) untouched.
        if (messaging.Mode == MessagingMode.InProcess || !rabbitMq.Enabled)
            return services;

        // Fail fast on a config typo: the unchecked (ushort) casts below and in
        // the health check would otherwise wrap silently (70000 → 4464).
        if (rabbitMq.Port is < 1 or > 65535)
            throw new InvalidOperationException(
                $"Некоректний RabbitMq:Port = {rabbitMq.Port} — очікується діапазон 1–65535.");

        services.AddMassTransit(x =>
        {
            // SetEndpointNameFormatter (not the parameterless kebab-case
            // helper): the prefix token keeps queue names namespaced per
            // service ({service}-{consumer}).
            x.SetEndpointNameFormatter(new KebabCaseEndpointNameFormatter(ServiceName));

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
                cfg.UseMessageRetry(r => r.Exponential(
                    rabbitMq.RetryLimit,
                    TimeSpan.FromSeconds(1),
                    TimeSpan.FromSeconds(30),
                    TimeSpan.FromSeconds(2)));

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
