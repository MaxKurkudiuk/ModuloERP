namespace ERP.Messaging.Admin;

/// <summary>
/// Raised when the Stage 30 Крок 7 admin endpoints cannot reach the RabbitMQ
/// broker: Management API connection/timeout/non-success status, AMQP
/// connection or protocol faults, or socket-level failures. The controller
/// maps this to a 503 with a Ukrainian message so broker outages never leak
/// as a raw 500 (Крок 8 checklist item). Caller-side cancellation is never
/// wrapped in this exception.
/// </summary>
public sealed class MessagingUnavailableException : Exception
{
    public MessagingUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
