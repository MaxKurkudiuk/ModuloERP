using ERP.Modules.Finance.DTOs;
using ERP.Modules.Finance.Services;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.API.Controllers;

[ApiController]
[Route("api/v1/finance/invoices")]
[Authorize(Roles = "Admin,Manager")]
public class InvoicesController(
    IInvoiceService invoiceService,
    IPdfInvoiceService pdfInvoiceService,
    IValidator<UpdateInvoiceStatusDto> statusValidator) : ControllerBase
{
    private readonly IInvoiceService _invoiceService = invoiceService;
    private readonly IPdfInvoiceService _pdfInvoiceService = pdfInvoiceService;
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

    /// <summary>
    /// Downloads the invoice as a printable A4 PDF (Stage 27). The document is
    /// rendered from the immutable invoice snapshot: number, status, dates,
    /// customer, every line item and the totals. Returns 404 when the invoice
    /// does not exist.
    /// </summary>
    /// <param name="id">Invoice id.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    [HttpGet("{id:int}/pdf")]
    public async Task<IActionResult> DownloadPdf(int id, CancellationToken cancellationToken)
    {
        try
        {
            var pdf = await _pdfInvoiceService.GenerateInvoicePdfAsync(id, cancellationToken);
            return File(pdf, "application/pdf", $"invoice-{id}.pdf");
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }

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
