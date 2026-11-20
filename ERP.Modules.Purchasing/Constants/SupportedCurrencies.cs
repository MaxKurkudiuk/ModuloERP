namespace ERP.Modules.Purchasing.Constants;

/// <summary>
/// Currencies a supplier (and therefore its price list) may use in Stage 20.
/// Amounts are stored in the supplier currency and never converted here —
/// UAH equivalents are a Finance concern.
/// </summary>
public static class SupportedCurrencies
{
    public static readonly IReadOnlyList<string> All = new[] { "UAH", "USD", "EUR", "PLN" };

    public static bool IsSupported(string? currency)
        => currency is not null
           && All.Contains(currency.Trim().ToUpperInvariant(), StringComparer.Ordinal);

    public static string Normalize(string currency) => currency.Trim().ToUpperInvariant();
}
