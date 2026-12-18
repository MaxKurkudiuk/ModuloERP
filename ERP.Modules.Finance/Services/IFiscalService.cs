using ERP.Modules.Finance.DTOs;

namespace ERP.Modules.Finance.Services;

public interface IFiscalService
{
    /// <summary>
    /// Issues the fiscal receipt for a paid order through the active provider
    /// (<see cref="FiscalOptions.ActiveProvider"/>). Idempotent per order: an
    /// existing receipt is returned as-is. Known provider failures are stored
    /// as a <c>Failed</c> receipt (with <c>ErrorMessage</c>) instead of
    /// throwing, so fiscalization never blocks the order.
    /// </summary>
    Task<FiscalReceiptDto> IssueReceiptAsync(int orderId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retries a <c>Failed</c> receipt through the provider recorded on it.
    /// A repeated provider failure refreshes <c>ErrorMessage</c> and returns
    /// the unchanged <c>Failed</c> row (it never throws for provider errors).
    /// Reissuing anything but <c>Failed</c> is rejected with 400 so a
    /// <c>Sent</c>/<c>Acknowledged</c> document can never be duplicated.
    /// </summary>
    Task<FiscalReceiptDto> ReissueReceiptAsync(int receiptId, CancellationToken cancellationToken = default);

    Task<PagedResult<FiscalReceiptDto>> GetReceiptsAsync(FiscalReceiptQuery query);

    Task<FiscalReceiptDto> GetReceiptAsync(int id);
}
