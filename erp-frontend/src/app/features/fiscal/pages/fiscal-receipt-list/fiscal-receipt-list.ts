import {
  ChangeDetectionStrategy,
  Component,
  OnInit,
  computed,
  inject,
  signal,
} from '@angular/core';
import { DatePipe } from '@angular/common';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { UiToasts } from '../../../../shared/components/ui-toasts/ui-toasts';
import { ToastService } from '../../../../core/services/toast.service';
import { readErrorMessage } from '../../../../core/utils/http-error';
import { formatMoney } from '../../../../shared/utils/format';
import {
  FISCAL_PROVIDER_LABELS,
  FISCAL_STATUS_BADGE_CLASSES,
  FISCAL_STATUS_LABELS,
  FiscalProvider,
  FiscalReceipt,
  FiscalReceiptQuery,
  FiscalReceiptStatus,
} from '../../models/fiscal.models';
import { FiscalService } from '../../services/fiscal';

// Mirrors GET /api/fiscal/receipts (PagedResult<FiscalReceipt>). Receipts are
// issued automatically when an order moves to Paid (outbox handler); this
// page only surfaces them and retries the Failed ones. Admin-only route.
@Component({
  selector: 'app-fiscal-receipt-list',
  imports: [DatePipe, UiButton, UiToasts],
  templateUrl: './fiscal-receipt-list.html',
  styleUrl: './fiscal-receipt-list.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class FiscalReceiptList implements OnInit {
  private readonly fiscal = inject(FiscalService);
  private readonly toasts = inject(ToastService);

  readonly receipts = signal<FiscalReceipt[]>([]);
  readonly totalCount = signal(0);
  readonly page = signal(1);
  readonly pageSize = signal(20);
  readonly isLoading = signal(true);
  readonly loadError = signal<string | null>(null);

  // Server-side filters (FiscalReceiptQuery): empty string means "no filter".
  readonly providerFilter = signal('');
  readonly statusFilter = signal('');
  readonly hasActiveFilters = computed(
    () => this.providerFilter() !== '' || this.statusFilter() !== '',
  );

  // Rows with a reissue request in flight (several rows can retry at once).
  readonly reissuingIds = signal<Set<number>>(new Set());

  // Exposed for the template's Failed-status checks.
  readonly FiscalReceiptStatus = FiscalReceiptStatus;

  readonly PROVIDER_OPTIONS: { value: number; label: string }[] = [
    { value: FiscalProvider.Checkbox, label: FISCAL_PROVIDER_LABELS[FiscalProvider.Checkbox] },
    { value: FiscalProvider.VchasnoCasa, label: FISCAL_PROVIDER_LABELS[FiscalProvider.VchasnoCasa] },
  ];

  readonly STATUS_OPTIONS: { value: number; label: string }[] = [
    { value: FiscalReceiptStatus.Sent, label: FISCAL_STATUS_LABELS[FiscalReceiptStatus.Sent] },
    { value: FiscalReceiptStatus.Failed, label: FISCAL_STATUS_LABELS[FiscalReceiptStatus.Failed] },
    { value: FiscalReceiptStatus.Acknowledged, label: FISCAL_STATUS_LABELS[FiscalReceiptStatus.Acknowledged] },
  ];

  ngOnInit(): void {
    this.loadReceipts();
  }

  loadReceipts(): void {
    this.isLoading.set(true);
    this.loadError.set(null);
    const query: FiscalReceiptQuery = {
      page: this.page(),
      pageSize: this.pageSize(),
      provider:
        this.providerFilter() !== ''
          ? (Number(this.providerFilter()) as FiscalProvider)
          : undefined,
      status:
        this.statusFilter() !== ''
          ? (Number(this.statusFilter()) as FiscalReceiptStatus)
          : undefined,
    };
    this.fiscal.getReceipts(query).subscribe({
      next: (result) => {
        this.receipts.set(result.items);
        this.totalCount.set(result.totalCount);
        this.page.set(result.page);
        this.pageSize.set(result.pageSize);
        this.isLoading.set(false);
      },
      error: () => {
        this.loadError.set('Не вдалося завантажити фіскальні чеки.');
        this.isLoading.set(false);
      },
    });
  }

  onProviderChange(event: Event): void {
    this.providerFilter.set(
      (event.target as HTMLSelectElement | null)?.value ?? '',
    );
    this.onFilterChange();
  }

  onStatusChange(event: Event): void {
    this.statusFilter.set(
      (event.target as HTMLSelectElement | null)?.value ?? '',
    );
    this.onFilterChange();
  }

  private onFilterChange(): void {
    this.page.set(1);
    this.loadReceipts();
  }

  resetFilters(): void {
    this.providerFilter.set('');
    this.statusFilter.set('');
    this.onFilterChange();
  }

  readonly totalPages = computed(() =>
    Math.ceil(this.totalCount() / this.pageSize()),
  );

  onPage(page: number): void {
    this.page.set(page);
    this.loadReceipts();
  }

  prevPage(): void {
    if (this.page() > 1) {
      this.onPage(this.page() - 1);
    }
  }

  nextPage(): void {
    if (this.page() < this.totalPages()) {
      this.onPage(this.page() + 1);
    }
  }

  providerLabel(provider: FiscalProvider): string {
    return FISCAL_PROVIDER_LABELS[provider] ?? String(provider);
  }

  statusLabel(status: FiscalReceiptStatus): string {
    return FISCAL_STATUS_LABELS[status] ?? String(status);
  }

  statusBadgeClass(status: FiscalReceiptStatus): string {
    return FISCAL_STATUS_BADGE_CLASSES[status] ?? 'erp-badge--neutral';
  }

  money(value: number | string): string {
    return formatMoney(value);
  }

  // Only Failed receipts are reissuable (the API answers 400 otherwise);
  // a row with a request in flight stays disabled until the answer lands.
  canReissue(receipt: FiscalReceipt): boolean {
    return (
      receipt.status === FiscalReceiptStatus.Failed &&
      !this.reissuingIds().has(receipt.id)
    );
  }

  reissue(id: number): void {
    if (this.reissuingIds().has(id)) {
      return;
    }
    this.reissuingIds.update((set) => new Set(set).add(id));
    this.fiscal.reissueReceipt(id).subscribe({
      next: (receipt) => {
        this.dropInFlight(id);
        const matchesStatusFilter =
          this.statusFilter() === '' ||
          receipt.status ===
            (Number(this.statusFilter()) as FiscalReceiptStatus);
        if (!matchesStatusFilter) {
          // The refreshed row no longer matches the active status filter and
          // the paging totals are stale: reload from the server instead of
          // replacing the row in place.
          this.toasts.show(`Чек #${id} відправлено провайдеру.`);
          this.loadReceipts();
          return;
        }
        // The server is the source of truth: the row is replaced verbatim.
        this.receipts.update((list) =>
          list.map((r) => (r.id === receipt.id ? receipt : r)),
        );
        if (receipt.status === FiscalReceiptStatus.Failed) {
          // 200 with a refreshed Failed row: the provider refused again.
          this.toasts.show(
            `Провайдер знову відхилив чек #${id}: ${receipt.errorMessage ?? 'без пояснення'}`,
          );
        } else {
          this.toasts.show(`Чек #${id} відправлено провайдеру.`);
        }
      },
      // 400 (not Failed) or a transport failure: keep the row, toast the reason.
      error: (err: unknown) => {
        this.dropInFlight(id);
        this.toasts.show(
          readErrorMessage(err, 'Не вдалося перевідправити чек.'),
        );
      },
    });
  }

  private dropInFlight(id: number): void {
    this.reissuingIds.update((set) => {
      const rest = new Set(set);
      rest.delete(id);
      return rest;
    });
  }
}
