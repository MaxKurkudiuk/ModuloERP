namespace ERP.Core.Exceptions;

/// <summary>
/// Thrown when an operation is already running and a second concurrent run is
/// refused (the analytics read-model rebuild is the first user). This is a
/// client-visible conflict - the caller can retry after the running operation
/// finishes - so the API maps it to 409 Conflict rather than 500.
/// </summary>
public class OperationInProgressException(string message) : Exception(message);
