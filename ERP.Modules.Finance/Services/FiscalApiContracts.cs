namespace ERP.Modules.Finance.Services;

/// <summary>
/// Carrier-agnostic fiscal receipt request (Stage 28 step 3). Every provider
/// client maps it onto its own payload, so changing one provider's contract
/// touches a single file. The receipt is a summary document: the entity stores
/// the total amount only, no line items.
/// </summary>
public sealed class FiscalReceiptRequest
{
    public int OrderId { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "UAH";
    public string? CustomerName { get; set; }
    public DateTime IssuedAt { get; set; }
}

/// <summary>What the provider accepted: the receipt number and fiscal sign.</summary>
public sealed record FiscalReceiptResult(string? ReceiptNumber, string? FiscalSign);

/// <summary>
/// Per-call provider credentials and endpoint, resolved by <c>FiscalService</c>
/// from the <c>Fiscal</c> configuration section.
/// </summary>
public sealed record FiscalApiTarget(string ApiKey, string? EndpointUrl);

/// <summary>
/// One ПРРО provider client (Stage 28 step 3). Registered as keyed typed
/// HttpClients (<see cref="FiscalOptions.CheckboxKey"/> /
/// <see cref="FiscalOptions.VchasnoCasaKey"/>); <c>FiscalService</c> picks the
/// key from <see cref="FiscalOptions.ActiveProvider"/> for new receipts and
/// from the receipt's own <c>Provider</c> on reissue.
/// </summary>
public interface IFiscalProviderService
{
    Task<FiscalReceiptResult> IssueAsync(
        FiscalReceiptRequest request,
        FiscalApiTarget target,
        CancellationToken cancellationToken = default);
}
