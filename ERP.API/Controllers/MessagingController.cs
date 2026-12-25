using ERP.Messaging.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.API.Controllers;

/// <summary>
/// Admin monitoring and dead-letter recovery for the integration bus
/// (Stage 30 Крок 7): queue depths and consumer counts (RabbitMQ Management
/// API), dead-letter queue peek, per-message replay (re-publish to the
/// original consumer queue) and discard (drop from the DLQ). Admin only -
/// these endpoints expose event payloads and can redeliver messages.
/// Broker connectivity failures are mapped to 503 with a Ukrainian message
/// instead of leaking a raw 500 (Крок 8 checklist item).
/// </summary>
[ApiController]
[Route("api/v1/core/messaging")]
[Authorize(Roles = "Admin")]
public class MessagingController(IMessagingAdminService messaging) : ControllerBase
{
    private readonly IMessagingAdminService _messaging = messaging;

    /// <summary>Every queue in the configured vhost: ready/unacked depth + consumer count.</summary>
    [HttpGet("queues")]
    public async Task<ActionResult<IReadOnlyList<QueueSnapshotDto>>> GetQueues(CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _messaging.GetQueuesAsync(cancellationToken));
        }
        catch (MessagingUnavailableException)
        {
            return BrokerUnavailable();
        }
    }

    /// <summary>
    /// Messages sitting in one queue - typically a <c>_error</c> dead-letter
    /// queue. The peek is non-destructive: held messages are requeued before
    /// the response is returned.
    /// </summary>
    [HttpGet("dlq")]
    public async Task<ActionResult<IReadOnlyList<DlqMessageDto>>> GetDlqMessages(
        [FromQuery] string queue, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(queue))
        {
            return BadRequest(new { message = "Не вказано чергу (параметр queue)." });
        }

        try
        {
            // Existence check through the Management API first: AMQP basic.get
            // on a missing queue faults the channel, so the listing answers 404
            // before it ever opens an AMQP connection.
            var queues = await _messaging.GetQueuesAsync(cancellationToken);
            if (!queues.Any(q => string.Equals(q.Name, queue, StringComparison.Ordinal)))
            {
                return NotFound(new { message = $"Черга з назвою {queue} не знайдено." });
            }

            return Ok(await _messaging.GetDlqMessagesAsync(queue, cancellationToken));
        }
        catch (MessagingUnavailableException)
        {
            return BrokerUnavailable();
        }
    }

    /// <summary>
    /// Re-publishes the dead-lettered message to its original consumer queue
    /// (the error queue minus the <c>_error</c> suffix), preserving its
    /// properties; the message leaves the DLQ either way.
    /// </summary>
    [HttpPost("dlq/{id:guid}/replay")]
    public async Task<ActionResult> Replay(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            var replayed = await _messaging.ReplayAsync(id, cancellationToken);
            return replayed
                ? Ok(new { message = $"Повідомлення з Id={id} відправлено на повторну обробку." })
                : NotFound(new { message = $"Повідомлення з Id={id} у чергах помилок не знайдено." });
        }
        catch (MessagingUnavailableException)
        {
            return BrokerUnavailable();
        }
    }

    /// <summary>Removes the message from the dead-letter queue without replaying it.</summary>
    [HttpPost("dlq/{id:guid}/discard")]
    public async Task<ActionResult> Discard(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            var discarded = await _messaging.DiscardAsync(id, cancellationToken);
            return discarded
                ? Ok(new { message = $"Повідомлення з Id={id} видалено з черги помилок." })
                : NotFound(new { message = $"Повідомлення з Id={id} у чергах помилок не знайдено." });
        }
        catch (MessagingUnavailableException)
        {
            return BrokerUnavailable();
        }
    }

    /// <summary>503 + Ukrainian text for any broker connectivity failure.</summary>
    private ObjectResult BrokerUnavailable() => StatusCode(
        StatusCodes.Status503ServiceUnavailable,
        new { message = "Не вдалося звернутися до RabbitMQ. Перевірте, що брокер запущений і доступний." });
}
