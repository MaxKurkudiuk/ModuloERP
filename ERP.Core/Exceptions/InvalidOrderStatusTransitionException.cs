namespace ERP.Core.Exceptions;

/// <summary>
/// Thrown when an order status change violates the allowed transition map.
/// Takes plain strings (not the Sales enum) so Core stays independent of modules.
/// The API maps it to 409 Conflict — never to 500.
/// </summary>
public class InvalidOrderStatusTransitionException : Exception
{
    public string FromStatus { get; }
    public string ToStatus { get; }

    public InvalidOrderStatusTransitionException(string fromStatus, string toStatus)
        : base($"Неможливо змінити статус замовлення з '{fromStatus}' на '{toStatus}'.")
    {
        FromStatus = fromStatus;
        ToStatus = toStatus;
    }
}
