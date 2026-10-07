using System.Net;

namespace ERP.API.Middleware;

public class ExceptionHandlingMiddleware(RequestDelegate next)
{
    private readonly RequestDelegate _next = next;

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (Exception ex)
        {
            var (status, title) = ex switch
            {
                KeyNotFoundException => (HttpStatusCode.NotFound, "Resource not found."),
                InvalidOperationException => (HttpStatusCode.BadRequest, "Invalid operation."),
                _ => (HttpStatusCode.InternalServerError, "An unexpected error occurred."),
            };

            context.Response.StatusCode = (int)status;
            context.Response.ContentType = "application/problem+json";
            await context.Response.WriteAsJsonAsync(new
            {
                title,
                status = (int)status,
                detail = ex.Message,
            });
        }
    }
}
