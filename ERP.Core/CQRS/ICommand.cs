using MediatR;

namespace ERP.Core.CQRS;

/// <summary>
/// Marker for write-side commands (Stage 22). Handlers remain
/// <c>IRequestHandler&lt;TCommand, TResponse&gt;</c>; the marker mirrors
/// <see cref="IQuery{TResponse}"/> so the CQRS boundary is explicit - a request
/// that changes state is never a query - and <c>LoggingBehavior</c> continues
/// to log every <c>Send</c>.
/// </summary>
public interface ICommand<out TResponse> : IRequest<TResponse>;
