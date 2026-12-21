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

    /// <summary>AMQP username.</summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>
    /// AMQP password; the dev default comes from the RabbitMq user secret
    /// (synced with the compose <c>RABBITMQ_PASSWORD</c> fallback).
    /// </summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>Number of unacked messages per consumer.</summary>
    public int PrefetchCount { get; set; } = 16;

    /// <summary>Exponential retry limit applied to every consumer endpoint.</summary>
    public int RetryLimit { get; set; } = 5;

    /// <summary>
    /// Kill switch: <c>false</c> forces the InProcess behaviour regardless of
    /// <see cref="MessagingOptions.Mode"/>, so environments without a broker
    /// (and the integration tests) keep the MediatR-only flow.
    /// </summary>
    public bool Enabled { get; set; } = true;
}
