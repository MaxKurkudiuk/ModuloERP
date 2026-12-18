namespace ERP.Core.Exceptions;

/// <summary>
/// A ПРРО (fiscal provider) API call failed (Stage 28): the key is not
/// configured, the provider is unreachable, timed out or rejected the receipt.
/// Unlike <see cref="DeliveryApiException"/> this never reaches the HTTP
/// pipeline: <c>FiscalService</c> catches it and stores the failure on the
/// receipt row (Failed + ErrorMessage), because a failed fiscalization must
/// never block the order - the payment is already recorded internally and the
/// receipt can be reissued later.
/// </summary>
public class FiscalApiException : Exception
{
    public FiscalApiException(string message) : base(message)
    {
    }

    public FiscalApiException(string message, Exception inner) : base(message, inner)
    {
    }
}
