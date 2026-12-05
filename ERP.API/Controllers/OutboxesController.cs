using ERP.Core.DTOs;
using ERP.Core.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.API.Controllers;

/// <summary>
/// Admin monitoring and recovery for the transactional outbox (Stage 23, Step 5):
/// list pending/processed rows, read the backlog counters, requeue a failed row,
/// run a publish cycle immediately and purge the processed archive. Admin only -
/// these endpoints expose event payloads and can redeliver messages.
/// </summary>
[ApiController]
[Route("api/core/outbox")]
[Authorize(Roles = "Admin")]
public class OutboxesController(IOutboxAdminService outbox) : ControllerBase
{
    private readonly IOutboxAdminService _outbox = outbox;

    /// <summary>Paged messages, newest first; <c>processed</c> filters the state.</summary>
    [HttpGet]
    public async Task<ActionResult<OutboxPageDto>> GetMessages(
        [FromQuery] OutboxQuery query, CancellationToken cancellationToken)
        => Ok(await _outbox.GetMessagesAsync(query, cancellationToken));

    /// <summary>Pending, failed and processed counters plus the last successful publish.</summary>
    [HttpGet("status")]
    public async Task<ActionResult<OutboxStatusDto>> GetStatus(CancellationToken cancellationToken)
        => Ok(await _outbox.GetStatusAsync(cancellationToken));

    /// <summary>Requeues one row; a processed row is replayed (consumers are idempotent).</summary>
    [HttpPost("{id:guid}/retry")]
    public async Task<ActionResult<OutboxMessageDto>> Retry(
        Guid id, CancellationToken cancellationToken)
    {
        var message = await _outbox.RetryAsync(id, cancellationToken);
        return message is null
            ? NotFound(new { message = "Повідомлення Outbox не знайдено." })
            : Ok(message);
    }

    /// <summary>Runs one publish cycle now instead of waiting for the poll interval.</summary>
    [HttpPost("process-now")]
    public async Task<ActionResult<OutboxProcessNowDto>> ProcessNow(
        CancellationToken cancellationToken)
        => Ok(await _outbox.ProcessNowAsync(cancellationToken));

    /// <summary>Deletes processed rows older than <c>olderThanDays</c> (default 7, 0 = all).</summary>
    [HttpDelete("processed")]
    public async Task<ActionResult<OutboxCleanupDto>> DeleteProcessed(
        [FromQuery] int olderThanDays = 7, CancellationToken cancellationToken = default)
        => Ok(await _outbox.DeleteProcessedAsync(olderThanDays, cancellationToken));
}
