namespace ERP.Core.Exceptions;

/// <summary>
/// A delivery carrier API call failed (Stage 28): the key is not configured,
/// the carrier is unreachable, timed out or rejected the document. This is a
/// dependency failure rather than a client mistake, so the API maps it to
/// 502 Bad Gateway - the order itself stays untouched and the manager can
/// retry once the carrier issue is resolved.
/// </summary>
public class DeliveryApiException : Exception
{
    public DeliveryApiException(string message) : base(message)
    {
    }

    public DeliveryApiException(string message, Exception inner) : base(message, inner)
    {
    }
}
