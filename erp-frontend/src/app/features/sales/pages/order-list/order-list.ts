import {
  ChangeDetectionStrategy,
  Component,
  OnInit,
  computed,
  inject,
  signal,
} from '@angular/core';
import { Router } from '@angular/router';
import { finalize } from 'rxjs';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { TableColumn, UiTable } from '../../../../shared/components/ui-table/ui-table';
import { OrderDetails, OrderStatus } from '../../models/sales.models';
import { SalesService } from '../../services/sales';

const STATUS_LABELS: Record<OrderStatus, string> = {
  [OrderStatus.Pending]: 'Очікує',
  [OrderStatus.Paid]: 'Оплачено',
  [OrderStatus.Shipped]: 'Відвантажено',
  [OrderStatus.Cancelled]: 'Скасовано',
};

// customerInfo arrives as a raw JSON string (jsonb column dump).
// Accepts both "phone" (camelCase clients) and "Phone" (PascalCase clients).
function extractPhone(customerInfo: string): string {
  try {
    const parsed: unknown = JSON.parse(customerInfo);
    if (typeof parsed === 'object' && parsed !== null) {
      const record = parsed as Record<string, unknown>;
      const phone = record['phone'] ?? record['Phone'];
      if (typeof phone === 'string' && phone.trim() !== '') {
        return phone;
      }
    }
  } catch {
    // Not JSON — fall through to the placeholder.
  }
  return '—';
}

@Component({
  selector: 'app-order-list',
  imports: [UiButton, UiTable],
  templateUrl: './order-list.html',
  styleUrl: './order-list.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class OrderList implements OnInit {
  private readonly sales = inject(SalesService);
  private readonly router = inject(Router);

  readonly columns: TableColumn[] = [
    { key: 'id', label: 'Номер', type: 'number' },
    { key: 'createdAt', label: 'Дата', type: 'date' },
    { key: 'customerPhone', label: 'Телефон клієнта' },
    { key: 'totalAmount', label: 'Сума', type: 'number' },
    { key: 'status', label: 'Статус' },
  ];

  readonly orders = signal<OrderDetails[]>([]);
  readonly tableRows = computed<Record<string, unknown>[]>(() =>
    this.orders().map((o) => ({
      id: o.id,
      createdAt: o.createdAt,
      customerPhone: extractPhone(o.customerInfo),
      totalAmount: o.totalAmount,
      status: STATUS_LABELS[o.status] ?? o.status,
    })),
  );

  readonly isLoading = signal(true);
  readonly loadError = signal<string | null>(null);

  ngOnInit(): void {
    this.loadOrders();
  }

  loadOrders(): void {
    this.isLoading.set(true);
    this.loadError.set(null);
    this.sales
      .getOrders()
      .pipe(finalize(() => this.isLoading.set(false)))
      .subscribe({
        next: (orders) => this.orders.set(orders),
        error: () => this.loadError.set('Не вдалося завантажити історію продажів.'),
      });
  }

  addOrder(): void {
    this.router.navigate(['/sales', 'create']);
  }
}
