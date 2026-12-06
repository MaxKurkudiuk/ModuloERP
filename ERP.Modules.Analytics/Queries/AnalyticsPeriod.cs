namespace ERP.Modules.Analytics.Queries;

/// <summary>
/// Shared period handling for the Stage 24 chart queries: normalizes the
/// client bounds to UTC and defaults them to the current UTC month, so every
/// chart on the dashboard buckets the same window.
/// </summary>
internal static class AnalyticsPeriod
{
    /// <summary>First instant of the UTC month that contains <paramref name="value"/>.</summary>
    internal static DateTime MonthStart(DateTime value) =>
        new(value.Year, value.Month, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Resolves the requested window. Both bounds are inclusive; when
    /// <paramref name="to"/> is a bare date (midnight, as an HTML date input
    /// sends it) it is widened to the end of that day, otherwise "to today"
    /// would silently drop today's orders.
    /// </summary>
    internal static (DateTime From, DateTime To) Resolve(DateTime? from, DateTime? to)
    {
        var now = DateTime.UtcNow;
        var resolvedFrom = from.HasValue ? EnsureUtc(from.Value) : MonthStart(now);

        var resolvedTo = to.HasValue ? EnsureUtc(to.Value) : now;
        if (to.HasValue && resolvedTo.TimeOfDay == TimeSpan.Zero)
        {
            resolvedTo = resolvedTo.AddDays(1).AddTicks(-1);
        }

        if (resolvedTo < resolvedFrom)
        {
            throw new InvalidOperationException(
                "Дата початку періоду не може бути пізніше дати завершення.");
        }

        return (resolvedFrom, resolvedTo);
    }

    // A bare "2026-10-16T00:00:00" from the client has Kind=Unspecified;
    // Npgsql rejects that against timestamptz, so treat it as UTC.
    internal static DateTime EnsureUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };
}
