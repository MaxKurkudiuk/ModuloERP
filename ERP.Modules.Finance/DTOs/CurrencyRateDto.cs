using ERP.Modules.Finance.Entities;

namespace ERP.Modules.Finance.DTOs;

public class CurrencyRateDto
{
    public int Id { get; set; }
    public string CurrencyCode { get; set; } = string.Empty;
    public decimal Rate { get; set; }
    public DateTime EffectiveDate { get; set; }
    public string Source { get; set; } = string.Empty;
    public DateTime FetchedAt { get; set; }
}

public class CurrencyRateQuery
{
    public string? CurrencyCode { get; set; }
    public DateTime? FromDate { get; set; }
    public DateTime? ToDate { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 50;
}

public class RefreshRatesDto
{
    public string? CurrencyCode { get; set; }
    public DateTime? Date { get; set; }
}
