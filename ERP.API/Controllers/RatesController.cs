using ERP.Modules.Finance.DTOs;
using ERP.Modules.Finance.Services;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.API.Controllers;

[ApiController]
[Route("api/v1/finance/rates")]
[Authorize(Roles = "Admin,Manager")]
public class RatesController(
    ICurrencyRateService currencyRateService,
    IValidator<RefreshRatesDto> refreshValidator) : ControllerBase
{
    private readonly ICurrencyRateService _currencyRateService = currencyRateService;
    private readonly IValidator<RefreshRatesDto> _refreshValidator = refreshValidator;

    [HttpGet]
    public async Task<ActionResult<PagedResult<CurrencyRateDto>>> GetRates(
        [FromQuery] CurrencyRateQuery query)
        => Ok(await _currencyRateService.GetRatesAsync(query));

    [HttpGet("{currencyCode}")]
    public async Task<ActionResult<decimal>> GetRate(
        string currencyCode,
        [FromQuery] DateTime? date)
    {
        var rate = await _currencyRateService.GetRateAsync(currencyCode, date ?? DateTime.UtcNow);
        return Ok(rate);
    }

    [HttpPost("refresh")]
    public async Task<ActionResult<int>> RefreshRates([FromBody] RefreshRatesDto request)
    {
        var validation = await _refreshValidator.ValidateAsync(request);
        if (!validation.IsValid)
        {
            foreach (var failure in validation.Errors)
                ModelState.AddModelError(failure.PropertyName, failure.ErrorMessage);
            return ValidationProblem(ModelState);
        }

        // Stage 31 Крок 5: the NBU fetch + upsert loop lives in
        // ICurrencyRateService.RefreshRatesAsync — the controller validates
        // and delegates; it never touches FinanceDbContext (architecture
        // rule 5: controllers contain no data-layer logic).
        var refreshed = await _currencyRateService.RefreshRatesAsync(
            request.CurrencyCode, request.Date, HttpContext.RequestAborted);
        return Ok(refreshed);
    }
}
