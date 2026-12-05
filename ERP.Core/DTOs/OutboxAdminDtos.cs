namespace ERP.Core.DTOs;

/// <summary>
/// Admin view of one <c>core."OutboxMessages"</c> row (Stage 23, Step 5).
/// <see cref="Status"/> is derived: <c>Processed</c> when a publish succeeded,
/// <c>Failed</c> once the retry limit is reached, otherwise <c>Pending</c>.
/// </summary>
public class OutboxMessageDto
{
    public Guid Id { get; set; }
    public string Type { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTime OccurredAt { get; set; }
    public DateTime? ProcessedAt { get; set; }
    public int Retries { get; set; }
    public int MaxRetries { get; set; }
    public string? Error { get; set; }

    /// <summary>Serialized event payload, kept for diagnosing a failed row.</summary>
    public string Payload { get; set; } = string.Empty;
}

/// <summary>
/// One page of outbox rows. Core has no dependency on the module paging DTOs,
/// so the shape is local to the admin endpoint.
/// </summary>
public class OutboxPageDto
{
    public IReadOnlyList<OutboxMessageDto> Items { get; set; } = Array.Empty<OutboxMessageDto>();
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}

/// <summary>Query string of <c>GET /api/core/outbox</c>.</summary>
public class OutboxQuery
{
    /// <summary><c>null</c> returns every row; <c>true</c>/<c>false</c> filters by processed state.</summary>
    public bool? Processed { get; set; }

    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
}

/// <summary>Delivery counters for <c>GET /api/core/outbox/status</c>.</summary>
public class OutboxStatusDto
{
    public int Pending { get; set; }
    public int Failed { get; set; }
    public int Processed { get; set; }
    public DateTime? LastProcessedAt { get; set; }
    public DateTime CheckedAt { get; set; }
}

/// <summary>Result of <c>POST /api/core/outbox/process-now</c>.</summary>
public class OutboxProcessNowDto
{
    /// <summary>Rows the processor attempted in this cycle.</summary>
    public int Attempted { get; set; }
}

/// <summary>Result of <c>DELETE /api/core/outbox/processed</c>.</summary>
public class OutboxCleanupDto
{
    public int Deleted { get; set; }
    public DateTime Cutoff { get; set; }
}
