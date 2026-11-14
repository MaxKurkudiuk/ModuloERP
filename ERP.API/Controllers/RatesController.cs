using ERP.Modules.Finance.Data;
using ERP.Modules.Finance.DTOs;
using ERP.Modules.Finance.Entities;
using ERP.Modules.Finance.Services;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ERP.API.Controllers;

[ApiController]
[Route("api/finance/rates")]
[Authorize(Roles = "Admin,Manager")]
public class RatesController(
    FinanceDbContext financeDbContext,
    ICurrencyRateService currencyRateService,
    INbuRateService nbuRateService,
    IValidator<RefreshRatesDto> refreshValidator) : ControllerBase
{
    private readonly FinanceDbContext _financeDbContext = financeDbContext;
    private readonly ICurrencyRateService _currencyRateService = currencyRateService;
    private readonly INbuRateService _nbuRateService = nbuRateService;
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

        var refreshed = 0;
        var currencies = new[] { "USD", "EUR", "PLN" };
        var targetDate = request.Date ?? DateTime.UtcNow;

        foreach (var code in currencies)
        {
            if (!string.IsNullOrWhiteSpace(request.CurrencyCode) &&
                request.CurrencyCode.Trim().ToUpperInvariant() != code)
                continue;

            var rate = await _nbuRateService.GetRateAsync(code, targetDate);
            if (rate is null)
                continue;

            // Upsert: update existing or insert.
            var existing = await _financeDbContext.CurrencyRates
                .FirstOrDefaultAsync(r => r.CurrencyCode == code && r.EffectiveDate == targetDate);

            if (existing is not null)
            {
                existing.Rate = rate.Value;
                existing.FetchedAt = DateTime.UtcNow;
            }
            else
            {
                _financeDbContext.CurrencyRates.Add(new CurrencyRate
                {
                    CurrencyCode = code,
                    Rate = rate.Value,
                    EffectiveDate = targetDate,
                    Source = "NBU",
                    FetchedAt = DateTime.UtcNow,
                });
            }

            refreshed++;
        }

        await _financeDbContext.SaveChangesAsync();
        return Ok(refreshed);
    }
}
