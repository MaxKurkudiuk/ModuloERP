using ERP.Modules.Delivery.DTOs;
using ERP.Modules.Delivery.Services;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.API.Controllers;

/// <summary>
/// Delivery shipments and carriers (Stage 28). Creating/syncing ТТН is an
/// Admin/Manager capability: WarehouseWorker gets 403. Carrier failures
/// surface as 502 through <c>ExceptionHandlingMiddleware</c>; a repeat
/// creation for the same order is 409.
/// </summary>
[ApiController]
[Route("api/v1/delivery")]
[Authorize(Roles = "Admin,Manager")]
public class DeliveryController(
    IDeliveryService delivery,
    IValidator<CreateShipmentDto> createValidator) : ControllerBase
{
    private readonly IDeliveryService _delivery = delivery;
    private readonly IValidator<CreateShipmentDto> _createValidator = createValidator;

    // Parameter is named `filter`, not `query` (SuppliersController note):
    // MVC binds query-string keys by parameter name for complex types.
    [HttpGet("shipments")]
    public async Task<ActionResult<PagedResult<ShipmentDto>>> GetShipments(
        [FromQuery] ShipmentQuery filter)
        => Ok(await _delivery.GetShipmentsAsync(filter));

    [HttpGet("shipments/{id:int}")]
    public async Task<ActionResult<ShipmentDetailsDto>> GetShipment(int id)
        => Ok(await _delivery.GetShipmentAsync(id));

    [HttpPost("shipments")]
    public async Task<ActionResult<ShipmentDetailsDto>> CreateShipment([FromBody] CreateShipmentDto request)
    {
        var validation = await _createValidator.ValidateAsync(request);
        if (!validation.IsValid)
        {
            foreach (var failure in validation.Errors)
            {
                ModelState.AddModelError(failure.PropertyName, failure.ErrorMessage);
            }
            return ValidationProblem(ModelState);
        }

        var created = await _delivery.CreateShipmentAsync(request);
        return CreatedAtAction(nameof(GetShipment), new { id = created.Id }, created);
    }

    [HttpPost("shipments/{id:int}/sync")]
    public async Task<ActionResult<ShipmentDetailsDto>> SyncShipment(int id)
        => Ok(await _delivery.SyncTrackingStatusAsync(id));

    /// <summary>Sweeps every shipment still waiting for a carrier answer.</summary>
    [HttpPost("sync-all")]
    public async Task<ActionResult<object>> SyncAllPending()
        => Ok(new { syncedCount = await _delivery.SyncAllPendingAsync() });

    /// <summary>Carrier registry for the UI; never exposes API keys.</summary>
    [HttpGet("providers")]
    public async Task<ActionResult<IReadOnlyList<DeliveryProviderDto>>> GetProviders()
        => Ok(await _delivery.GetProvidersAsync());
}
