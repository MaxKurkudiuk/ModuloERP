using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using ERP.Modules.Sales.DTOs;
using ERP.Modules.Sales.Services;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.API.Controllers;

[ApiController]
[Route("api/v1/[controller]")]
[Authorize]
public class OrdersController(
    ISalesService sales,
    IValidator<CreateOrderDto> orderValidator,
    IValidator<UpdateOrderStatusDto> statusValidator)
    : ControllerBase
{
    private readonly ISalesService _sales = sales;
    private readonly IValidator<CreateOrderDto> _orderValidator = orderValidator;
    private readonly IValidator<UpdateOrderStatusDto> _statusValidator = statusValidator;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<OrderDetailsDto>>> GetOrders(
        [FromQuery] int? customerId = null)
        => Ok(await _sales.GetOrdersAsync(customerId));

    [HttpGet("{id:int}")]
    public async Task<ActionResult<OrderDetailsDto>> GetOrder(int id)
        => Ok(await _sales.GetOrderAsync(id));

    [HttpPost]
    public async Task<ActionResult<OrderDetailsDto>> CreateOrder(CreateOrderDto request)
    {
        var userId = CurrentUserId();
        if (userId is null)
        {
            return Unauthorized("JWT token does not contain a valid user id.");
        }

        var validation = await _orderValidator.ValidateAsync(request);
        if (!validation.IsValid)
        {
            foreach (var failure in validation.Errors)
            {
                ModelState.AddModelError(failure.PropertyName, failure.ErrorMessage);
            }
            return ValidationProblem(ModelState);
        }

        var created = await _sales.CreateOrderAsync(request, userId.Value);
        return CreatedAtAction(nameof(GetOrder), new { id = created.Id }, created);
    }

    [HttpPatch("{id:int}/status")]
    [Authorize(Roles = "Admin,Manager")]
    public async Task<ActionResult<OrderDetailsDto>> UpdateStatus(int id, UpdateOrderStatusDto request)
    {
        var validation = await _statusValidator.ValidateAsync(request);
        if (!validation.IsValid)
        {
            foreach (var failure in validation.Errors)
            {
                ModelState.AddModelError(failure.PropertyName, failure.ErrorMessage);
            }
            return ValidationProblem(ModelState);
        }

        return Ok(await _sales.UpdateOrderStatusAsync(id, request.Status));
    }

    private int? CurrentUserId()
    {
        // JwtTokenService stores the id in the "sub" claim, which ASP.NET Core maps
        // to ClaimTypes.NameIdentifier by default; check both to be version-proof.
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue(JwtRegisteredClaimNames.Sub);
        return int.TryParse(raw, out var userId) ? userId : null;
    }
}
