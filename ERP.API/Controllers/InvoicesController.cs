using ERP.Modules.Finance.DTOs;
using ERP.Modules.Finance.Services;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.API.Controllers;

[ApiController]
[Route("api/finance/invoices")]
[Authorize(Roles = "Admin,Manager")]
public class InvoicesController(
    IInvoiceService invoiceService,
    IValidator<UpdateInvoiceStatusDto> statusValidator) : ControllerBase
{
    private readonly IInvoiceService _invoiceService = invoiceService;
    private readonly IValidator<UpdateInvoiceStatusDto> _statusValidator = statusValidator;

    [HttpGet]
    public async Task<ActionResult<PagedResult<InvoiceDto>>> GetInvoices(
        [FromQuery] InvoiceQuery query)
        => Ok(await _invoiceService.GetInvoicesAsync(query));

    [HttpGet("{id:int}")]
    public async Task<ActionResult<InvoiceDto>> GetInvoice(int id)
    {
        var invoice = await _invoiceService.GetInvoiceAsync(id);
        if (invoice is null)
            return NotFound();
        return Ok(invoice);
    }

    [HttpGet("{id:int}/items")]
    public async Task<ActionResult<IReadOnlyList<InvoiceItemDto>>> GetInvoiceItems(int id)
        => Ok(await _invoiceService.GetInvoiceItemsAsync(id));

    [HttpPatch("{id:int}/status")]
    public async Task<ActionResult<InvoiceDto>> UpdateInvoiceStatus(
        int id, [FromBody] UpdateInvoiceStatusDto request)
    {
        var validation = await _statusValidator.ValidateAsync(request);
        if (!validation.IsValid)
        {
            foreach (var failure in validation.Errors)
                ModelState.AddModelError(failure.PropertyName, failure.ErrorMessage);
            return ValidationProblem(ModelState);
        }

        try
        {
            return Ok(await _invoiceService.UpdateInvoiceStatusAsync(id, request.Status));
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (InvalidOperationException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            return ValidationProblem(ModelState);
        }
    }

    [HttpPost("sync")]
    public async Task<ActionResult<int>> SyncInvoices()
    {
        var created = await _invoiceService.SyncInvoicesAsync();
        return Ok(created);
    }
}
