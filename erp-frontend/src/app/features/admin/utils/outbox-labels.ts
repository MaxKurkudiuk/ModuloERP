// Labels and badge variants for the outbox admin page. The message status is
// already a stable English string; the event type is a full CLR name, so the
// table shows only the final segment.

import { OutboxMessageStatus } from '../models/outbox.models';

export function outboxStatusLabel(status: OutboxMessageStatus): string {
  switch (status) {
    case 'Processed':
      return 'Оброблено';
    case 'Failed':
      return 'Помилка';
    case 'Pending':
      return 'Очікує';
    default:
      return status;
  }
}

export function outboxStatusBadgeClass(status: OutboxMessageStatus): string {
  switch (status) {
    case 'Processed':
      return 'erp-badge--success';
    case 'Failed':
      return 'erp-badge--danger';
    case 'Pending':
      return 'erp-badge--warning';
    default:
      return 'erp-badge--neutral';
  }
}

// "ERP.Core.Events.OrderCreatedEvent" → "OrderCreatedEvent".
export function shortEventType(type: string): string {
  const lastDot = type.lastIndexOf('.');
  return lastDot === -1 ? type : type.slice(lastDot + 1);
}
