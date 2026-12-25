using ERP.Modules.Finance.DTOs;
using ERP.Modules.Finance.Services;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.API.Controllers;

[ApiController]
[Route("api/v1/finance")]
[Authorize(Roles = "Admin,Manager")]
public class FinanceController(
    IInvoiceService finance,
    IValidator<CreateFinancialTransactionDto> transactionValidator) : ControllerBase
{
    private readonly IInvoiceService _finance = finance;
    private readonly IValidator<CreateFinancialTransactionDto> _transactionValidator = transactionValidator;

    [HttpGet("transactions")]
    public async Task<ActionResult<PagedResult<FinancialTransactionDto>>> GetTransactions(
        [FromQuery] TransactionQuery query)
        => Ok(await _finance.GetFinancialTransactionsAsync(query));

    [HttpPost("transactions")]
    public async Task<ActionResult<FinancialTransactionDto>> CreateTransaction(
        [FromBody] CreateFinancialTransactionDto request)
    {
        var validation = await _transactionValidator.ValidateAsync(request);
        if (!validation.IsValid)
        {
            foreach (var failure in validation.Errors)
                ModelState.AddModelError(failure.PropertyName, failure.ErrorMessage);
            return ValidationProblem(ModelState);
        }

        var createdBy = User.Identity?.Name ?? "system";
        var created = await _finance.CreateFinancialTransactionAsync(request, createdBy);
        return CreatedAtAction(nameof(GetTransaction), new { id = created.Id }, created);
    }

    [HttpGet("transactions/{id:int}")]
    public async Task<ActionResult<FinancialTransactionDto>> GetTransaction(int id)
    {
        var transaction = await _finance.GetFinancialTransactionAsync(id);
        return transaction is not null ? Ok(transaction) : NotFound();
    }

    [HttpGet("summary")]
    public async Task<ActionResult<FinanceSummaryDto>> GetSummary(
        [FromQuery] DateTime? from, [FromQuery] DateTime? to)
        => Ok(await _finance.GetFinanceSummaryAsync(from, to));
}
