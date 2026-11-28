namespace ERP.Modules.CRM.Options;

/// <summary>
/// Stage 21 CRM/loyalty settings (appsettings section <c>Crm</c>).
/// </summary>
public sealed class CrmOptions
{
    public const string SectionName = "Crm";

    /// <summary>Points awarded per full 100 UAH of revenue.</summary>
    public int PointsPerHundred { get; set; } = 1;

    /// <summary>Upper bound on the share of the subtotal payable with points.</summary>
    public decimal MaxRedeemPercent { get; set; } = 20m;

    /// <summary>
    /// Background RFM refresh. Disabled in integration tests so metrics only
    /// change through events or explicit recalculation.
    /// </summary>
    public bool SegmentRefreshEnabled { get; set; } = true;

    public int SegmentRefreshHours { get; set; } = 24;
}
