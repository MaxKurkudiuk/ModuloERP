using ERP.Modules.Finance.DTOs;
using ERP.Modules.Finance.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.API.Controllers;

/// <summary>
/// Fiscal receipts (Stage 28 step 3): Admin-only list/details/reissue of the
/// ПРРО receipts. Receipts are issued automatically when an order moves to
/// Paid (outbox handler); this controller only surfaces them and retries the
/// Failed ones. A repeated provider failure on reissue answers 200 with the
/// unchanged Failed row - the outcome is data, not an HTTP error.
/// </summary>
[ApiController]
[Route("api/v1/fiscal")]
[Authorize(Roles = "Admin")]
public class FiscalController(IFiscalService fiscal) : ControllerBase
{
    private readonly IFiscalService _fiscal = fiscal;

    // Parameter is named `filter`, not `query` (SuppliersController note):
    // MVC binds query-string keys by parameter name for complex types.
    [HttpGet("receipts")]
    public async Task<ActionResult<PagedResult<FiscalReceiptDto>>> GetReceipts(
        [FromQuery] FiscalReceiptQuery filter)
        => Ok(await _fiscal.GetReceiptsAsync(filter));

    [HttpGet("receipts/{id:int}")]
    public async Task<ActionResult<FiscalReceiptDto>> GetReceipt(int id)
        => Ok(await _fiscal.GetReceiptAsync(id));

    /// <summary>Retries a Failed receipt through the provider recorded on it.</summary>
    [HttpPost("receipts/{id:int}/reissue")]
    public async Task<ActionResult<FiscalReceiptDto>> ReissueReceipt(int id)
        => Ok(await _fiscal.ReissueReceiptAsync(id));
}
