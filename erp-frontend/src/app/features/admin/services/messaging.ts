import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiService } from '../../../core/services/api.service';
import { DlqMessage, MessagingAction, QueueSnapshot } from '../models/messaging.models';

// RabbitMQ admin API (Stage 30 Крок 7 backend, Крок 8 page): queue depths via
// the Management API, dead-letter peek/replay/discard over AMQP. The API is
// Admin-only; a stopped broker answers 503 with a Ukrainian message.
@Injectable({
  providedIn: 'root',
})
export class MessagingService {
  private readonly api = inject(ApiService);

  getQueues(): Observable<QueueSnapshot[]> {
    return this.api.get<QueueSnapshot[]>('core/messaging/queues');
  }

  getDlqMessages(queue: string): Observable<DlqMessage[]> {
    return this.api.get<DlqMessage[]>('core/messaging/dlq', { queue });
  }

  replay(messageId: string): Observable<MessagingAction> {
    return this.api.post<MessagingAction>(`core/messaging/dlq/${messageId}/replay`, {});
  }

  discard(messageId: string): Observable<MessagingAction> {
    return this.api.post<MessagingAction>(`core/messaging/dlq/${messageId}/discard`, {});
  }
}
