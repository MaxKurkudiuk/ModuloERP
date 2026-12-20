using ERP.Modules.Delivery.Enums;

namespace ERP.Modules.Delivery.Services;

/// <summary>
/// Carrier-agnostic shipment creation request (Stage 28 step 2). Every client
/// maps it onto its own payload, so changing one carrier's contract touches a
/// single file.
/// </summary>
public sealed class DeliveryShipmentRequest
{
    public string SenderCity { get; set; } = string.Empty;
    public string RecipientCity { get; set; } = string.Empty;
    public string RecipientAddress { get; set; } = string.Empty;
    public string RecipientName { get; set; } = string.Empty;
    public string RecipientPhone { get; set; } = string.Empty;
    public decimal WeightKg { get; set; }
    public decimal Cost { get; set; }
    public string Currency { get; set; } = "UAH";
    public string? Comment { get; set; }
}

/// <summary>What the carrier accepted: its own document id and the ТТН number.</summary>
public sealed record DeliveryShipmentResult(string? ProviderShipmentId, string? TrackingNumber);

/// <summary>One status report from the carrier.</summary>
public sealed record DeliveryStatusResult(
    ShipmentStatus Status,
    string? StatusDescription,
    string? City,
    string? Warehouse,
    DateTime OccurredAt);

/// <summary>
/// Per-call carrier credentials and endpoint, resolved by <c>DeliveryService</c>
/// from the provider row (override) and the <c>Delivery</c> configuration
/// section (default).
/// </summary>
public sealed record DeliveryApiTarget(string ApiKey, string? EndpointUrl);

/// <summary>
/// Maps a carrier's free-text status onto <see cref="ShipmentStatus"/>. The
/// keyword lists cover the wording both carriers use in their documents API;
/// anything unknown stays <see cref="ShipmentStatus.InTransit"/> so a single
/// odd answer never corrupts the shipment state.
/// </summary>
internal static class DeliveryStatusMapping
{
    // Known carrier status codes (exact, case-insensitive) shown in the
    // tracking history as Ukrainian labels. The wire contract is a documented
    // draft (Stage 28), so the table grows as real carrier answers are
    // verified. Free text that does not match passes through unchanged - we
    // never rewrite arbitrary carrier wording; the raw value stays in the
    // service log.
    private static readonly Dictionary<string, string> KnownStatusLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["accepted"] = "Прийнято",
        ["accept"] = "Прийнято",
        ["delivered"] = "Доставлено",
        ["delivery complete"] = "Доставлено",
        ["in transit"] = "В дорозі",
        ["cancelled"] = "Скасовано",
        ["canceled"] = "Скасовано",
    };

    public static ShipmentStatus Map(string? rawStatus)
    {
        if (string.IsNullOrWhiteSpace(rawStatus))
        {
            return ShipmentStatus.InTransit;
        }

        var value = rawStatus.ToLowerInvariant();

        // Negatives come first: "не доставлено" / "not delivered" contain the
        // positive keywords ("достав" / "deliver") and must not read as Delivered.
        if (value.Contains("cancel") || value.Contains("скасов") || value.Contains("відмов"))
        {
            return ShipmentStatus.Cancelled;
        }

        if (value.Contains("не достав") || value.Contains("недостав")
            || value.Contains("не отрим") || value.Contains("не вруч")
            || value.Contains("not deliver") || value.Contains("undeliver")
            || value.Contains("not receiv") || value.Contains("невдал")
            || value.Contains("fail") || value.Contains("error") || value.Contains("problem")
            || value.Contains("damage") || value.Contains("loss") || value.Contains("пошкодж")
            || value.Contains("втрата"))
        {
            return ShipmentStatus.Exception;
        }

        if (value.Contains("deliver") || value.Contains("received")
            || value.Contains("finished") || value.Contains("отрим")
            || value.Contains("достав"))
        {
            return ShipmentStatus.Delivered;
        }

        if (value.Contains("transit") || value.Contains("transfer") || value.Contains("move")
            || value.Contains("дороз"))
        {
            return ShipmentStatus.InTransit;
        }

        if (value.Contains("creat") || value.Contains("regist") || value.Contains("accept")
            || value.Contains("прий"))
        {
            return ShipmentStatus.Created;
        }

        return ShipmentStatus.InTransit;
    }

    /// <summary>
    /// Localizes a known carrier status code for display; anything else
    /// (free text, null) is returned as-is.
    /// </summary>
    public static string? Localize(string? rawStatus)
    {
        if (string.IsNullOrWhiteSpace(rawStatus))
        {
            return rawStatus;
        }

        var trimmed = rawStatus.Trim();
        return KnownStatusLabels.TryGetValue(trimmed, out var label) ? label : trimmed;
    }
}
