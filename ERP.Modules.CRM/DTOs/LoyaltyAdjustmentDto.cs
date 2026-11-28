namespace ERP.Modules.CRM.DTOs;

/// <summary>
/// Result of a manual points adjustment (Stage 21, Step 4). <see cref="AppliedPoints"/>
/// is the signed delta that was written to the ledger: positive credit, negative debit.
/// </summary>
public class LoyaltyAdjustmentDto
{
    public int CustomerId { get; set; }
    public int AppliedPoints { get; set; }
    public int PointsBalance { get; set; }
    public int TotalEarned { get; set; }
    public int TotalRedeemed { get; set; }
}
