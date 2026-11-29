using MediatR;

namespace ERP.Core.CQRS;

/// <summary>
/// Marker for read-side queries (Stage 22). Handlers remain
/// <c>IRequestHandler&lt;TQuery, TResponse&gt;</c>; the marker keeps queries
/// distinguishable from commands in the CQRS pipeline and lets
/// <c>LoggingBehavior</c> continue to log every <c>Send</c>.
/// </summary>
public interface IQuery<out TResponse> : IRequest<TResponse>;
