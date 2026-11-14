namespace ERP.Modules.Finance.Entities;

/// <summary>
/// NBU exchange rate cache (Stage 19).
/// Rate = UAH per 1 unit of CurrencyCode.
/// </summary>
public class CurrencyRate
{
    public int Id { get; set; }
    public string CurrencyCode { get; set; } = string.Empty; // USD | EUR | PLN | …
    public decimal Rate { get; set; } // numeric(18,6), UAH per 1 unit
    public DateTime EffectiveDate { get; set; } // date
    public string Source { get; set; } = "NBU";
    public DateTime FetchedAt { get; set; } = DateTime.UtcNow;
}
