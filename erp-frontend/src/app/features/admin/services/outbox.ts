import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiService } from '../../../core/services/api.service';
import {
  OutboxCleanupResult,
  OutboxMessage,
  OutboxPage,
  OutboxProcessNowResult,
  OutboxQuery,
  OutboxStatus,
} from '../models/outbox.models';

// Transactional-outbox admin API (Stage 23 backend, Stage 25 page). Read plus
// the three recovery actions; the API is Admin-only.
@Injectable({
  providedIn: 'root',
})
export class OutboxService {
  private readonly api = inject(ApiService);

  getMessages(query: OutboxQuery = {}): Observable<OutboxPage> {
    return this.api.get<OutboxPage>('core/outbox', {
      processed: query.processed,
      page: query.page,
      pageSize: query.pageSize,
    });
  }

  getStatus(): Observable<OutboxStatus> {
    return this.api.get<OutboxStatus>('core/outbox/status');
  }

  retry(id: string): Observable<OutboxMessage> {
    return this.api.post<OutboxMessage>(`core/outbox/${id}/retry`, {});
  }

  processNow(): Observable<OutboxProcessNowResult> {
    return this.api.post<OutboxProcessNowResult>('core/outbox/process-now', {});
  }

  // ApiService.delete has no query map, so the only parameter goes inline.
  deleteProcessed(olderThanDays: number): Observable<OutboxCleanupResult> {
    return this.api.delete<OutboxCleanupResult>(
      `core/outbox/processed?olderThanDays=${olderThanDays}`,
    );
  }
}
