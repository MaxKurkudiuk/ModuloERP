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
import { AuthService } from '../../../../core/services/auth.service';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { formatMoney, formatPhone, formatQuantity } from '../../../../shared/utils/format';
import { SortDirection, sortRows } from '../../../../shared/utils/sort';
import {
  DeliveryStatus,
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
  [OrderStatus.Pending]: 'erp-badge--warning',
  [OrderStatus.Paid]: 'erp-badge--success',
  [OrderStatus.Shipped]: 'erp-badge--info',
  [OrderStatus.Cancelled]: 'erp-badge--danger',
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
  [PaymentStatus.Unpaid]: 'erp-badge--neutral',
  [PaymentStatus.Paid]: 'erp-badge--success',
  [PaymentStatus.Cancelled]: 'erp-badge--danger',
};

// Delivery lifecycle labels (Stage 28): the Sales-side mirror of the carrier
// status, shown next to the tracking number once a ТТН exists. None = no ТТН.
const DELIVERY_LABELS: Record<DeliveryStatus, string> = {
  [DeliveryStatus.None]: '—',
  [DeliveryStatus.Created]: 'ТТН створено',
  [DeliveryStatus.InTransit]: 'В дорозі',
  [DeliveryStatus.Delivered]: 'Доставлено',
  [DeliveryStatus.Exception]: 'Проблема',
  [DeliveryStatus.Cancelled]: 'Скасовано',
};

const DELIVERY_BADGE_CLASSES: Record<DeliveryStatus, string> = {
  [DeliveryStatus.None]: 'erp-badge--neutral',
  [DeliveryStatus.Created]: 'erp-badge--info',
  [DeliveryStatus.InTransit]: 'erp-badge--accent',
  [DeliveryStatus.Delivered]: 'erp-badge--success',
  [DeliveryStatus.Exception]: 'erp-badge--danger',
  [DeliveryStatus.Cancelled]: 'erp-badge--neutral',
};

// Overlay positions for the status menu, in preference order: below the
// badge, falling back above it. CDK renders the panel outside the table's
// scroll container, so it is never clipped on small tables or last rows.
const MENU_POSITIONS: ConnectedPosition[] = [
  { originX: 'start', originY: 'bottom', overlayX: 'start', overlayY: 'top', offsetY: 4 },
  { originX: 'start', originY: 'top', overlayX: 'start', overlayY: 'bottom', offsetY: -4 },
];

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
  private readonly auth = inject(AuthService);

  // The delivery API is Admin/Manager-only (DeliveryController), so the
  // «Створити ТТН» action stays hidden from roles without that access.
  readonly canCreateShipment = computed(() => {
    const role = this.auth.currentUser()?.role;
    return role === 'Admin' || role === 'Manager';
  });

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
    return STATUS_BADGE_CLASSES[status] ?? 'erp-badge--neutral';
  }

  paymentLabel(status: PaymentStatus): string {
    return PAYMENT_LABELS[status] ?? String(status);
  }

  paymentBadgeClass(status: PaymentStatus): string {
    return PAYMENT_BADGE_CLASSES[status] ?? 'erp-badge--neutral';
  }

  deliveryLabel(status: DeliveryStatus): string {
    return DELIVERY_LABELS[status] ?? String(status);
  }

  deliveryBadgeClass(status: DeliveryStatus): string {
    return DELIVERY_BADGE_CLASSES[status] ?? 'erp-badge--neutral';
  }

  // Stage 28 Крок 5: the delivery list opens its create modal preselected
  // for this order (the modal validates the Paid-only rule itself).
  createShipment(orderId: number): void {
    this.router.navigate(['/delivery'], { queryParams: { orderId } });
  }

  readonly STATUS_OPTIONS: { value: OrderStatus; label: string; dot: string }[] = [
    { value: OrderStatus.Pending, label: STATUS_LABELS[OrderStatus.Pending], dot: STATUS_DOT_CLASSES[OrderStatus.Pending] },
    { value: OrderStatus.Paid, label: STATUS_LABELS[OrderStatus.Paid], dot: STATUS_DOT_CLASSES[OrderStatus.Paid] },
    { value: OrderStatus.Shipped, label: STATUS_LABELS[OrderStatus.Shipped], dot: STATUS_DOT_CLASSES[OrderStatus.Shipped] },
    { value: OrderStatus.Cancelled, label: STATUS_LABELS[OrderStatus.Cancelled], dot: STATUS_DOT_CLASSES[OrderStatus.Cancelled] },
  ];

  // Exposed for the template's Paid-status check.
  readonly OrderStatus = OrderStatus;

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

  // Snapshots taken at checkout; legacy orders may have an empty name/phone.
  customerName(order: OrderDetails): string {
    const name = order.customerName?.trim();
    return name ? name : '—';
  }

  displayPhone(order: OrderDetails): string {
    const phone = order.customerPhone?.trim();
    return phone ? formatPhone(phone) : '—';
  }

  // Legacy rows predate the CRM migration and carry no customer reference.
  isLegacy(order: OrderDetails): boolean {
    return order.customerId === null;
  }

  quantity(value: number): string {
    return formatQuantity(value);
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
