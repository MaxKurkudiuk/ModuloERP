import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  signal,
} from '@angular/core';
import { DatePipe } from '@angular/common';
import { Router } from '@angular/router';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { UiModal } from '../../../../shared/components/ui-modal/ui-modal';
import { UiToasts } from '../../../../shared/components/ui-toasts/ui-toasts';
import { ToastService } from '../../../../core/services/toast.service';
import { formatMoney } from '../../../../shared/utils/format';
import {
  InvoiceDto,
  INVOICE_STATUS_BADGE_CLASSES,
  INVOICE_STATUS_LABELS,
  InvoiceStatus,
  InvoiceQuery,
  PagedResult,
} from '../../models/finance.models';
import { FinanceService } from '../../services/finance';

// Mirrors GET /api/finance/invoices (PagedResult<InvoiceDto>).
@Component({
  selector: 'app-invoice-list',
  imports: [
    DatePipe,
    UiButton,
    UiModal,
    UiToasts,
  ],
  templateUrl: './invoice-list.html',
  styleUrl: './invoice-list.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class FinanceList {
  private readonly finance = inject(FinanceService);
  private readonly router = inject(Router);
  private readonly toasts = inject(ToastService);

  readonly invoices = signal<InvoiceDto[]>([]);
  readonly totalCount = signal(0);
  readonly page = signal(1);
  readonly pageSize = signal(20);
  readonly isLoading = signal(true);
  readonly loadError = signal<string | null>(null);

  readonly statusFilter = signal('');
  readonly fromDate = signal('');
  readonly toDate = signal('');
  readonly search = signal('');

  // True when at least one filter deviates from its empty preset; drives the
  // reset button's muted (disabled) vs armed (enabled) styling in the template.
  // The text search narrows the loaded page client-side, so it counts here too
  // even though it never hits the API.
  readonly hasActiveFilters = computed(
    () =>
      this.search().trim() !== '' ||
      this.statusFilter() !== '' ||
      this.fromDate() !== '' ||
      this.toDate() !== '',
  );

  readonly sortBy = signal<'number' | 'issuedAt' | 'totalAmount' | 'status' | null>(null);
  readonly sortDir = signal<'asc' | 'desc'>('asc');

  readonly InvoiceStatus = InvoiceStatus;

  readonly expandedId = signal<number | null>(null);
  readonly confirmModal = signal<{ id: number; status: string } | null>(null);
  readonly saving = signal<Set<number>>(new Set());

  readonly filteredInvoices = computed(() => {
    const q = this.search().trim().toLowerCase();
    const status = this.statusFilter();
    const from = this.fromDate();
    const to = this.toDate();

    let list = this.invoices();

    if (q) {
      list = list.filter(
        (i) =>
          i.number.toLowerCase().includes(q) ||
          i.customerName.toLowerCase().includes(q) ||
          String(i.orderId).includes(q),
      );
    }
    if (status) {
      list = list.filter((i) => String(i.status) === status);
    }
    if (from) {
      list = list.filter((i) => i.issuedAt >= from);
    }
    if (to) {
      list = list.filter((i) => i.issuedAt <= to);
    }

    const key = this.sortBy();
    if (key === null) {
      return list;
    }
    const dir = this.sortDir();
    return [...list].sort((a, b) => {
      const av = a[key as keyof InvoiceDto];
      const bv = b[key as keyof InvoiceDto];
      let cmp: number;
      if (typeof av === 'string' && typeof bv === 'string') {
        cmp = av.localeCompare(bv, 'uk', { numeric: true });
      } else {
        cmp = Number(av) < Number(bv) ? -1 : Number(av) > Number(bv) ? 1 : 0;
      }
      return dir === 'asc' ? cmp : -cmp;
    });
  });

  readonly totalPages = computed(() =>
    Math.ceil(this.totalCount() / this.pageSize()),
  );

  statusBadgeClass(status: InvoiceStatus | string): string {
    if (typeof status === 'string') {
      const map: Record<string, string> = {
        Issued: 'erp-badge--warning',
        Paid: 'erp-badge--success',
        Void: 'erp-badge--danger',
        Refunded: 'erp-badge--purple',
      };
      return map[status] ?? 'erp-badge--neutral';
    }
    return INVOICE_STATUS_BADGE_CLASSES[status];
  }

  statusLabel(status: InvoiceStatus | string): string {
    if (typeof status === 'string') {
      const map: Record<string, string> = {
        Issued: 'Виставлено',
        Paid: 'Оплачено',
        Void: 'Скасовано',
        Refunded: 'Повернено',
      };
      return map[status] ?? status;
    }
    return INVOICE_STATUS_LABELS[status] ?? String(status);
  }

  ngOnInit(): void {
    this.loadInvoices();
  }

  loadInvoices(): void {
    this.isLoading.set(true);
    this.loadError.set(null);
    const query: InvoiceQuery = {
      page: this.page(),
      pageSize: this.pageSize(),
      status: this.statusFilter() || undefined,
      fromDate: this.fromDate() || undefined,
      toDate: this.toDate() || undefined,
    };
    this.finance.getInvoices(query).subscribe({
      next: (result) => {
        this.invoices.set(result.items);
        this.totalCount.set(result.totalCount);
        this.page.set(result.page);
        this.pageSize.set(result.pageSize);
        this.isLoading.set(false);
      },
      error: () => {
        this.loadError.set('Не вдалося завантажити рахунки');
        this.isLoading.set(false);
      },
    });
  }

  onFilterChange(): void {
    this.page.set(1);
    this.loadInvoices();
  }

  // Search narrows the loaded page client-side (filteredInvoices), so it
  // applies as you type; the select and date pickers fire change and reload
  // the server query like every other toolbar in the app.
  onSearchInput(event: Event): void {
    this.search.set((event.target as HTMLInputElement | null)?.value ?? '');
  }

  onStatusChange(event: Event): void {
    this.statusFilter.set((event.target as HTMLSelectElement | null)?.value ?? '');
    this.onFilterChange();
  }

  onFromDateChange(event: Event): void {
    this.fromDate.set((event.target as HTMLInputElement | null)?.value ?? '');
    this.onFilterChange();
  }

  onToDateChange(event: Event): void {
    this.toDate.set((event.target as HTMLInputElement | null)?.value ?? '');
    this.onFilterChange();
  }

  resetFilters(): void {
    this.search.set('');
    this.statusFilter.set('');
    this.fromDate.set('');
    this.toDate.set('');
    this.onFilterChange();
  }

  onPage(page: number): void {
    this.page.set(page);
    this.loadInvoices();
  }

  toggleExpansion(id: number): void {
    this.expandedId.update((current) => (current === id ? null : id));
  }

  isExpanded(id: number): boolean {
    return this.expandedId() === id;
  }

  toggleStatusModal(invoice: InvoiceDto, newStatus: string): void {
    if (this.saving().has(invoice.id)) {
      return;
    }
    this.confirmModal.set({ id: invoice.id, status: newStatus });
  }

  closeConfirmModal(): void {
    this.confirmModal.set(null);
  }

  confirmStatusChange(): void {
    const job = this.confirmModal();
    if (!job) {
      return;
    }
    const orderId = job.id;
    const newStatus = job.status;
    const statusLabel = this.confirmModalStatusLabel();
    this.saving.update((set) => new Set([...set, orderId]));
    this.closeConfirmModal();

    this.finance.updateInvoiceStatus(orderId, newStatus).subscribe({
      next: (updated) => {
        this.invoices.update((items) =>
          items.map((i) => (i.id === updated.id ? updated : i)),
        );
        this.saving.update((set) => {
          const next = new Set(set);
          next.delete(orderId);
          return next;
        });
        this.toasts.show(`Статус рахунку оновлено на «${statusLabel}»`);
      },
      error: () => {
        this.saving.update((set) => {
          const next = new Set(set);
          next.delete(orderId);
          return next;
        });
        this.loadError.set('Не вдалося оновити статус рахунку');
      },
    });
  }

  goToDetail(id: number): void {
    this.router.navigate(['/finance', 'invoices', id]);
  }

  toggleSort(key: 'number' | 'issuedAt' | 'totalAmount' | 'status'): void {
    if (this.sortBy() === key) {
      this.sortDir.update((d) => (d === 'asc' ? 'desc' : 'asc'));
    } else {
      this.sortBy.set(key);
      this.sortDir.set('asc');
    }
  }

  sortArrow(key: 'number' | 'issuedAt' | 'totalAmount' | 'status'): string {
    if (this.sortBy() !== key) {
      return '';
    }
    return this.sortDir() === 'asc' ? '▲' : '▼';
  }

  confirmModalStatusLabel(): string {
    const job = this.confirmModal();
    if (!job) return '';
    const statusVal = job.status;
    const statusMap: Record<string, string> = {
      'Issued': 'Виставлено',
      'Paid': 'Оплачено',
      'Void': 'Скасовано',
      'Refunded': 'Повернено',
    };
    return statusMap[statusVal] ?? statusVal;
  }

  money(value: number): string {
    return formatMoney(value);
  }

  isPaid(status: InvoiceStatus | string): boolean {
    return status === InvoiceStatus.Paid || status === 'Paid';
  }

  isVoidOrRefunded(status: InvoiceStatus | string): boolean {
    return (
      status === InvoiceStatus.Void ||
      status === InvoiceStatus.Refunded ||
      status === 'Void' ||
      status === 'Refunded'
    );
  }

  isSaving(id: number): boolean {
    return this.saving().has(id);
  }

  syncInvoices(): void {
    this.finance.syncInvoices().subscribe({
      next: (created) => {
        this.loadInvoices();
        this.toasts.show(`Створено рахунків: ${created}`);
      },
      error: () => {
        this.loadError.set('Не вдалося синхронізувати рахунки');
      },
    });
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
}
