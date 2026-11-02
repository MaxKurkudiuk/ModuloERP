using System.Text.Json;
using ERP.Modules.Finance.Data;
using ERP.Modules.Finance.DTOs;
using ERP.Modules.Finance.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Finance.Services;

/// <summary>
/// NBU exchange rates with database cache. Loads missing rates from the NBU API.
/// </summary>
public class CurrencyRateService(
    FinanceDbContext financeDb,
    INbuRateService nbuRateService,
    ILogger<CurrencyRateService> logger) : ICurrencyRateService
{
    private readonly FinanceDbContext _financeDb = financeDb;
    private readonly INbuRateService _nbuRateService = nbuRateService;
    private readonly ILogger<CurrencyRateService> _logger = logger;

    public async Task<decimal> GetRateAsync(string currency, DateTime date, CancellationToken cancellationToken = default)
    {
        var code = (currency ?? string.Empty).Trim().ToUpperInvariant();
        var day = DateTime.SpecifyKind(date.Date, DateTimeKind.Utc);

        // UAH is always 1.
        if (code == "UAH")
            return 1m;

        // Exact rate for the date.
        var exact = await _financeDb.CurrencyRates
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.CurrencyCode == code && r.EffectiveDate == day, cancellationToken);
        if (exact is not null)
            return exact.Rate;

        // Latest known rate on or before the date.
        var latest = await _financeDb.CurrencyRates
            .AsNoTracking()
            .Where(r => r.CurrencyCode == code && r.EffectiveDate <= day)
            .OrderByDescending(r => r.EffectiveDate)
            .FirstOrDefaultAsync(cancellationToken);
        if (latest is not null)
            return latest.Rate;

        // Load from NBU and cache.
        var rate = await _nbuRateService.GetRateAsync(code, day, cancellationToken);
        if (rate is null)
        {
            _logger.LogWarning("NBU rate for {Currency} on {Date} is not available.", code, day.ToString("yyyy-MM-dd"));
            throw new InvalidOperationException(
                $"Курс для валюти {code} на {day:yyyy-MM-dd} не знайдено в НБУ.");
        }

        _financeDb.CurrencyRates.Add(new CurrencyRate
        {
            CurrencyCode = code,
            Rate = rate.Value,
            EffectiveDate = day,
            Source = "NBU",
            FetchedAt = DateTime.UtcNow,
        });
        await _financeDb.SaveChangesAsync(cancellationToken);

        return rate.Value;
    }

    public async Task<PagedResult<CurrencyRateDto>> GetRatesAsync(CurrencyRateQuery query)
    {
        var page = query.Page < 1 ? 1 : query.Page;
        var pageSize = Math.Clamp(query.PageSize, 1, 100);

        var filtered = _financeDb.CurrencyRates.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(query.CurrencyCode))
            filtered = filtered.Where(r => r.CurrencyCode == query.CurrencyCode!.Trim().ToUpperInvariant());
        if (query.FromDate.HasValue)
            filtered = filtered.Where(r => r.EffectiveDate >= query.FromDate.Value);
        if (query.ToDate.HasValue)
            filtered = filtered.Where(r => r.EffectiveDate <= query.ToDate.Value);

        var total = await filtered.CountAsync();

        var items = await filtered
            .OrderByDescending(r => r.EffectiveDate)
            .ThenByDescending(r => r.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(r => new CurrencyRateDto
            {
                Id = r.Id,
                CurrencyCode = r.CurrencyCode,
                Rate = r.Rate,
                EffectiveDate = r.EffectiveDate,
                Source = r.Source,
                FetchedAt = r.FetchedAt,
            })
            .ToListAsync();

        return new PagedResult<CurrencyRateDto>
        {
            Items = items,
            TotalCount = total,
            Page = page,
            PageSize = pageSize,
        };
    }
}
