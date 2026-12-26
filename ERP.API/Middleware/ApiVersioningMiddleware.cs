using System.Text.RegularExpressions;

namespace ERP.API.Middleware;

/// <summary>
/// Stage 31 Крок 6: API version prefix. Controllers declare canonical
/// <c>/api/v1/...</c> routes; this middleware rewrites the compatibility
/// alias <c>/api/...</c> onto <c>/api/v1/...</c> before endpoint routing, so
/// the Angular app, the containerized nginx proxy, and every existing client
/// keep working unchanged while a gateway can route by the <c>/api/v1</c>
/// prefix.
/// <para>
/// Paths that already carry a version segment (<c>/api/v2/...</c>) pass
/// through untouched — a future version must never be silently folded into
/// v1. Non-<c>/api</c> paths (health, metrics, swagger) are unaffected.
/// Runs ahead of the explicit <c>UseRouting()</c> in Program.cs so the
/// rewrite is applied before endpoint matching.
/// </para>
/// </summary>
public partial class ApiVersioningMiddleware(RequestDelegate next)
{
    [GeneratedRegex(@"^v\d+$", RegexOptions.IgnoreCase)]
    private static partial Regex VersionSegment();

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path;
        if (path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase, out var remainder))
        {
            // StartsWithSegments matches whole segments, so /apiary/... never
            // reaches here. remainder is everything after "/api" (possibly empty).
            var first = remainder.Value?
                .Trim('/')
                .Split('/', StringSplitOptions.RemoveEmptyEntries);

            if (first is null || first.Length == 0 || !VersionSegment().IsMatch(first[0]))
                context.Request.Path = new PathString("/api/v1") + remainder;
        }

        await next(context);
    }
}
