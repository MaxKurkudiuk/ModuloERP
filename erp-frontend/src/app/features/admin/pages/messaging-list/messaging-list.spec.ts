import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Observable, Subject, of, throwError } from 'rxjs';

import { ToastService } from '../../../../core/services/toast.service';
import { DlqMessage, MessagingAction, QueueSnapshot } from '../../models/messaging.models';
import { MessagingService } from '../../services/messaging';
import { MessagingList } from './messaging-list';

const WORKING_QUEUE: QueueSnapshot = {
  name: 'orders.created',
  isErrorQueue: false,
  ready: 5,
  unacked: 0,
  total: 5,
  consumers: 2,
};

const ERROR_QUEUE: QueueSnapshot = {
  name: 'integration.errors',
  isErrorQueue: true,
  ready: 3,
  unacked: 1,
  total: 4,
  consumers: 0,
};

const REPLAYED_ID = 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa';
const RAW_ID = 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb';

const DLQ_JSON: DlqMessage = {
  messageId: REPLAYED_ID,
  queue: ERROR_QUEUE.name,
  contentType: 'application/json',
  messageType: 'ERP.Core.Events.OrderCreatedEvent',
  routingKey: 'orders.created',
  enqueuedAt: '2026-12-01T09:00:00Z',
  payloadPreview: '{"orderId":5,"total":1500}',
};

const DLQ_RAW: DlqMessage = {
  messageId: RAW_ID,
  queue: ERROR_QUEUE.name,
  contentType: 'text/plain',
  messageType: null,
  routingKey: null,
  enqueuedAt: null,
  payloadPreview: 'зламаний текст без JSON',
};

const DLQ_NO_ID: DlqMessage = {
  messageId: null,
  queue: ERROR_QUEUE.name,
  contentType: null,
  messageType: null,
  routingKey: null,
  enqueuedAt: null,
  payloadPreview: null,
};

const REPLAY_RESULT: MessagingAction = {
  message: 'Повідомлення повторено з черги помилок.',
};
const DISCARD_RESULT: MessagingAction = {
  message: 'Повідомлення видалено з черги помилок.',
};

describe('MessagingList', () => {
  let component: MessagingList;
  let fixture: ComponentFixture<MessagingList>;

  let queuesData: QueueSnapshot[];
  let queueLoads = 0;
  let queuesFailure: unknown | null = null;
  let dlqCalls: string[] = [];
  let dlqData: DlqMessage[];
  let dlqFailure: unknown | null = null;
  // Per-queue override for the race tests (slow Subject for one queue,
  // synchronous of(...) for another); null = the default dlqData path.
  let dlqOverride: ((queue: string) => Observable<DlqMessage[]>) | null = null;
  let replayCalls: string[] = [];
  let replayResult: Observable<MessagingAction> | null = null;
  let discardCalls: string[] = [];
  let discardResult: Observable<MessagingAction> | null = null;

  let stub: {
    getQueues: () => Observable<QueueSnapshot[]>;
    getDlqMessages: (queue: string) => Observable<DlqMessage[]>;
    replay: (id: string) => Observable<MessagingAction>;
    discard: (id: string) => Observable<MessagingAction>;
  };

  // The real root ToastService is used (same as the outbox/fiscal specs);
  // tests assert on the signal contents instead of stubbing show().
  function toastTexts(): string[] {
    return TestBed.inject(ToastService)
      .toasts()
      .map((t) => t.message);
  }

  // Queue names contain dots, so dynamic ids are queried by attribute
  // selector — `#btn-messaging-dlq-integration.errors` would parse as a
  // class selector instead.
  function byId(id: string): Element | null {
    return fixture.nativeElement.querySelector(`[id="${id}"]`);
  }

  beforeEach(async () => {
    queuesData = [WORKING_QUEUE, ERROR_QUEUE];
    queueLoads = 0;
    queuesFailure = null;
    dlqCalls = [];
    dlqData = [DLQ_JSON, DLQ_RAW];
    dlqFailure = null;
    dlqOverride = null;
    replayCalls = [];
    replayResult = null;
    discardCalls = [];
    discardResult = null;

    stub = {
      getQueues: () => {
        queueLoads += 1;
        return queuesFailure ? throwError(() => queuesFailure) : of(queuesData);
      },
      getDlqMessages: (queue) => {
        dlqCalls.push(queue);
        if (dlqOverride) {
          return dlqOverride(queue);
        }
        return dlqFailure ? throwError(() => dlqFailure) : of(dlqData);
      },
      replay: (id) => {
        replayCalls.push(id);
        return replayResult ?? of(REPLAY_RESULT);
      },
      discard: (id) => {
        discardCalls.push(id);
        return discardResult ?? of(DISCARD_RESULT);
      },
    };

    await TestBed.configureTestingModule({
      imports: [MessagingList],
      providers: [{ provide: MessagingService, useValue: stub }],
    }).compileComponents();

    fixture = TestBed.createComponent(MessagingList);
    component = fixture.componentInstance;
    fixture.detectChanges();
    await fixture.whenStable();
  });

  it('loads the queues on init and renders both queue types', () => {
    expect(queueLoads).toBe(1);
    expect(component.queues()).toEqual(queuesData);
    expect(component.isLoadingQueues()).toBe(false);

    expect(byId('page-messaging')).not.toBeNull();
    expect((byId('heading-messaging') as HTMLElement).textContent).toContain(
      'Черги RabbitMQ',
    );
    expect(byId('table-messaging-queues')).not.toBeNull();

    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('DLQ');
    expect(text).toContain('Робоча');
    expect(text).toContain(WORKING_QUEUE.name);
    expect(text).toContain(ERROR_QUEUE.name);
  });

  it('shows the skeleton while the queues are loading', () => {
    component.isLoadingQueues.set(true);
    fixture.detectChanges();

    expect(byId('loading-messaging')).not.toBeNull();
    expect(byId('table-messaging-queues')).toBeNull();
  });

  it('surfaces the backend {message} text on a load failure, not the fallback', () => {
    queuesFailure = {
      error: { message: 'Не вдалося звернутися до RabbitMQ: брокер недоступний.' },
    };

    component.load();
    fixture.detectChanges();

    expect(component.queueLoadError()).toBe(
      'Не вдалося звернутися до RabbitMQ: брокер недоступний.',
    );
    expect(component.isLoadingQueues()).toBe(false);
    const banner = (byId('error-messaging') as HTMLElement).textContent ?? '';
    expect(banner).toContain('Не вдалося звернутися до RabbitMQ: брокер недоступний.');
    expect(banner).not.toContain('Не вдалося завантажити черги RabbitMQ.');
  });

  it('falls back to the Ukrainian default when the failure carries nothing readable', () => {
    queuesFailure = new Error('boom');

    component.load();
    fixture.detectChanges();

    expect(component.queueLoadError()).toBe('Не вдалося завантажити черги RabbitMQ.');
  });

  it('shows the empty state when there are no queues', () => {
    queuesData = [];
    component.load();
    fixture.detectChanges();

    expect(byId('empty-messaging-queues')).not.toBeNull();
    expect(byId('table-messaging-queues')).not.toBeNull();
  });

  it('only offers the DLQ panel for error queues', () => {
    expect(byId(`btn-messaging-dlq-${ERROR_QUEUE.name}`)).not.toBeNull();
    expect(byId(`btn-messaging-dlq-${WORKING_QUEUE.name}`)).toBeNull();

    const rows = Array.from(
      (byId('table-messaging-queues') as HTMLElement).querySelectorAll('tbody tr'),
    ) as HTMLElement[];
    const workingRow = rows.find((row) => row.textContent?.includes(WORKING_QUEUE.name));
    expect(workingRow?.textContent).toContain('—');
  });

  it('opens the DLQ panel for an error queue and closes it again', () => {
    component.openQueue(ERROR_QUEUE);
    fixture.detectChanges();

    expect(component.selectedQueue()).toBe(ERROR_QUEUE.name);
    expect(dlqCalls).toEqual([ERROR_QUEUE.name]);
    expect(component.dlqMessages()).toEqual(dlqData);
    expect(component.isLoadingDlq()).toBe(false);
    expect(byId('section-messaging-dlq')).not.toBeNull();
    expect(byId('table-messaging-dlq')).not.toBeNull();
    // The preview button carries an accessible label (review finding).
    expect(
      fixture.nativeElement.querySelector('button[aria-label="Переглянути payload"]'),
    ).not.toBeNull();

    component.closeDlq();
    fixture.detectChanges();

    expect(component.selectedQueue()).toBeNull();
    expect(component.dlqMessages()).toEqual([]);
    expect(component.dlqError()).toBeNull();
    expect(byId('section-messaging-dlq')).toBeNull();
  });

  it('surfaces a DLQ load failure in the panel banner', () => {
    dlqFailure = { error: { message: 'Черга не знайдена.' } };

    component.openQueue(ERROR_QUEUE);
    fixture.detectChanges();

    expect(component.dlqError()).toBe('Черга не знайдена.');
    expect((byId('error-messaging-dlq') as HTMLElement).textContent).toContain(
      'Черга не знайдена.',
    );
  });

  it('shows the empty state when the open queue has no dead letters', () => {
    dlqData = [];
    component.openQueue(ERROR_QUEUE);
    fixture.detectChanges();

    expect(byId('empty-messaging-dlq')).not.toBeNull();
  });

  it('ignores a stale DLQ answer after the panel moved to another queue', () => {
    const slowA = new Subject<DlqMessage[]>();
    const msgA: DlqMessage = { ...DLQ_NO_ID, messageId: 'A1', queue: 'queue-a' };
    const msgB: DlqMessage = { ...DLQ_NO_ID, messageId: 'B1', queue: 'queue-b' };
    const queueA: QueueSnapshot = {
      name: 'queue-a',
      isErrorQueue: true,
      ready: 0,
      unacked: 0,
      total: 0,
      consumers: 0,
    };
    const queueB: QueueSnapshot = {
      name: 'queue-b',
      isErrorQueue: true,
      ready: 0,
      unacked: 0,
      total: 0,
      consumers: 0,
    };
    dlqOverride = (queue) => (queue === 'queue-a' ? slowA.asObservable() : of([msgB]));

    component.openQueue(queueA);
    expect(component.isLoadingDlq()).toBe(true);

    // B resolves synchronously while A is still in flight.
    component.openQueue(queueB);
    fixture.detectChanges();

    expect(component.selectedQueue()).toBe('queue-b');
    expect(component.dlqMessages()).toEqual([msgB]);
    expect(component.isLoadingDlq()).toBe(false);

    // The late answer for A must be dropped by the stale-response guard.
    slowA.next([msgA]);
    slowA.complete();
    fixture.detectChanges();

    expect(component.selectedQueue()).toBe('queue-b');
    expect(component.dlqMessages()).toEqual([msgB]);
    expect(component.isLoadingDlq()).toBe(false);
    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('B1');
    expect(text).not.toContain('A1');
  });

  it('does not let a stale DLQ answer pollute the state after the panel was closed', () => {
    const slowA = new Subject<DlqMessage[]>();
    dlqOverride = () => slowA.asObservable();

    component.openQueue(ERROR_QUEUE);
    expect(component.isLoadingDlq()).toBe(true);

    component.closeDlq();
    fixture.detectChanges();

    expect(component.selectedQueue()).toBeNull();
    expect(component.dlqMessages()).toEqual([]);
    expect(component.isLoadingDlq()).toBe(false);

    slowA.next([DLQ_JSON]);
    slowA.complete();
    fixture.detectChanges();

    expect(component.selectedQueue()).toBeNull();
    expect(component.dlqMessages()).toEqual([]);
    expect(component.isLoadingDlq()).toBe(false);
    expect(byId('section-messaging-dlq')).toBeNull();
  });

  it('replays a message, toasts the result and reloads queues and DLQ', () => {
    component.openQueue(ERROR_QUEUE);
    const queuesBefore = queueLoads;
    const dlqBefore = dlqCalls.length;

    component.replay(DLQ_JSON);
    fixture.detectChanges();

    expect(replayCalls).toEqual([REPLAYED_ID]);
    expect(component.replayingId()).toBeNull();
    expect(toastTexts()).toContain(REPLAY_RESULT.message);
    expect(queueLoads).toBe(queuesBefore + 1);
    expect(dlqCalls.length).toBe(dlqBefore + 1);
  });

  it('ignores a second replay while one is in flight', () => {
    const pending = new Subject<MessagingAction>();
    replayResult = pending.asObservable();

    component.openQueue(ERROR_QUEUE);
    component.replay(DLQ_JSON);
    fixture.detectChanges();

    expect(component.replayingId()).toBe(REPLAYED_ID);
    expect((byId(`btn-messaging-replay-${REPLAYED_ID}`) as HTMLButtonElement).disabled).toBe(
      true,
    );
    // Cross-gate: while a replay is in flight the discard buttons stay disabled too.
    expect((byId(`btn-messaging-discard-${REPLAYED_ID}`) as HTMLButtonElement).disabled).toBe(
      true,
    );

    component.replay(DLQ_RAW);
    expect(replayCalls).toEqual([REPLAYED_ID]);

    pending.next(REPLAY_RESULT);
    pending.complete();
    fixture.detectChanges();

    expect(component.replayingId()).toBeNull();
    expect(toastTexts()).toContain(REPLAY_RESULT.message);
    expect(
      (byId(`btn-messaging-replay-${REPLAYED_ID}`) as HTMLButtonElement).disabled,
    ).toBe(false);
    expect(
      (byId(`btn-messaging-discard-${REPLAYED_ID}`) as HTMLButtonElement).disabled,
    ).toBe(false);
  });

  it('does nothing when replay is asked for a message without an id', () => {
    component.replay(DLQ_NO_ID);

    expect(replayCalls).toEqual([]);
    expect(component.replayingId()).toBeNull();
  });

  it('toasts the backend text when replay fails and re-enables the actions', () => {
    replayResult = throwError(() => ({
      error: { message: 'Не вдалося звернутися до RabbitMQ: брокер недоступний.' },
    }));

    component.openQueue(ERROR_QUEUE);
    component.replay(DLQ_JSON);
    fixture.detectChanges();

    expect(replayCalls).toEqual([REPLAYED_ID]);
    expect(component.replayingId()).toBeNull();
    expect(toastTexts()).toContain(
      'Не вдалося звернутися до RabbitMQ: брокер недоступний.',
    );
    expect(toastTexts()).not.toContain('Не вдалося повторити обробку повідомлення.');
    expect(
      (byId(`btn-messaging-replay-${REPLAYED_ID}`) as HTMLButtonElement).disabled,
    ).toBe(false);
    expect(
      (byId(`btn-messaging-discard-${REPLAYED_ID}`) as HTMLButtonElement).disabled,
    ).toBe(false);
  });

  it('asks for confirmation and discards after confirm, with a toast and reload', () => {
    component.openQueue(ERROR_QUEUE);
    const queuesBefore = queueLoads;
    const dlqBefore = dlqCalls.length;

    component.askDiscard(DLQ_JSON);
    fixture.detectChanges();
    expect(component.showDiscardModal()).toBe(true);
    expect(component.discardTarget()).toEqual(DLQ_JSON);
    // The host <app-ui-modal> element keeps its id even when closed, so the
    // open state is asserted via the backdrop and the projected confirm button.
    expect(byId('modal-messaging-discard')).not.toBeNull();
    expect(fixture.nativeElement.querySelector('.erp-modal-backdrop')).not.toBeNull();
    expect(byId('btn-confirm-messaging-discard')).not.toBeNull();
    // The modal names the queue the message comes from (Stage 30 Крок 8 review).
    expect((fixture.nativeElement as HTMLElement).textContent).toContain(
      `з черги ${ERROR_QUEUE.name}`,
    );

    component.confirmDiscard();
    fixture.detectChanges();

    expect(discardCalls).toEqual([REPLAYED_ID]);
    expect(component.showDiscardModal()).toBe(false);
    expect(component.isDiscarding()).toBe(false);
    expect(toastTexts()).toContain(DISCARD_RESULT.message);
    expect(queueLoads).toBe(queuesBefore + 1);
    expect(dlqCalls.length).toBe(dlqBefore + 1);
    expect(fixture.nativeElement.querySelector('.erp-modal-backdrop')).toBeNull();
    expect(byId('btn-confirm-messaging-discard')).toBeNull();
  });

  it('ignores a second discard while one is in flight', () => {
    const pending = new Subject<MessagingAction>();
    discardResult = pending.asObservable();

    component.openQueue(ERROR_QUEUE);
    component.askDiscard(DLQ_JSON);
    component.confirmDiscard();
    fixture.detectChanges();

    expect(discardCalls).toEqual([REPLAYED_ID]);
    expect(component.isDiscarding()).toBe(true);

    component.confirmDiscard();
    expect(discardCalls).toEqual([REPLAYED_ID]);

    pending.next(DISCARD_RESULT);
    pending.complete();
    fixture.detectChanges();

    expect(component.isDiscarding()).toBe(false);
    expect(toastTexts()).toContain(DISCARD_RESULT.message);
  });

  it('toasts the backend text when discard fails and clears the busy state', () => {
    discardResult = throwError(() => ({
      error: { message: 'Не вдалося звернутися до RabbitMQ: брокер недоступний.' },
    }));

    component.openQueue(ERROR_QUEUE);
    component.askDiscard(DLQ_JSON);
    // The modal closes before the call (outbox convention), even on failure.
    component.confirmDiscard();
    fixture.detectChanges();

    expect(discardCalls).toEqual([REPLAYED_ID]);
    expect(component.showDiscardModal()).toBe(false);
    expect(component.isDiscarding()).toBe(false);
    expect(toastTexts()).toContain(
      'Не вдалося звернутися до RabbitMQ: брокер недоступний.',
    );
    expect(toastTexts()).not.toContain('Не вдалося видалити повідомлення.');
  });

  it('pretty-prints a JSON payload and shows raw text otherwise', () => {
    component.openPayload(DLQ_JSON);
    fixture.detectChanges();

    expect(component.showPayloadModal()).toBe(true);
    expect(fixture.nativeElement.querySelector('.erp-modal-backdrop')).not.toBeNull();
    expect(component.payloadJson()).toContain('"orderId": 5');
    expect((byId('messaging-payload-json') as HTMLElement).textContent).toContain(
      '"total": 1500',
    );

    component.openPayload(DLQ_RAW);
    expect(component.payloadJson()).toBe('зламаний текст без JSON');

    component.openPayload({ ...DLQ_JSON, payloadPreview: null });
    expect(component.payloadJson()).toBe('');
  });

  it('renders a row without a message id without action buttons', () => {
    dlqData = [DLQ_NO_ID];
    component.openQueue(ERROR_QUEUE);
    fixture.detectChanges();

    const rows = Array.from(
      (byId('table-messaging-dlq') as HTMLElement).querySelectorAll('tbody tr'),
    ) as HTMLElement[];
    expect(rows).toHaveLength(1);
    expect(rows[0].textContent).toContain('—');
    expect(fixture.nativeElement.querySelector('[id^="btn-messaging-replay-"]')).toBeNull();
    expect(fixture.nativeElement.querySelector('[id^="btn-messaging-discard-"]')).toBeNull();
  });

  it('refresh reloads the open DLQ panel alongside the queues', () => {
    component.openQueue(ERROR_QUEUE);
    const queuesBefore = queueLoads;
    const dlqBefore = dlqCalls.length;

    component.refresh();
    fixture.detectChanges();

    expect(queueLoads).toBe(queuesBefore + 1);
    expect(dlqCalls.length).toBe(dlqBefore + 1);
    expect(dlqCalls[dlqCalls.length - 1]).toBe(ERROR_QUEUE.name);

    component.closeDlq();
    const dlqAfterClose = dlqCalls.length;

    component.refresh();
    fixture.detectChanges();

    expect(queueLoads).toBe(queuesBefore + 2);
    expect(dlqCalls.length).toBe(dlqAfterClose);
  });

  it('maps empty values to a dash and formats timestamps', () => {
    expect(component.orDash(null)).toBe('—');
    expect(component.orDash(undefined)).toBe('—');
    expect(component.orDash('')).toBe('—');
    expect(component.orDash('orders.created')).toBe('orders.created');

    expect(component.dateTime(null)).toBe('—');
    expect(component.dateTime('2026-12-01T09:00:00Z')).toMatch(
      /^\d{2}\.\d{2}\.\d{4}, \d{2}:\d{2}$/,
    );
    expect(component.dateTime('не дата')).toBe('не дата');
  });
});
