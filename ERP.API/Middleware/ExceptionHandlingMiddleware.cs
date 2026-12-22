using System.Net;
using ERP.Core.Exceptions;
using ERP.Messaging.Admin;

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
            // The response may already be streaming (headers sent) — status/body
            // can no longer change, so let the connection abort instead of throwing
            // a second exception out of the middleware.
            if (context.Response.HasStarted)
            {
                throw;
            }

            var (status, title) = ex switch
            {
                InsufficientStockException => (HttpStatusCode.Conflict, "Insufficient stock."),
                InvalidOrderStatusTransitionException => (HttpStatusCode.Conflict, "Invalid status transition."),
                DuplicateResourceException => (HttpStatusCode.Conflict, "Duplicate resource."),
                OperationInProgressException => (HttpStatusCode.Conflict, "Operation in progress."),
                DeliveryApiException => (HttpStatusCode.BadGateway, "Delivery service unavailable."),
                // Defense in depth: the messaging controller already catches it
                // and answers 503 with a Ukrainian message (Крок 7).
                MessagingUnavailableException => (HttpStatusCode.ServiceUnavailable, "Messaging broker unavailable."),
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
