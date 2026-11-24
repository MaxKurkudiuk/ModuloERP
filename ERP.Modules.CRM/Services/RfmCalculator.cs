using ERP.Modules.CRM.Enums;

namespace ERP.Modules.CRM.Services;

/// <summary>
/// Pure RFM scoring (Stage 21, Step 5). Recency is measured from the last
/// revenue-bearing order (<c>RevenueAt</c>), frequency from the number of
/// Paid/Shipped orders, monetary from lifetime value. Scores are three digits
/// (R/F/M) stored on <see cref="Entities.Customer.RfmScore"/>; the segment is
/// derived from the same three scores so the card and the filters agree.
/// <para>
/// Thresholds are product rules, not deployment settings, so they live here as
/// constants rather than in <c>CrmOptions</c>.
/// </para>
/// </summary>
public static class RfmCalculator
{
    /// <summary>RFC-style default for a customer without revenue.</summary>
    public const string EmptyScore = "111";

    public static (string Score, RfmSegment Segment) Calculate(
        int ordersCount,
        decimal totalSpent,
        DateTime? lastOrderAt,
        DateTime nowUtc)
    {
        if (ordersCount <= 0 || lastOrderAt is null)
        {
            return (EmptyScore, RfmSegment.New);
        }

        var days = Math.Max(0, (nowUtc - lastOrderAt.Value.ToUniversalTime()).TotalDays);

        var recency = days switch
        {
            <= 30 => 5,
            <= 60 => 4,
            <= 90 => 3,
            <= 180 => 2,
            _ => 1,
        };

        var frequency = FrequencyScore(ordersCount);
        var monetary = MonetaryScore(totalSpent);
        var segment = Segment(recency, frequency, monetary, ordersCount);

        return ($"{recency}{frequency}{monetary}", segment);
    }

    private static int FrequencyScore(int ordersCount) => ordersCount switch
    {
        >= 10 => 5,
        >= 5 => 4,
        >= 3 => 3,
        >= 2 => 2,
        _ => 1,
    };

    private static int MonetaryScore(decimal totalSpent) => totalSpent switch
    {
        >= 100_000m => 5,
        >= 50_000m => 4,
        >= 20_000m => 3,
        >= 5_000m => 2,
        _ => 1,
    };

    // Order matters: the first match wins, so Champions/Loyal shield the
    // broader Potential/AtRisk/Lost buckets from stealing them.
    private static RfmSegment Segment(int r, int f, int m, int ordersCount)
    {
        if (ordersCount <= 0)
        {
            return RfmSegment.New;
        }

        if (r >= 4 && f >= 4 && m >= 4)
        {
            return RfmSegment.Champions;
        }

        if (r >= 3 && f >= 3)
        {
            return RfmSegment.Loyal;
        }

        if (r >= 4)
        {
            return RfmSegment.Potential;
        }

        if (r <= 2 && f >= 3)
        {
            return RfmSegment.AtRisk;
        }

        if (r <= 2 && f <= 2)
        {
            return RfmSegment.Lost;
        }

        return RfmSegment.Regular;
    }
}
