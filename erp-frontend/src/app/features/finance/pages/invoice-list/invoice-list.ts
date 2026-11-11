import {
  ChangeDetectionStrategy,
  Component,
  inject,
  signal,
} from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { formatMoney } from '../../../../shared/utils/format';
import {
  CurrencyRateDto,
  FinanceSummaryDto,
  FinancialTransactionDto,
  InvoiceDto,
  INVOICE_STATUS_BADGE_CLASSES,
  INVOICE_STATUS_LABELS,
  InvoiceStatus,
  InvoiceQuery,
  PagedResult,
  TransactionType,
  TRANSACTION_TYPE_BADGE_CLASSES,
  TRANSACTION_TYPE_LABELS,
} from '../../models/finance.models';
import { FinanceService } from '../../services/finance';

// Mirrors GET /api/finance/invoices (PagedResult<InvoiceDto>).
@Component({
  selector: 'app-invoice-list',
  imports: [DatePipe, FormsModule, UiButton],
  templateUrl: './invoice-list.html',
  styleUrl: './invoice-list.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class FinanceList {
  private readonly finance = inject(FinanceService);
  private readonly router = inject(Router);

  readonly invoices = signal<InvoiceDto[]>([]);
  readonly totalCount = signal(0);
  readonly page = signal(1);
  readonly pageSize = signal(20);
  readonly isLoading = signal(true);
  readonly loadError = signal<string | null>(null);

  readonly statusFilter = signal('');
  readonly fromDate = signal('');
  readonly toDate = signal('');

  readonly InvoiceStatus = InvoiceStatus;

  statusBadgeClass(status: InvoiceStatus): string {
    return INVOICE_STATUS_BADGE_CLASSES[status];
  }

  statusLabel(status: InvoiceStatus): string {
    return INVOICE_STATUS_LABELS[status];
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

  onPage(page: number): void {
    this.page.set(page);
    this.loadInvoices();
  }

  updateStatus(invoice: InvoiceDto, newStatus: string): void {
    this.finance.updateInvoiceStatus(invoice.id, newStatus).subscribe({
      next: (updated) => {
        this.invoices.update((items) =>
          items.map((i) => (i.id === updated.id ? updated : i)),
        );
      },
      error: () => {
        this.loadError.set('Не вдалося оновити статус рахунку');
      },
    });
  }

  goToDetail(id: number): void {
    this.router.navigate(['/finance', 'invoices', id]);
  }

  money(value: number): string {
    return formatMoney(value);
  }

  isPaid(status: InvoiceStatus): boolean {
    return status === InvoiceStatus.Paid;
  }

  isVoidOrRefunded(status: InvoiceStatus): boolean {
    return status === InvoiceStatus.Void || status === InvoiceStatus.Refunded;
  }

  syncInvoices(): void {
    this.finance.syncInvoices().subscribe({
      next: (created) => {
        this.loadInvoices();
      },
      error: () => {
        this.loadError.set('Не вдалося синхронізувати рахунки');
      },
    });
  }
}
