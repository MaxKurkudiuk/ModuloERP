namespace ERP.Core.Exceptions;

/// <summary>
/// Thrown when stock cannot cover an order line. This is a client error
/// (asked for more than available), so the API maps it to 409 Conflict —
/// never to 500. Rolling back the surrounding sale transaction is the
/// caller's job (SalesService publishes inside its transaction).
/// </summary>
public class InsufficientStockException : Exception
{
    public int WarehouseId { get; }
    public int ItemId { get; }
    public int RequestedQuantity { get; }
    public int AvailableQuantity { get; }

    public InsufficientStockException(int warehouseId, int itemId, int requestedQuantity, int availableQuantity)
        : base($"Недостатньо товару з ID {itemId} на складі {warehouseId}: " +
               $"запитано {requestedQuantity}, в наявності {availableQuantity}.")
    {
        WarehouseId = warehouseId;
        ItemId = itemId;
        RequestedQuantity = requestedQuantity;
        AvailableQuantity = availableQuantity;
    }
}
