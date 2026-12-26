using ERP.API.Services;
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
[Route("api/v1/core/outbox")]
[Authorize(Roles = "Admin")]
public class OutboxesController(
    IOutboxAdminService outbox,
    IBusOutboxStatusService busOutbox) : ControllerBase
{
    private readonly IOutboxAdminService _outbox = outbox;
    private readonly IBusOutboxStatusService _busOutbox = busOutbox;

    /// <summary>Paged messages, newest first; <c>processed</c> filters the state.</summary>
    [HttpGet]
    public async Task<ActionResult<OutboxPageDto>> GetMessages(
        [FromQuery] OutboxQuery query, CancellationToken cancellationToken)
        => Ok(await _outbox.GetMessagesAsync(query, cancellationToken));

    /// <summary>
    /// Pending, failed and processed counters plus the last successful publish
    /// for the Stage 23 journal, and — since Stage 30 Крок 4 — the per-context
    /// MassTransit bus outbox counters under <c>contexts</c>.
    /// </summary>
    [HttpGet("status")]
    public async Task<ActionResult<OutboxStatusDto>> GetStatus(CancellationToken cancellationToken)
    {
        var status = await _outbox.GetStatusAsync(cancellationToken);
        status.Contexts = await _busOutbox.GetContextStatusAsync(cancellationToken);
        return Ok(status);
    }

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
