using ERP.Modules.Delivery.DTOs;

namespace ERP.Modules.Delivery.Services;

public interface IDeliveryService
{
    /// <summary>Creates a ТТН for an order through the carrier API.</summary>
    Task<ShipmentDetailsDto> CreateShipmentAsync(CreateShipmentDto dto);

    Task<PagedResult<ShipmentDto>> GetShipmentsAsync(ShipmentQuery query);
    Task<ShipmentDetailsDto> GetShipmentAsync(int id);

    /// <summary>Polls the carrier for one shipment's status and appends the report.</summary>
    Task<ShipmentDetailsDto> SyncTrackingStatusAsync(int shipmentId);

    /// <summary>Sweeps every shipment still waiting for a carrier answer.</summary>
    Task<int> SyncAllPendingAsync();

    Task<IReadOnlyList<DeliveryProviderDto>> GetProvidersAsync();
}
