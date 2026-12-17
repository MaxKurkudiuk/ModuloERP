import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Observable, of, throwError } from 'rxjs';

import {
  OutboxCleanupResult,
  OutboxMessage,
  OutboxPage,
  OutboxProcessNowResult,
  OutboxQuery,
  OutboxStatus,
} from '../../models/outbox.models';
import { OutboxService } from '../../services/outbox';
import { OutboxList } from './outbox-list';

const PROCESSED: OutboxMessage = {
  id: '11111111-1111-1111-1111-111111111111',
  type: 'ERP.Core.Events.OrderCreatedEvent',
  status: 'Processed',
  occurredAt: '2026-12-01T09:00:00Z',
  processedAt: '2026-12-01T09:00:05Z',
  retries: 0,
  maxRetries: 5,
  error: null,
  payload: '{"orderId":5,"total":1500}',
};

const PENDING: OutboxMessage = {
  id: '22222222-2222-2222-2222-222222222222',
  type: 'ERP.Core.Events.StockChangedEvent',
  status: 'Pending',
  occurredAt: '2026-12-02T09:00:00Z',
  processedAt: null,
  retries: 0,
  maxRetries: 5,
  error: null,
  payload: '{}',
};

const FAILED: OutboxMessage = {
  id: '33333333-3333-3333-3333-333333333333',
  type: 'ERP.Core.Events.InvoiceRequestedEvent',
  status: 'Failed',
  occurredAt: '2026-12-03T09:00:00Z',
  processedAt: null,
  retries: 5,
  maxRetries: 5,
  error: 'Помилка доставки',
  payload: '{"invoiceId":9}',
};

describe('OutboxList', () => {
  let component: OutboxList;
  let fixture: ComponentFixture<OutboxList>;

  let rows: OutboxMessage[] = [];
  let totalCount = 0;
  let messageLoads = 0;
  let loadFailure: Error | null = null;
  let lastQuery: OutboxQuery | null = null;
  let retriedId: string | null = null;
  let processNowCalls = 0;
  let cleanupDays: number | null = null;

  let status: OutboxStatus;

  let stub: {
    getStatus: () => Observable<OutboxStatus>;
    getMessages: (query: OutboxQuery) => Observable<OutboxPage>;
    retry: (id: string) => Observable<OutboxMessage>;
    processNow: () => Observable<OutboxProcessNowResult>;
    deleteProcessed: (olderThanDays: number) => Observable<OutboxCleanupResult>;
  };

  beforeEach(async () => {
    rows = [PROCESSED, PENDING, FAILED];
    totalCount = rows.length;
    messageLoads = 0;
    loadFailure = null;
    lastQuery = null;
    retriedId = null;
    processNowCalls = 0;
    cleanupDays = null;
    status = {
      pending: 2,
      failed: 1,
      processed: 7,
      lastProcessedAt: '2026-12-06T18:00:00Z',
      checkedAt: '2026-12-07T09:30:00Z',
    };

    stub = {
      getStatus: () => (loadFailure ? throwError(() => loadFailure) : of(status)),
      getMessages: (query) => {
        messageLoads += 1;
        lastQuery = query;
        return loadFailure
          ? throwError(() => loadFailure)
          : of({
              items: rows,
              totalCount,
              page: query.page ?? 1,
              pageSize: query.pageSize ?? 20,
            });
      },
      retry: (id) => {
        retriedId = id;
        return of({ ...FAILED, id });
      },
      processNow: () => {
        processNowCalls += 1;
        return of({ attempted: 3 });
      },
      deleteProcessed: (days) => {
        cleanupDays = days;
        return of({ deleted: 4, cutoff: '2026-11-30T00:00:00Z' });
      },
    };

    await TestBed.configureTestingModule({
      imports: [OutboxList],
      providers: [{ provide: OutboxService, useValue: stub }],
    }).compileComponents();

    fixture = TestBed.createComponent(OutboxList);
    component = fixture.componentInstance;
    fixture.detectChanges();
    await fixture.whenStable();
  });

  function change(value: string): Event {
    return { target: { value } } as unknown as Event;
  }

  it('renders the status counters and the paged rows', () => {
    expect(component.status()?.pending).toBe(2);

    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('OrderCreatedEvent');
    expect(text).toContain('StockChangedEvent');
    expect(text).toContain('InvoiceRequestedEvent');
    expect(text).toContain('Оброблено');
    expect(text).toContain('Очікує');
    expect(text).toContain('Помилка');
    expect(text).toContain('5 / 5');
    expect(fixture.nativeElement.querySelector('#status-outbox-' + FAILED.id)).not.toBeNull();
  });

  it('filters by processed state and resets to the first page', () => {
    component.page.set(2);

    component.onProcessedChange(change('true'));

    expect(lastQuery?.processed).toBe(true);
    expect(lastQuery?.page).toBe(1);
  });

  it('derives hasActiveFilters and resets the processed filter', () => {
    expect(component.hasActiveFilters()).toBe(false);

    component.onProcessedChange(change('true'));
    expect(component.hasActiveFilters()).toBe(true);

    component.resetFilters();

    expect(component.processedFilter()).toBeNull();
    expect(component.processedFilterValue()).toBe('');
    expect(component.hasActiveFilters()).toBe(false);
    expect(lastQuery?.processed).toBeNull();
  });

  it('pages through the list and reports the range', () => {
    totalCount = 45;
    component.load();
    fixture.detectChanges();

    expect(component.totalPages()).toBe(3);
    expect(component.rangeLabel()).toBe('1–20 з 45');

    component.nextPage();
    expect(component.page()).toBe(2);
    expect(lastQuery?.page).toBe(2);

    component.previousPage();
    expect(component.page()).toBe(1);
  });

  it('shows the pretty-printed payload in a modal', () => {
    component.openPayload(PROCESSED);
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('#modal-outbox-payload')).not.toBeNull();
    expect(component.payloadJson()).toContain('"orderId": 5');
    expect(
      (fixture.nativeElement.querySelector('#outbox-payload-json') as HTMLElement).textContent,
    ).toContain('"total": 1500');
  });

  it('retries a row after confirmation and reloads', () => {
    const loadsBefore = messageLoads;
    component.askRetry(FAILED);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('#modal-outbox-retry')).not.toBeNull();

    component.confirmRetry();

    expect(retriedId).toBe(FAILED.id);
    expect(component.showRetryModal()).toBe(false);
    expect(messageLoads).toBe(loadsBefore + 1);
  });

  it('warns about redelivery when the row was already processed', () => {
    component.askRetry(PROCESSED);
    expect(component.retryMessage()).toContain('ідемпотентні');

    component.askRetry(PENDING);
    expect(component.retryMessage()).toContain('чергу');
  });

  it('runs a publish cycle on demand and reloads', () => {
    const loadsBefore = messageLoads;

    component.processNow();

    expect(processNowCalls).toBe(1);
    expect(messageLoads).toBe(loadsBefore + 1);
  });

  it('cleans processed rows after confirmation with the chosen day count', () => {
    component.openCleanup();
    expect(component.cleanupDays()).toBe(7);

    component.confirmCleanup();
    expect(cleanupDays).toBe(7);

    component.openCleanup();
    component.onCleanupDaysInput(change('0'));
    component.confirmCleanup();
    expect(cleanupDays).toBe(0);
  });

  it('rejects a negative cleanup day count without calling the API', () => {
    component.openCleanup();
    component.onCleanupDaysInput(change('-1'));

    component.confirmCleanup();

    expect(cleanupDays).toBeNull();
    expect(component.cleanupError()).toContain('0 або більше');
  });

  it('shows the empty state when there are no messages', () => {
    rows = [];
    totalCount = 0;
    component.load();
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('#empty-outbox')).not.toBeNull();
  });

  it('surfaces a load error', () => {
    loadFailure = new Error('boom');
    component.load();
    fixture.detectChanges();

    expect(
      (fixture.nativeElement.querySelector('#error-outbox') as HTMLElement).textContent,
    ).toContain('Не вдалося завантажити чергу повідомлень');
  });
});
