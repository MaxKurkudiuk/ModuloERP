namespace ERP.Core.Exceptions;

/// <summary>
/// Thrown when a create/update would violate a uniqueness constraint the caller
/// can fix (a duplicate customer phone or email). This is a client error, so the
/// API maps it to 409 Conflict rather than 500 - the frontend picker relies on
/// 409 to tell "this phone already belongs to another customer" apart from a
/// generic validation failure.
/// </summary>
public class DuplicateResourceException(string message) : Exception(message);
