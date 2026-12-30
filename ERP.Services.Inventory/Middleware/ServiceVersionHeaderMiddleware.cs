namespace ERP.Services.Inventory.Middleware;

/// <summary>
/// Stage 32 Крок 2: stamps every response with the service version so the
/// gateway/operators can tell which build answered (plan Крок 2:
/// <c>X-Service-Version</c> header).
/// </summary>
public class ServiceVersionHeaderMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-Service-Version";
    public const string Version = "stage-32";

    public async Task InvokeAsync(HttpContext context)
    {
        context.Response.Headers[HeaderName] = Version;
        await next(context);
    }
}