import {
  ChangeDetectionStrategy,
  Component,
  OnInit,
  computed,
  inject,
  signal,
} from '@angular/core';
import { forkJoin } from 'rxjs';
import { ToastService } from '../../../../core/services/toast.service';
import { readErrorMessage } from '../../../../core/utils/http-error';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { UiModal } from '../../../../shared/components/ui-modal/ui-modal';
import { formatDateTime } from '../../../../shared/utils/format';
import {
  OutboxMessage,
  OutboxMessageStatus,
  OutboxStatus,
} from '../../models/outbox.models';
import { OutboxService } from '../../services/outbox';
import {
  outboxStatusBadgeClass,
  outboxStatusLabel,
  shortEventType,
} from '../../utils/outbox-labels';

// Admin outbox monitor (Stage 25.6): status counters, paged list, payload
// inspection and the three recovery actions. There is no auto-refresh — the
// page reloads on demand and after every action.
@Component({
  selector: 'app-outbox-list',
  imports: [UiButton, UiModal],
  templateUrl: './outbox-list.html',
  styleUrl: './outbox-list.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class OutboxList implements OnInit {
  private readonly outbox = inject(OutboxService);
  private readonly toasts = inject(ToastService);

  readonly rows = signal<OutboxMessage[]>([]);
  readonly status = signal<OutboxStatus | null>(null);
  readonly totalCount = signal(0);
  readonly page = signal(1);
  readonly pageSize = 20;
  readonly totalPages = computed(() =>
    Math.max(1, Math.ceil(this.totalCount() / this.pageSize)),
  );
  readonly rangeLabel = computed(() => {
    const total = this.totalCount();
    if (total === 0) {
      return '';
    }
    const from = (this.page() - 1) * this.pageSize + 1;
    const to = Math.min(this.page() * this.pageSize, total);
    return `${from}–${to} з ${total}`;
  });

  // null = every row; false = unprocessed; true = processed.
  readonly processedFilter = signal<boolean | null>(null);
  readonly processedFilterValue = computed(() =>
    this.processedFilter() === null ? '' : String(this.processedFilter()),
  );

  // True when the processed-state filter deviates from "every row"; drives the
  // reset button's muted (disabled) vs armed (enabled) styling in the template.
  readonly hasActiveFilters = computed(() => this.processedFilter() !== null);

  readonly isLoading = signal(true);
  readonly loadError = signal<string | null>(null);
  readonly isProcessing = signal(false);

  readonly payloadTarget = signal<OutboxMessage | null>(null);
  readonly showPayloadModal = signal(false);
  readonly payloadJson = computed(() => {
    const target = this.payloadTarget();
    if (target === null) {
      return '';
    }
    try {
      return JSON.stringify(JSON.parse(target.payload), null, 2);
    } catch {
      return target.payload;
    }
  });

  readonly retryTarget = signal<OutboxMessage | null>(null);
  readonly showRetryModal = signal(false);
  readonly isRetrying = signal(false);
  readonly retryMessage = computed(() =>
    this.retryTarget()?.status === 'Processed'
      ? 'Це повідомлення вже було доставлено. Повторна доставка безпечна, бо споживачі ідемпотентні.'
      : 'Повідомлення буде поставлено в чергу та доставлено під час наступного циклу обробки.',
  );

  readonly showCleanupModal = signal(false);
  readonly cleanupDays = signal<number | null>(7);
  readonly cleanupError = signal<string | null>(null);
  readonly isCleaning = signal(false);

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.isLoading.set(true);
    this.loadError.set(null);
    forkJoin({
      status: this.outbox.getStatus(),
      page: this.outbox.getMessages({
        processed: this.processedFilter(),
        page: this.page(),
        pageSize: this.pageSize,
      }),
    }).subscribe({
      next: ({ status, page }) => {
        this.status.set(status);
        this.rows.set(page.items);
        this.totalCount.set(page.totalCount);
        this.isLoading.set(false);
      },
      error: () => {
        this.loadError.set('Не вдалося завантажити чергу повідомлень.');
        this.isLoading.set(false);
      },
    });
  }

  refresh(): void {
    this.load();
  }

  applyFilters(): void {
    this.page.set(1);
    this.load();
  }

  resetFilters(): void {
    this.processedFilter.set(null);
    this.applyFilters();
  }

  onProcessedChange(event: Event): void {
    const value = (event.target as HTMLSelectElement | null)?.value ?? '';
    this.processedFilter.set(value === '' ? null : value === 'true');
    this.applyFilters();
  }

  previousPage(): void {
    if (this.page() <= 1) {
      return;
    }
    this.page.update((page) => page - 1);
    this.load();
  }

  nextPage(): void {
    if (this.page() >= this.totalPages()) {
      return;
    }
    this.page.update((page) => page + 1);
    this.load();
  }

  processNow(): void {
    if (this.isProcessing()) {
      return;
    }
    this.isProcessing.set(true);
    this.outbox.processNow().subscribe({
      next: (result) => {
        this.isProcessing.set(false);
        this.toasts.show(`Оброблено повідомлень: ${result.attempted}.`);
        this.load();
      },
      error: (err: unknown) => {
        this.isProcessing.set(false);
        this.toasts.show(readErrorMessage(err, 'Не вдалося запустити обробку.'));
      },
    });
  }

  openPayload(row: OutboxMessage): void {
    this.payloadTarget.set(row);
    this.showPayloadModal.set(true);
  }

  askRetry(row: OutboxMessage): void {
    this.retryTarget.set(row);
    this.showRetryModal.set(true);
  }

  confirmRetry(): void {
    const target = this.retryTarget();
    if (target === null || this.isRetrying()) {
      return;
    }
    this.isRetrying.set(true);
    this.showRetryModal.set(false);
    this.outbox.retry(target.id).subscribe({
      next: () => {
        this.isRetrying.set(false);
        this.toasts.show('Повідомлення поставлено в чергу на повторну доставку.');
        this.load();
      },
      error: (err: unknown) => {
        this.isRetrying.set(false);
        this.toasts.show(readErrorMessage(err, 'Не вдалося повторити доставку.'));
      },
    });
  }

  openCleanup(): void {
    this.cleanupDays.set(7);
    this.cleanupError.set(null);
    this.showCleanupModal.set(true);
  }

  onCleanupDaysInput(event: Event): void {
    const raw = (event.target as HTMLInputElement | null)?.value ?? '';
    this.cleanupDays.set(raw === '' ? null : Number(raw));
    this.cleanupError.set(null);
  }

  confirmCleanup(): void {
    const days = this.cleanupDays();
    if (days === null || !Number.isInteger(days) || days < 0) {
      this.cleanupError.set('Вкажіть кількість днів: 0 або більше.');
      return;
    }
    if (this.isCleaning()) {
      return;
    }
    this.isCleaning.set(true);
    this.showCleanupModal.set(false);
    this.outbox.deleteProcessed(days).subscribe({
      next: (result) => {
        this.isCleaning.set(false);
        this.toasts.show(`Видалено оброблених повідомлень: ${result.deleted}.`);
        this.load();
      },
      error: (err: unknown) => {
        this.isCleaning.set(false);
        this.toasts.show(readErrorMessage(err, 'Не вдалося очистити оброблені повідомлення.'));
      },
    });
  }

  typeLabel(type: string): string {
    return shortEventType(type);
  }

  statusLabel(status: OutboxMessageStatus): string {
    return outboxStatusLabel(status);
  }

  statusBadge(status: OutboxMessageStatus): string {
    return outboxStatusBadgeClass(status);
  }

  errorText(error: string | null): string {
    return error === null || error === '' ? '—' : error;
  }

  dateTime(value: string | null): string {
    return formatDateTime(value);
  }
}
