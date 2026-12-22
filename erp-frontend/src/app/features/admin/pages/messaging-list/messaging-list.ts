import {
  ChangeDetectionStrategy,
  Component,
  OnInit,
  computed,
  inject,
  signal,
} from '@angular/core';
import { ToastService } from '../../../../core/services/toast.service';
import { readErrorMessage } from '../../../../core/utils/http-error';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { UiModal } from '../../../../shared/components/ui-modal/ui-modal';
import { formatDateTime } from '../../../../shared/utils/format';
import { DlqMessage, QueueSnapshot } from '../../models/messaging.models';
import { MessagingService } from '../../services/messaging';

// Admin RabbitMQ monitor (Stage 30 Крок 8): queue depths and consumer counts,
// dead-letter message triage (payload preview) and the two recovery actions
// (replay / discard). There is no auto-refresh — the page reloads on demand
// and after every action, same as the outbox page. Only _error queues are
// inspectable: an AMQP basic.get on a working queue would compete with its
// consumers for deliveries, so the UI never opens one.
@Component({
  selector: 'app-messaging-list',
  imports: [UiButton, UiModal],
  templateUrl: './messaging-list.html',
  styleUrl: './messaging-list.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class MessagingList implements OnInit {
  private readonly messaging = inject(MessagingService);
  private readonly toasts = inject(ToastService);

  readonly queues = signal<QueueSnapshot[]>([]);
  readonly isLoadingQueues = signal(true);
  readonly queueLoadError = signal<string | null>(null);

  // Name of the dead-letter queue currently inspected (null = panel hidden).
  readonly selectedQueue = signal<string | null>(null);
  readonly dlqMessages = signal<DlqMessage[]>([]);
  readonly isLoadingDlq = signal(false);
  readonly dlqError = signal<string | null>(null);

  readonly payloadTarget = signal<DlqMessage | null>(null);
  readonly showPayloadModal = signal(false);
  readonly payloadJson = computed(() => {
    const preview = this.payloadTarget()?.payloadPreview;
    if (preview === null || preview === undefined) {
      return '';
    }
    try {
      return JSON.stringify(JSON.parse(preview), null, 2);
    } catch {
      return preview;
    }
  });

  readonly discardTarget = signal<DlqMessage | null>(null);
  readonly showDiscardModal = signal(false);
  readonly isDiscarding = signal(false);

  // Id of the message being replayed (null = none in flight); doubles as the
  // row-action disable flag so replays never run concurrently.
  readonly replayingId = signal<string | null>(null);

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.isLoadingQueues.set(true);
    this.queueLoadError.set(null);
    this.messaging.getQueues().subscribe({
      next: (queues) => {
        this.queues.set(queues);
        this.isLoadingQueues.set(false);
      },
      error: (err: unknown) => {
        this.queueLoadError.set(
          readErrorMessage(err, 'Не вдалося завантажити черги RabbitMQ.'),
        );
        this.isLoadingQueues.set(false);
      },
    });
  }

  refresh(): void {
    this.load();
    if (this.selectedQueue() !== null) {
      this.loadDlq();
    }
  }

  openQueue(queue: QueueSnapshot): void {
    this.selectedQueue.set(queue.name);
    this.loadDlq();
  }

  closeDlq(): void {
    this.selectedQueue.set(null);
    this.dlqMessages.set([]);
    this.dlqError.set(null);
    this.isLoadingDlq.set(false);
  }

  loadDlq(): void {
    const queue = this.selectedQueue();
    if (queue === null) {
      return;
    }
    this.isLoadingDlq.set(true);
    this.dlqError.set(null);
    this.messaging.getDlqMessages(queue).subscribe({
      next: (messages) => {
        // Stale-response guard: the panel may have moved to another queue
        // (or closed) while this scan was in flight, and a late answer for
        // the captured queue must not overwrite the newer selection.
        if (this.selectedQueue() !== queue) {
          return;
        }
        this.dlqMessages.set(messages);
        this.isLoadingDlq.set(false);
      },
      error: (err: unknown) => {
        if (this.selectedQueue() !== queue) {
          return;
        }
        this.dlqError.set(
          readErrorMessage(err, 'Не вдалося завантажити повідомлення черги.'),
        );
        this.isLoadingDlq.set(false);
      },
    });
  }

  replay(message: DlqMessage): void {
    const id = message.messageId;
    if (id === null || this.replayingId() !== null) {
      return;
    }
    this.replayingId.set(id);
    this.messaging.replay(id).subscribe({
      next: (result) => {
        this.replayingId.set(null);
        this.toasts.show(result.message);
        this.reloadAfterAction();
      },
      error: (err: unknown) => {
        this.replayingId.set(null);
        this.toasts.show(readErrorMessage(err, 'Не вдалося повторити обробку повідомлення.'));
      },
    });
  }

  askDiscard(message: DlqMessage): void {
    this.discardTarget.set(message);
    this.showDiscardModal.set(true);
  }

  confirmDiscard(): void {
    const id = this.discardTarget()?.messageId ?? null;
    if (id === null || this.isDiscarding()) {
      return;
    }
    this.isDiscarding.set(true);
    this.showDiscardModal.set(false);
    this.messaging.discard(id).subscribe({
      next: (result) => {
        this.isDiscarding.set(false);
        this.toasts.show(result.message);
        this.reloadAfterAction();
      },
      error: (err: unknown) => {
        this.isDiscarding.set(false);
        this.toasts.show(readErrorMessage(err, 'Не вдалося видалити повідомлення.'));
      },
    });
  }

  openPayload(message: DlqMessage): void {
    this.payloadTarget.set(message);
    this.showPayloadModal.set(true);
  }

  // The panel stays open after an action so the admin sees the next message;
  // queue depths refresh alongside it.
  private reloadAfterAction(): void {
    this.load();
    this.loadDlq();
  }

  orDash(value: string | null | undefined): string {
    return value === null || value === undefined || value === '' ? '—' : value;
  }

  dateTime(value: string | null): string {
    return formatDateTime(value);
  }
}
