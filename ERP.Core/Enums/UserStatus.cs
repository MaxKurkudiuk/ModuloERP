namespace ERP.Core.Enums;

/// <summary>
/// Account lifecycle (Stage 18.5). Self-registration always starts as
/// <see cref="PendingApproval"/>; only an administrator can activate the
/// account. Existing accounts are migrated as <see cref="Active"/>.
/// </summary>
public enum UserStatus
{
    Active,
    PendingApproval
}
