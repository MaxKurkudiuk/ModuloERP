namespace ERP.Modules.Inventory.Validators;

/// <summary>
/// Rejects placeholder junk typed during UI testing ("asd", "qweqwe").
/// Shared by the create and update validators (Stage 13.1).
/// </summary>
public static class WarehouseNameGuard
{
    private static readonly HashSet<string> Denied = new(StringComparer.OrdinalIgnoreCase)
    {
        "asd", "asdasd", "qwe", "qwer", "qweqwe", "qweqweqweqwe",
        "qqq", "xyz", "zzz", "111", "123",
    };

    public static bool IsGibberish(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false; // NotEmpty owns emptiness
        }
        var normalized = name.Trim().ToLowerInvariant();
        if (Denied.Contains(normalized))
        {
            return true;
        }
        var symbols = normalized.Where(char.IsLetterOrDigit).ToArray();
        return symbols.Length > 0 && symbols.Distinct().Count() == 1; // "aaaa", "1111"
    }
}
