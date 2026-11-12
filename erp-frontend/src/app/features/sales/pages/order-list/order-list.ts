import {
  ChangeDetectionStrategy,
  Component,
  OnInit,
  computed,
  inject,
  signal,
} from '@angular/core';
import { Router } from '@angular/router';
import { ConnectedPosition, OverlayModule } from '@angular/cdk/overlay';
import { finalize } from 'rxjs';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { formatMoney, formatPhone } from '../../../../shared/utils/format';
import { SortDirection, sortRows } from '../../../../shared/utils/sort';
import {
  OrderDetails,
  OrderItemRow,
  OrderStatus,
  PaymentStatus,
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

const STATUS_DOT_CLASSES: Record<OrderStatus, string> = {
  [OrderStatus.Pending]: 'bg-amber-500',
  [OrderStatus.Paid]: 'bg-green-500',
  [OrderStatus.Shipped]: 'bg-blue-500',
  [OrderStatus.Cancelled]: 'bg-red-500',
};

// Payment status labels and badge classes (financial, independent of logistics).
const PAYMENT_LABELS: Record<PaymentStatus, string> = {
  [PaymentStatus.Unpaid]: 'Не оплачено',
  [PaymentStatus.Paid]: 'Оплачено',
  [PaymentStatus.Cancelled]: 'Скасовано',
};

const PAYMENT_BADGE_CLASSES: Record<PaymentStatus, string> = {
  [PaymentStatus.Unpaid]: 'bg-slate-100 text-slate-800',
  [PaymentStatus.Paid]: 'bg-green-100 text-green-800',
  [PaymentStatus.Cancelled]: 'bg-red-100 text-red-800',
};

// Overlay positions for the status menu, in preference order: below the
// badge, falling back above it. CDK renders the panel outside the table's
// scroll container, so it is never clipped on small tables or last rows.
const MENU_POSITIONS: ConnectedPosition[] = [
  { originX: 'start', originY: 'bottom', overlayX: 'start', overlayY: 'top', offsetY: 4 },
  { originX: 'start', originY: 'top', overlayX: 'start', overlayY: 'bottom', offsetY: -4 },
];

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
  imports: [UiButton, OverlayModule],
  templateUrl: './order-list.html',
  styleUrl: './order-list.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class OrderList implements OnInit {
  private readonly sales = inject(SalesService);
  private readonly router = inject(Router);

  readonly orders = signal<OrderDetails[]>([]);
  readonly expandedId = signal<number | null>(null);
  readonly statusMenuFor = signal<number | null>(null);
  // Optimistic overrides: picked statuses render at once, then the backend
  // confirms (success syncs the row, failure rolls back to the snapshot).
  readonly statusOverrides = signal<Record<number, OrderStatus>>({});
  // Cancelled orders stay visible by default (audit trail); the checkbox hides them.
  readonly showCancelled = signal(true);

  // Column sorting: null = backend order, click toggles asc → desc.
  readonly sortKey = signal<'id' | 'createdAt' | 'totalAmount' | 'status' | null>(null);
  readonly sortDir = signal<SortDirection>('asc');

  readonly visibleOrders = computed(() => {
    const filtered = this.showCancelled()
      ? this.orders()
      : this.orders().filter((o) => this.displayStatus(o) !== OrderStatus.Cancelled);
    const key = this.sortKey();
    if (key === null) {
      return filtered;
    }
    const dir = this.sortDir();
    if (key === 'status') {
      return sortRows(filtered, (o) => this.statusLabel(this.displayStatus(o)), dir);
    }
    return sortRows(
      filtered,
      (o) => (key === 'totalAmount' ? Number(o.totalAmount) : o[key]),
      dir,
    );
  });

  toggleSort(key: 'id' | 'createdAt' | 'totalAmount' | 'status'): void {
    if (this.sortKey() === key) {
      this.sortDir.update((d) => (d === 'asc' ? 'desc' : 'asc'));
    } else {
      this.sortKey.set(key);
      this.sortDir.set('asc');
    }
  }

  sortArrow(key: 'id' | 'createdAt' | 'totalAmount' | 'status'): string {
    if (this.sortKey() !== key) {
      return '';
    }
    return this.sortDir() === 'asc' ? '▲' : '▼';
  }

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

  paymentLabel(status: PaymentStatus): string {
    return PAYMENT_LABELS[status] ?? String(status);
  }

  paymentBadgeClass(status: PaymentStatus): string {
    return PAYMENT_BADGE_CLASSES[status] ?? 'bg-slate-100 text-slate-800';
  }

  readonly STATUS_OPTIONS: { value: OrderStatus; label: string; dot: string }[] = [
    { value: OrderStatus.Pending, label: STATUS_LABELS[OrderStatus.Pending], dot: STATUS_DOT_CLASSES[OrderStatus.Pending] },
    { value: OrderStatus.Paid, label: STATUS_LABELS[OrderStatus.Paid], dot: STATUS_DOT_CLASSES[OrderStatus.Paid] },
    { value: OrderStatus.Shipped, label: STATUS_LABELS[OrderStatus.Shipped], dot: STATUS_DOT_CLASSES[OrderStatus.Shipped] },
    { value: OrderStatus.Cancelled, label: STATUS_LABELS[OrderStatus.Cancelled], dot: STATUS_DOT_CLASSES[OrderStatus.Cancelled] },
  ];

  toggleStatusMenu(id: number): void {
    this.statusMenuFor.update((current) => (current === id ? null : id));
  }

  isStatusMenuOpen(id: number): boolean {
    return this.statusMenuFor() === id;
  }

  readonly MENU_POSITIONS = MENU_POSITIONS;

  closeStatusMenu(): void {
    this.statusMenuFor.set(null);
  }

  displayStatus(order: OrderDetails): OrderStatus {
    return this.statusOverrides()[order.id] ?? order.status;
  }

  selectStatus(order: OrderDetails, status: OrderStatus): void {
    // Optimistic update: render at once, confirm with the backend.
    const snapshot = this.statusOverrides();
    this.statusOverrides.set({ ...snapshot, [order.id]: status });
    this.closeStatusMenu();
    this.sales.updateOrderStatus(order.id, status).subscribe({
      next: (updated) => {
        // Server is the source of truth — sync the row, drop the override.
        this.orders.update((list) =>
          list.map((o) => (o.id === updated.id ? updated : o)),
        );
        this.statusOverrides.update((all) => {
          const rest = { ...all };
          delete rest[order.id];
          return rest;
        });
      },
      // Roll back the optimistic update; the global handler already toasted.
      error: () => this.statusOverrides.set(snapshot),
    });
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
