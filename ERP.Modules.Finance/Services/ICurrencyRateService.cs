using ERP.Modules.Finance.DTOs;
using ERP.Modules.Finance.Entities;

namespace ERP.Modules.Finance.Services;

/// <summary>
/// Exchange rate service backed by the National Bank of Ukraine (NBU) API.
/// Rate = UAH per 1 unit of CurrencyCode. UAH is always 1.
/// </summary>
public interface ICurrencyRateService
{
    /// <summary>
    /// Gets the rate for <paramref name="currency"/> on <paramref name="date"/>.
    /// Returns exact rate for the date, otherwise the latest known rate &le; date,
    /// otherwise loads from NBU and caches it. Throws if no rate can be resolved.
    /// </summary>
    Task<decimal> GetRateAsync(string currency, DateTime date, CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists cached exchange rates with optional filters and pagination.
    /// </summary>
    Task<PagedResult<CurrencyRateDto>> GetRatesAsync(CurrencyRateQuery query);

    /// <summary>
    /// Refreshes the cached NBU rates for USD/EUR/PLN (or just
    /// <paramref name="currencyCode"/> when given) and upserts them;
    /// <paramref name="date"/> defaults to now. Returns the number of
    /// refreshed rates. Stage 31 Крок 5: this loop moved out of
    /// RatesController — controllers validate and delegate, they never
    /// touch FinanceDbContext.
    /// </summary>
    Task<int> RefreshRatesAsync(string? currencyCode, DateTime? date, CancellationToken cancellationToken = default);
}
