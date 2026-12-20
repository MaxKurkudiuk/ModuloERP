namespace ERP.Modules.Delivery.Enums;

/// <summary>
/// Known delivery service providers (Stage 28). Stored as string; adding a
/// new carrier later is a code change plus a registry row.
/// </summary>
public enum DeliveryProviderCode
{
    NovaPoshta,
    UkrPoshta,
}
