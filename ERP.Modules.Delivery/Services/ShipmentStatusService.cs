using ERP.Modules.Delivery.Data;
using ERP.Modules.Delivery.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Delivery.Services;

/// <inheritdoc cref="IShipmentStatusService"/>
/// <remarks>
/// Moved verbatim from the legacy OrderStatusChangedCommittedEventHandler
/// (Stage 28 step 4, Stage 30 Крок 5); the handler now delegates here.
/// </remarks>
public class ShipmentStatusService(
    DeliveryDbContext deliveryDb,
    ILogger<ShipmentStatusService> logger) : IShipmentStatusService
{
    private readonly DeliveryDbContext _deliveryDb = deliveryDb;
    private readonly ILogger<ShipmentStatusService> _logger = logger;

    public async Task ApplyOrderStatusChangedAsync(
        int orderId,
        string newStatusName,
        CancellationToken cancellationToken = default)
    {
        // Stage 31 Крок 4: the contract status travels as a string — compare
        // the member name directly (the Крок 2 Finance precedent), no Sales
        // enum across the boundary. An unknown status never equals "Shipped".
        if (!string.Equals(newStatusName, "Shipped", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        // The order may have no shipment at all (self-delivery, or the ТТН is
        // not created yet): there is nothing to advance.
        var shipment = await _deliveryDb.Shipments
            .FirstOrDefaultAsync(s => s.OrderId == orderId, cancellationToken);
        if (shipment is null)
        {
            return;
        }

        // Created is the only status this service advances; anything further
        // down the road is already accurate (or terminal).
        if (shipment.Status != ShipmentStatus.Created)
        {
            return;
        }

        shipment.Status = ShipmentStatus.InTransit;
        shipment.UpdatedAt = DateTime.UtcNow;
        await _deliveryDb.SaveChangesAsync(cancellationToken);

        _logger.LogInformation(
            "Відвантаження {ShipmentId} переведено в InTransit: замовлення {OrderId} отримало статус Shipped.",
            shipment.Id, orderId);
    }
}
