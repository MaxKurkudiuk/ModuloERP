using System.Text.Json;

namespace ERP.Gateway.Middleware;

/// <summary>
/// Stage 32 Крок 1: one writer for every gateway-generated error so 401/403,
/// 429, 500 and 502 share the ERP <c>application/problem+json</c> shape and
/// Ukrainian texts.
/// </summary>
public static class GatewayProblemWriter
{
    public const string ContentType = "application/problem+json";

    public static Task WriteAsync(
        HttpResponse response,
        int statusCode,
        string title,
        string detail)
    {
        response.StatusCode = statusCode;
        response.ContentType = ContentType;
        var json = JsonSerializer.Serialize(
            new { title, status = statusCode, detail },
            JsonSerializerOptions.Web);
        return response.WriteAsync(json);
    }
}
