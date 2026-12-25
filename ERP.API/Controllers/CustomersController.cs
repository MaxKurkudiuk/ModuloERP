using ERP.Modules.CRM.DTOs;
using ERP.Modules.CRM.Services;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.API.Controllers;

/// <summary>
/// Customer base and interaction history (Stage 21, Step 2).
/// Reads are open to every authenticated user because the Sales order form
/// needs the customer picker (WarehouseWorker included); writes are limited to
/// Admin/Manager. Customers are never deleted - status changes replace DELETE.
/// </summary>
[ApiController]
[Route("api/v1/crm/customers")]
[Authorize]
public class CustomersController(
    ICustomerService customers,
    ICustomerMetricsService metrics,
    ICustomerReconciliationService reconciliation,
    IValidator<SaveCustomerDto> saveValidator,
    IValidator<UpdateCustomerStatusDto> statusValidator,
    IValidator<CreateInteractionDto> interactionValidator,
    IValidator<CustomerQuoteRequestDto> quoteValidator,
    IValidator<AdjustPointsDto> adjustValidator) : ControllerBase
{
    private readonly ICustomerService _customers = customers;
    private readonly ICustomerMetricsService _metrics = metrics;
    private readonly ICustomerReconciliationService _reconciliation = reconciliation;
    private readonly IValidator<SaveCustomerDto> _saveValidator = saveValidator;
    private readonly IValidator<UpdateCustomerStatusDto> _statusValidator = statusValidator;
    private readonly IValidator<CreateInteractionDto> _interactionValidator = interactionValidator;
    private readonly IValidator<CustomerQuoteRequestDto> _quoteValidator = quoteValidator;
    private readonly IValidator<AdjustPointsDto> _adjustValidator = adjustValidator;

    // Parameter is named `filter`, not `query`: a parameter named `query`
    // collides with this DTO's `Query` query-string key and MVC then binds a
    // default instance (search/paging silently ignored).
    [HttpGet]
    public async Task<ActionResult<PagedResult<CustomerListDto>>> GetCustomers(
        [FromQuery] CustomerQuery filter)
        => Ok(await _customers.GetCustomersAsync(filter));

    [HttpGet("{id:int}")]
    public async Task<ActionResult<CustomerDetailsDto>> GetCustomer(int id)
    {
        var customer = await _customers.GetCustomerAsync(id);
        return customer is null ? NotFound() : Ok(customer);
    }

    [HttpPost]
    [Authorize(Roles = "Admin,Manager")]
    public async Task<ActionResult<CustomerDetailsDto>> CreateCustomer([FromBody] SaveCustomerDto request)
    {
        if (!await ValidateAsync(_saveValidator, request))
        {
            return ValidationProblem(ModelState);
        }

        var created = await _customers.CreateCustomerAsync(request);
        return CreatedAtAction(nameof(GetCustomer), new { id = created.Id }, created);
    }

    [HttpPut("{id:int}")]
    [Authorize(Roles = "Admin,Manager")]
    public async Task<ActionResult<CustomerDetailsDto>> UpdateCustomer(
        int id, [FromBody] SaveCustomerDto request)
    {
        if (!await ValidateAsync(_saveValidator, request))
        {
            return ValidationProblem(ModelState);
        }

        return Ok(await _customers.UpdateCustomerAsync(id, request));
    }

    [HttpPatch("{id:int}/status")]
    [Authorize(Roles = "Admin,Manager")]
    public async Task<ActionResult<CustomerDetailsDto>> UpdateStatus(
        int id, [FromBody] UpdateCustomerStatusDto request)
    {
        if (!await ValidateAsync(_statusValidator, request))
        {
            return ValidationProblem(ModelState);
        }

        return Ok(await _customers.UpdateStatusAsync(id, request.Status));
    }

    [HttpGet("{id:int}/interactions")]
    public async Task<ActionResult<IReadOnlyList<InteractionDto>>> GetInteractions(int id)
        => Ok(await _customers.GetInteractionsAsync(id));

    [HttpPost("{id:int}/interactions")]
    [Authorize(Roles = "Admin,Manager")]
    public async Task<ActionResult<InteractionDto>> AddInteraction(
        int id, [FromBody] CreateInteractionDto request)
    {
        if (!await ValidateAsync(_interactionValidator, request))
        {
            return ValidationProblem(ModelState);
        }

        var created = await _customers.AddInteractionAsync(
            id, request, User.Identity?.Name ?? "system");

        return CreatedAtAction(nameof(GetInteractions), new { id }, created);
    }

    [HttpGet("{id:int}/loyalty")]
    public async Task<ActionResult<LoyaltyLedgerDto>> GetLoyalty(int id)
    {
        var ledger = await _customers.GetLoyaltyAsync(id);
        return ledger is null ? NotFound() : Ok(ledger);
    }

    // Live pricing preview for the Sales order form. Read-only: nothing is
    // reserved until the order commits (Step 5 handler).
    [HttpPost("{id:int}/quote")]
    public async Task<ActionResult<CustomerQuoteDto>> GetQuote(
        int id, [FromBody] CustomerQuoteRequestDto request)
    {
        if (!await ValidateAsync(_quoteValidator, request))
        {
            return ValidationProblem(ModelState);
        }

        return Ok(await _customers.GetQuoteAsync(id, request));
    }

    // Manual points correction. Admin only: it writes real value to the ledger.
    [HttpPost("{id:int}/points/adjust")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<LoyaltyAdjustmentDto>> AdjustPoints(
        int id, [FromBody] AdjustPointsDto request)
    {
        if (!await ValidateAsync(_adjustValidator, request))
        {
            return ValidationProblem(ModelState);
        }

        return Ok(await _customers.AdjustPointsAsync(
            id, request, User.Identity?.Name ?? "system"));
    }

    // Recompute LTV/RFM/tier for every customer (Admin). The background worker
    // does this on a schedule; this is the manual trigger after a migration or
    // a bulk import.
    [HttpPost("recalculate-metrics")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<RecalculateMetricsResultDto>> RecalculateAllMetrics()
    {
        var updated = await _metrics.RecalculateAllAsync(HttpContext.RequestAborted);
        return Ok(new RecalculateMetricsResultDto { CustomersUpdated = updated });
    }

    [HttpPost("{id:int}/recalculate-metrics")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> RecalculateMetrics(int id)
        => await _metrics.RecalculateAsync(id, HttpContext.RequestAborted)
            ? NoContent()
            : NotFound();

    // Repair the CustomerOrders projection by replaying the Stage 23 journal
    // (Admin; Stage 31 Крок 4 — CRM no longer reads sales."Orders"). The
    // loyalty ledger is only inspected, never written.
    [HttpPost("reconcile")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<ReconcileResultDto>> Reconcile()
        => Ok(await _reconciliation.ReconcileAsync(HttpContext.RequestAborted));

    // FluentValidation results are copied into ModelState so every validation
    // failure keeps the standard ASP.NET problem-details shape.
    private async Task<bool> ValidateAsync<T>(IValidator<T> validator, T request)
    {
        var validation = await validator.ValidateAsync(request);
        if (validation.IsValid)
        {
            return true;
        }

        foreach (var failure in validation.Errors)
        {
            ModelState.AddModelError(failure.PropertyName, failure.ErrorMessage);
        }

        return false;
    }
}
