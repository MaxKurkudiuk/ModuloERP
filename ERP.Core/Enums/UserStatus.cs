namespace ERP.Core.Enums;

/// <summary>
/// Account lifecycle (Stage 18.5, extended in Stage 25). Self-registration
/// always starts as <see cref="PendingApproval"/>; only an administrator can
/// activate, block or unblock the account. Existing accounts are migrated as
/// <see cref="Active"/>.
/// </summary>
public enum UserStatus
{
    Active,
    PendingApproval,
    Blocked
}
