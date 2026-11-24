namespace ERP.Modules.CRM.DTOs;

/// <summary>
/// Manual loyalty correction (Stage 21, Step 4, <c>Admin</c> only).
/// <see cref="Points"/> is signed: positive credits the customer, negative debits.
/// A reason is mandatory because every adjustment is written to the ledger.
/// </summary>
public class AdjustPointsDto
{
    public int Points { get; set; }

    public string Reason { get; set; } = string.Empty;
}
