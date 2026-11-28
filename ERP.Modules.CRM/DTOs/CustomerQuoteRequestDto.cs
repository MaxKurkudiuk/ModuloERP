namespace ERP.Modules.CRM.DTOs;

/// <summary>
/// Input for the live quote preview (Stage 21, Step 4). Amounts are computed by
/// CRM, never sent by the client, so a tampered UI cannot invent a discount.
/// </summary>
public class CustomerQuoteRequestDto
{
    public decimal Subtotal { get; set; }

    /// <summary>Points the customer wants to spend; clamped to the allowed maximum.</summary>
    public int RedeemPoints { get; set; }
}
