using ERP.Core.Events;
using ERP.Modules.Finance.Services;
using MediatR;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Finance.EventHandlers;

/// <summary>
/// Issues the fiscal receipt when Sales commits an order moving to Paid
/// (Stage 28 step 3). The trigger rides the existing Stage 23 outbox
/// (<see cref="OrderStatusChangedCommittedEvent"/>), so Sales needs no change
/// and delivery is retried automatically.
/// </summary>
/// <remarks>
/// Known provider failures never reach here as exceptions:
/// <see cref="IFiscalService.IssueReceiptAsync"/> stores them as a Failed
/// receipt row (reissue via the API). Anything else (a DB hiccup, a missing
/// order) is rethrown on purpose - unlike the CRM handler, which swallows and
/// relies on reconcile, the outbox retry (plus the Admin outbox endpoints) is
/// the fiscal repair path. A racing duplicate is self-healing: the retry's
/// idempotency pre-check finds the row the first attempt inserted.
/// </remarks>
public class OrderStatusChangedCommittedEventHandler(
    IFiscalService fiscal,
    ILogger<OrderStatusChangedCommittedEventHandler> logger)
    : INotificationHandler<OrderStatusChangedCommittedEvent>
{
    private readonly IFiscalService _fiscal = fiscal;
    private readonly ILogger<OrderStatusChangedCommittedEventHandler> _logger = logger;

    public async Task Handle(OrderStatusChangedCommittedEvent notification, CancellationToken cancellationToken)
    {
        // Stage 31 Крок 2 (ADR 0003): the legacy event already carries the
        // status as a string — compare against the contract value, never a
        // Sales enum.
        if (!string.Equals(notification.NewStatus, "Paid", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _logger.LogInformation(
            "Замовлення {OrderId} переведено у Paid; створюю фіскальний чек.", notification.OrderId);

        await _fiscal.IssueReceiptAsync(notification.OrderId, cancellationToken);
    }
}
