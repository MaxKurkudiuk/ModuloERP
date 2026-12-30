using System.Net;
using ERP.Core.Exceptions;
using ERP.Messaging.Admin;

namespace ERP.Services.Inventory.Middleware;

/// <summary>
/// Stage 32 Крок 2: domain exceptions become Ukrainian <c>application/problem+json</c>
/// with the same status codes the monolith used for the Inventory endpoints
/// (404/400/409), so the extracted service is a drop-in for the gateway.
/// </summary>
public class ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
{
    private readonly RequestDelegate _next = next;
    private readonly ILogger<ExceptionHandlingMiddleware> _logger = logger;

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // Client disconnected; no response to write.
            return;
        }
        catch (Exception ex) when (context.Response.HasStarted is false)
        {
            _logger.LogError(ex, "Unhandled exception in the Inventory service.");

            // Only domain exceptions carry a client-safe message; infrastructure
            // failures (DB, EF, socket) must not leak host/schema/constraint text.
            var (status, title, detail) = ex switch
            {
                InsufficientStockException => (HttpStatusCode.Conflict, "Insufficient stock.", ex.Message),
                InvalidOrderStatusTransitionException => (HttpStatusCode.Conflict, "Invalid status transition.", ex.Message),
                DuplicateResourceException => (HttpStatusCode.Conflict, "Duplicate resource.", ex.Message),
                OperationInProgressException => (HttpStatusCode.Conflict, "Operation in progress.", ex.Message),
                MessagingUnavailableException => (HttpStatusCode.ServiceUnavailable, "Messaging broker unavailable.", ex.Message),
                KeyNotFoundException => (HttpStatusCode.NotFound, "Resource not found.", ex.Message),
                InvalidOperationException => (HttpStatusCode.BadRequest, "Invalid operation.", ex.Message),
                _ => (
                    HttpStatusCode.InternalServerError,
                    "An unexpected error occurred.",
                    "Сталася непередбачена помилка. Спробуйте пізніше."),
            };

            context.Response.StatusCode = (int)status;
            context.Response.ContentType = "application/problem+json";
            await context.Response.WriteAsJsonAsync(new
            {
                title,
                status = (int)status,
                detail,
            });
        }
    }
}