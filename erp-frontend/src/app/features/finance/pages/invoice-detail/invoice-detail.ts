import {
  ChangeDetectionStrategy,
  Component,
  inject,
  signal,
} from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, ActivatedRoute } from '@angular/router';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { formatMoney } from '../../../../shared/utils/format';
import {
  InvoiceDto,
  InvoiceItemDto,
  INVOICE_STATUS_BADGE_CLASSES,
  INVOICE_STATUS_LABELS,
  InvoiceStatus,
} from '../../models/finance.models';
import { FinanceService } from '../../services/finance';

@Component({
  selector: 'app-invoice-detail',
  imports: [DatePipe, FormsModule, UiButton],
  templateUrl: './invoice-detail.html',
  styleUrl: './invoice-detail.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class InvoiceDetail {
  private readonly finance = inject(FinanceService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);

  readonly invoice = signal<InvoiceDto | null>(null);
  readonly items = signal<InvoiceItemDto[]>([]);
  readonly isLoading = signal(true);
  readonly loadError = signal<string | null>(null);
  readonly saving = signal(false);
  readonly saveError = signal<string | null>(null);

  readonly InvoiceStatus = InvoiceStatus;

  statusBadgeClass(status: InvoiceStatus | string): string {
    if (typeof status === 'string') {
      const map: Record<string, string> = {
        Issued: 'bg-amber-100 text-amber-800',
        Paid: 'bg-green-100 text-green-800',
        Void: 'bg-red-100 text-red-800',
        Refunded: 'bg-purple-100 text-purple-800',
      };
      return map[status] ?? 'bg-slate-100 text-slate-800';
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
    const id = Number(this.route.snapshot.paramMap.get('id'));
    if (!Number.isInteger(id) || id <= 0) {
      this.loadError.set('Невірний ідентифікатор рахунку');
      this.isLoading.set(false);
      return;
    }
    this.loadInvoice(id);
  }

  loadInvoice(id: number): void {
    this.isLoading.set(true);
    this.loadError.set(null);
    this.finance.getInvoice(id).subscribe({
      next: (invoice) => {
        this.invoice.set(invoice);
        this.loadItems(invoice.id);
      },
      error: () => {
        this.loadError.set('Не вдалося завантажити рахунок');
        this.isLoading.set(false);
      },
    });
  }

  loadItems(invoiceId: number): void {
    this.finance.getInvoiceItems(invoiceId).subscribe({
      next: (items) => {
        this.items.set(items);
        this.isLoading.set(false);
      },
      error: () => {
        this.loadError.set('Не вдалося завантажити позиції рахунку');
        this.isLoading.set(false);
      },
    });
  }

  updateStatus(newStatus: string): void {
    const invoice = this.invoice();
    if (!invoice || this.saving()) return;
    this.saving.set(true);
    this.saveError.set(null);
    this.finance.updateInvoiceStatus(invoice.id, newStatus).subscribe({
      next: (updated) => {
        this.invoice.set(updated);
        this.saving.set(false);
      },
      error: () => {
        this.saving.set(false);
        this.saveError.set('Не вдалося оновити статус рахунку');
      },
    });
  }

  goBack(): void {
    this.router.navigate(['/finance']);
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

  lineTotal(quantity: number, unitPrice: number): number {
    return quantity * unitPrice;
  }
}
