import {
  ChangeDetectionStrategy,
  Component,
  OnInit,
  inject,
  signal,
} from '@angular/core';
import { Router } from '@angular/router';
import { finalize } from 'rxjs';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { formatMoney, formatPhone } from '../../../../shared/utils/format';
import {
  OrderDetails,
  OrderItemRow,
  OrderStatus,
} from '../../models/sales.models';
import { SalesService } from '../../services/sales';

const STATUS_LABELS: Record<OrderStatus, string> = {
  [OrderStatus.Pending]: 'Очікує',
  [OrderStatus.Paid]: 'Оплачено',
  [OrderStatus.Shipped]: 'Відвантажено',
  [OrderStatus.Cancelled]: 'Скасовано',
};

const STATUS_BADGE_CLASSES: Record<OrderStatus, string> = {
  [OrderStatus.Pending]: 'bg-amber-100 text-amber-800',
  [OrderStatus.Paid]: 'bg-green-100 text-green-800',
  [OrderStatus.Shipped]: 'bg-blue-100 text-blue-800',
  [OrderStatus.Cancelled]: 'bg-red-100 text-red-800',
};

// customerInfo arrives as a raw JSON string (jsonb column dump).
// Accepts both camelCase and PascalCase keys ("phone"/"Phone", "name"/"Name").
function parseCustomer(customerInfo: string): { name: string; phone: string } {
  try {
    const parsed: unknown = JSON.parse(customerInfo);
    if (typeof parsed === 'object' && parsed !== null) {
      const record = parsed as Record<string, unknown>;
      const name = record['name'] ?? record['Name'];
      const phone = record['phone'] ?? record['Phone'];
      return {
        name: typeof name === 'string' && name.trim() !== '' ? name : '—',
        phone: typeof phone === 'string' && phone.trim() !== '' ? phone : '—',
      };
    }
  } catch {
    // Not JSON — fall through to the placeholders.
  }
  return { name: '—', phone: '—' };
}

@Component({
  selector: 'app-order-list',
  imports: [UiButton],
  templateUrl: './order-list.html',
  styleUrl: './order-list.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class OrderList implements OnInit {
  private readonly sales = inject(SalesService);
  private readonly router = inject(Router);

  readonly orders = signal<OrderDetails[]>([]);
  readonly expandedId = signal<number | null>(null);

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

  toggleDetails(id: number): void {
    this.expandedId.update((current) => (current === id ? null : id));
  }

  isExpanded(id: number): boolean {
    return this.expandedId() === id;
  }

  statusLabel(status: OrderStatus): string {
    return STATUS_LABELS[status] ?? String(status);
  }

  statusBadgeClass(status: OrderStatus): string {
    return STATUS_BADGE_CLASSES[status] ?? 'bg-slate-100 text-slate-800';
  }

  customerOf(order: OrderDetails): { name: string; phone: string } {
    return parseCustomer(order.customerInfo);
  }

  displayPhone(order: OrderDetails): string {
    return formatPhone(this.customerOf(order).phone);
  }

  formatDate(value: string): string {
    const date = new Date(value);
    return isNaN(date.getTime()) ? value : date.toLocaleDateString();
  }

  money(value: number | string): string {
    return formatMoney(value);
  }

  lineTotal(item: OrderItemRow): number {
    return item.quantity * Number(item.priceAtSale);
  }
}
