namespace ERP.Modules.CRM.Services;

/// <summary>
/// Normalizes Ukrainian phone numbers to the single stored shape
/// <c>+380XXXXXXXXX</c> (13 characters). Accepts <c>0XXXXXXXXX</c>,
/// <c>380XXXXXXXXX</c>, <c>+380XXXXXXXXX</c>, a bare 9-digit national number,
/// and any separators (spaces, dashes, parentheses, dots).
/// <para>
/// Storing one canonical shape is what makes the unique index on
/// <c>Customers.Phone</c> meaningful: <c>067 123 45 67</c> and
/// <c>+380671234567</c> must collide.
/// </para>
/// </summary>
public static class PhoneNormalizer
{
    private const string CountryPrefix = "+380";
    private const int NationalLength = 9;

    public static bool TryNormalize(string? raw, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var digits = new string(raw.Where(char.IsAsciiDigit).ToArray());

        string national;
        if (digits.Length == 12 && digits.StartsWith("380", StringComparison.Ordinal))
        {
            national = digits[3..];
        }
        else if (digits.Length == 10 && digits[0] == '0')
        {
            national = digits[1..];
        }
        else if (digits.Length == NationalLength)
        {
            national = digits;
        }
        else
        {
            return false;
        }

        if (national.Length != NationalLength)
        {
            return false;
        }

        normalized = CountryPrefix + national;
        return true;
    }

    /// <summary>
    /// Normalizes or throws. Callers validate first, so a failure here means the
    /// validator and this helper disagree - a bug, not a client error.
    /// </summary>
    public static string Normalize(string? raw) =>
        TryNormalize(raw, out var normalized)
            ? normalized
            : throw new InvalidOperationException("Некоректний номер телефону.");
}
