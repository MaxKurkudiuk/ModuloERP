using ERP.Modules.Purchasing.DTOs;
using ERP.Modules.Purchasing.Enums;
using ERP.Modules.Purchasing.Services;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.API.Controllers;

/// <summary>
/// Purchase orders (Stage 20). Purchasing is an Admin/Manager capability:
/// WarehouseWorker gets 403. Receipts post stock via
/// PurchaseOrderReceivedEvent; /repost is Admin-only.
/// </summary>
[ApiController]
[Route("api/v1/purchasing/orders")]
[Authorize(Roles = "Admin,Manager")]
public class PurchaseOrdersController(
    IPurchaseOrderService orders,
    IValidator<CreatePurchaseOrderDto> orderValidator) : ControllerBase
{
    private readonly IPurchaseOrderService _orders = orders;
    private readonly IValidator<CreatePurchaseOrderDto> _orderValidator = orderValidator;

    [HttpGet]
    public async Task<ActionResult<PagedResult<PurchaseOrderDto>>> GetOrders(
        [FromQuery] PurchaseOrderQuery query)
        => Ok(await _orders.GetOrdersAsync(query));

    [HttpGet("{id:int}")]
    public async Task<ActionResult<PurchaseOrderDetailsDto>> GetOrder(int id)
        => Ok(await _orders.GetOrderAsync(id));

    [HttpPost]
    public async Task<ActionResult<PurchaseOrderDetailsDto>> CreateOrder(
        [FromBody] CreatePurchaseOrderDto request)
    {
        var invalid = await ValidateAsync(request);
        if (invalid is not null)
        {
            return invalid;
        }

        var created = await _orders.CreateOrderAsync(request, Actor(), PurchaseOrderSource.Manual);
        return CreatedAtAction(nameof(GetOrder), new { id = created.Id }, created);
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<PurchaseOrderDetailsDto>> UpdateOrder(
        int id, [FromBody] CreatePurchaseOrderDto request)
    {
        var invalid = await ValidateAsync(request);
        if (invalid is not null)
        {
            return invalid;
        }

        return Ok(await _orders.UpdateOrderAsync(id, request));
    }

    [HttpPost("{id:int}/order")]
    public async Task<ActionResult<PurchaseOrderDetailsDto>> MarkOrdered(int id)
        => Ok(await _orders.MarkOrderedAsync(id));

    [HttpPost("{id:int}/cancel")]
    public async Task<ActionResult<PurchaseOrderDetailsDto>> CancelOrder(int id)
        => Ok(await _orders.CancelOrderAsync(id));

    // Commits the receipt, then publishes PurchaseOrderReceivedEvent so
    // Inventory posts the inbound movements (failure is logged, not returned).
    [HttpPost("{id:int}/receive")]
    public async Task<ActionResult<PurchaseOrderDetailsDto>> ReceiveOrder(int id)
        => Ok(await _orders.ReceiveOrderAsync(id, Actor()));

    // Repair path for a receipt whose Inventory posting failed: re-publishes
    // the event; the Inventory handler skips already-posted documents.
    [HttpPost("{id:int}/repost")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<PurchaseOrderDetailsDto>> RepostOrder(int id)
        => Ok(await _orders.RepostAsync(id, Actor()));

    private async Task<ActionResult?> ValidateAsync(CreatePurchaseOrderDto request)
    {
        var validation = await _orderValidator.ValidateAsync(request);
        if (validation.IsValid)
        {
            return null;
        }

        foreach (var failure in validation.Errors)
        {
            ModelState.AddModelError(failure.PropertyName, failure.ErrorMessage);
        }
        return ValidationProblem(ModelState);
    }

    private string Actor() => User.Identity?.Name ?? "system";
}
