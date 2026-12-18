namespace ERP.Modules.Finance.Enums;

/// <summary>
/// Fiscal receipt lifecycle (Stage 28). Sent = the provider accepted the
/// receipt; Acknowledged = the provider confirmed registration later (reserved
/// for a future status-poll step); Failed = the provider rejected or was
/// unreachable - <c>ErrorMessage</c> holds the reason and the receipt can be
/// reissued through the API.
/// </summary>
public enum FiscalReceiptStatus
{
    Sent,
    Failed,
    Acknowledged,
}
