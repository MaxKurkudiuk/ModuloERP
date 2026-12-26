namespace ERP.Core.Messaging;

/// <summary>
/// Ambient correlation id for the current async flow (Stage 31 Крок 6).
/// Set by the API's <c>CorrelationIdMiddleware</c> from the incoming
/// <c>X-Correlation-Id</c> header (or a freshly generated id) and read by
/// <see cref="EventPublisher"/>, which stamps it onto integration-event
/// envelopes so logs and messages carry the id end-to-end.
/// <para>
/// AsyncLocal (not <c>IHttpContextAccessor</c>) keeps ERP.Core free of any
/// ASP.NET coupling, and non-request flows (background services, the outbox
/// processor) simply observe <c>null</c> — they publish no user-initiated
/// facts. The value flows one-way from the request's execution context and
/// never leaks back to the server loop or across requests.
/// </para>
/// </summary>
public static class CorrelationContext
{
    private static readonly AsyncLocal<string?> Current = new();

    /// <summary>The correlation id of the current flow, or null outside a request.</summary>
    public static string? CurrentCorrelationId
    {
        get => Current.Value;
        set => Current.Value = value;
    }
}
