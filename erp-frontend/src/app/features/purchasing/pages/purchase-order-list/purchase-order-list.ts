import {
  ChangeDetectionStrategy,
  Component,
  OnInit,
  computed,
  inject,
  signal,
} from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { AuthService } from '../../../../core/services/auth.service';
import { ToastService } from '../../../../core/services/toast.service';
import { isHttpError, readErrorMessage } from '../../../../core/utils/http-error';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { UiModal } from '../../../../shared/components/ui-modal/ui-modal';
import { formatCurrency, formatDateOnly, formatQuantity } from '../../../../shared/utils/format';
import { SortDirection, sortRows } from '../../../../shared/utils/sort';
import { Warehouse } from '../../../inventory/models/inventory.models';
import { InventoryService } from '../../../inventory/services/inventory';
import {
  PurchaseOrder,
  PurchaseOrderDetails,
  PurchaseOrderSource,
  PurchaseOrderStatus,
  Supplier,
} from '../../models/purchasing.models';
import { PurchasingService } from '../../services/purchasing';

// The backend serializes enums as numbers, so labels are keyed by the enum.
const STATUS_LABELS: Record<PurchaseOrderStatus, string> = {
  [PurchaseOrderStatus.Draft]: 'Чернетка',
  [PurchaseOrderStatus.Ordered]: 'Оформлено',
  [PurchaseOrderStatus.Received]: 'Отримано',
  [PurchaseOrderStatus.Cancelled]: 'Скасовано',
};

const STATUS_BADGE_CLASSES: Record<PurchaseOrderStatus, string> = {
  [PurchaseOrderStatus.Draft]: 'erp-badge--neutral',
  [PurchaseOrderStatus.Ordered]: 'erp-badge--info',
  [PurchaseOrderStatus.Received]: 'erp-badge--success',
  [PurchaseOrderStatus.Cancelled]: 'erp-badge--danger',
};

type SortKey =
  | 'number'
  | 'supplierName'
  | 'totalAmount'
  | 'status'
  | 'expectedDeliveryDate'
  | 'createdAt';

@Component({
  selector: 'app-purchase-order-list',
  imports: [UiButton, UiModal, RouterLink],
  templateUrl: './purchase-order-list.html',
  styleUrl: './purchase-order-list.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PurchaseOrderList implements OnInit {
  private readonly purchasing = inject(PurchasingService);
  private readonly inventory = inject(InventoryService);
  private readonly auth = inject(AuthService);
  private readonly toasts = inject(ToastService);
  private readonly router = inject(Router);

  readonly statuses = [
    PurchaseOrderStatus.Draft,
    PurchaseOrderStatus.Ordered,
    PurchaseOrderStatus.Received,
    PurchaseOrderStatus.Cancelled,
  ];

  // Exposed for @switch in the template (Draft/Ordered/Received/Cancelled).
  readonly Status = PurchaseOrderStatus;

  readonly rows = signal<PurchaseOrder[]>([]);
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

  // Draft is 0, so the filter signal must keep 0 as a real value (not "empty").
  readonly statusFilter = signal<PurchaseOrderStatus | null>(null);
  readonly supplierFilter = signal<number | null>(null);
  readonly warehouseFilter = signal<number | null>(null);
  readonly fromDate = signal('');
  readonly toDate = signal('');

  // True when at least one filter deviates from its empty preset; drives the
  // reset button's muted (disabled) vs armed (enabled) styling in the template.
  readonly hasActiveFilters = computed(
    () =>
      this.statusFilter() !== null ||
      this.supplierFilter() !== null ||
      this.warehouseFilter() !== null ||
      this.fromDate() !== '' ||
      this.toDate() !== '',
  );

  readonly suppliers = signal<Supplier[]>([]);
  readonly warehouses = signal<Warehouse[]>([]);
  private readonly warehouseNames = computed(
    () => new Map(this.warehouses().map((w) => [w.id, w.name])),
  );

  readonly isLoading = signal(true);
  readonly loadError = signal<string | null>(null);

  readonly sortKey = signal<SortKey | null>(null);
  readonly sortDir = signal<SortDirection>('asc');

  readonly expandedId = signal<number | null>(null);
  readonly detailsById = signal<Record<number, PurchaseOrderDetails>>({});
  readonly detailsLoadingId = signal<number | null>(null);

  readonly receiveTarget = signal<PurchaseOrder | null>(null);
  readonly receiveDetails = signal<PurchaseOrderDetails | null>(null);
  readonly showReceiveModal = signal(false);
  readonly isReceiving = signal(false);
  readonly receiveError = signal<string | null>(null);

  readonly cancelTarget = signal<PurchaseOrder | null>(null);
  readonly showCancelModal = signal(false);
  readonly isCancelling = signal(false);
  readonly cancelError = signal<string | null>(null);

  // Repost is an Admin-only repair path on the backend; hide it for Managers
  // so they never hit a 403 from a button they were allowed to see.
  readonly isAdmin = computed(() => this.auth.currentUser()?.role === 'Admin');

  readonly visibleRows = computed(() => {
    const rows = this.rows();
    const key = this.sortKey();
    if (key === null) {
      return rows;
    }
    const dir = this.sortDir();
    switch (key) {
      case 'status':
        return sortRows(rows, (row) => this.statusLabel(row.status), dir);
      case 'totalAmount':
        return sortRows(rows, (row) => Number(row.totalAmount), dir);
      case 'expectedDeliveryDate':
        return sortRows(rows, (row) => row.expectedDeliveryDate, dir);
      default:
        return sortRows(rows, (row) => row[key], dir);
    }
  });

  ngOnInit(): void {
    this.load();
    this.loadSuppliers();
    this.loadWarehouses();
  }

  load(): void {
    this.isLoading.set(true);
    this.loadError.set(null);
    this.purchasing
      .getOrders({
        status: this.statusFilter(),
        supplierId: this.supplierFilter(),
        warehouseId: this.warehouseFilter(),
        fromDate: this.fromDate() || null,
        toDate: this.toDate() || null,
        page: this.page(),
        pageSize: this.pageSize,
      })
      .pipe(finalize(() => this.isLoading.set(false)))
      .subscribe({
        next: (paged) => {
          this.rows.set(paged.items);
          this.totalCount.set(paged.totalCount);
        },
        error: (err: unknown) => {
          this.loadError.set(
            isHttpError(err, 403)
              ? 'Доступ лише для адміністратора або менеджера.'
              : 'Не вдалося завантажити замовлення на закупівлю.',
          );
        },
      });
  }

  // Suppliers are loaded with inactive ones too: historical orders keep
  // pointing at them, and the filter must be able to find those orders.
  private loadSuppliers(): void {
    this.purchasing.getSuppliers({ active: null, page: 1, pageSize: 100 }).subscribe({
      next: (paged) => this.suppliers.set(paged.items),
      error: () => this.suppliers.set([]),
    });
  }

  private loadWarehouses(): void {
    this.inventory.getWarehouses().subscribe({
      next: (warehouses) => this.warehouses.set(warehouses),
      error: () => this.warehouses.set([]),
    });
  }

  applyFilters(): void {
    this.page.set(1);
    this.load();
  }

  resetFilters(): void {
    this.statusFilter.set(null);
    this.supplierFilter.set(null);
    this.warehouseFilter.set(null);
    this.fromDate.set('');
    this.toDate.set('');
    this.applyFilters();
  }

  onStatusChange(event: Event): void {
    const raw = (event.target as HTMLSelectElement | null)?.value ?? '';
    this.statusFilter.set(raw === '' ? null : (Number(raw) as PurchaseOrderStatus));
    this.applyFilters();
  }

  onSupplierChange(event: Event): void {
    const raw = (event.target as HTMLSelectElement | null)?.value ?? '';
    this.supplierFilter.set(raw === '' ? null : Number(raw));
    this.applyFilters();
  }

  onWarehouseChange(event: Event): void {
    const raw = (event.target as HTMLSelectElement | null)?.value ?? '';
    this.warehouseFilter.set(raw === '' ? null : Number(raw));
    this.applyFilters();
  }

  // Date pickers fire change once a day is chosen, so the filter applies
  // instantly like every other control in the toolbar.
  onFromDateInput(event: Event): void {
    this.fromDate.set((event.target as HTMLInputElement | null)?.value ?? '');
    this.applyFilters();
  }

  onToDateInput(event: Event): void {
    this.toDate.set((event.target as HTMLInputElement | null)?.value ?? '');
    this.applyFilters();
  }

  previousPage(): void {
    if (this.page() <= 1) {
      return;
    }
    this.page.update((p) => p - 1);
    this.load();
  }

  nextPage(): void {
    if (this.page() >= this.totalPages()) {
      return;
    }
    this.page.update((p) => p + 1);
    this.load();
  }

  toggleSort(key: SortKey): void {
    if (this.sortKey() === key) {
      this.sortDir.update((dir) => (dir === 'asc' ? 'desc' : 'asc'));
      return;
    }
    this.sortKey.set(key);
    this.sortDir.set('asc');
  }

  sortArrow(key: SortKey): string {
    if (this.sortKey() !== key) {
      return '';
    }
    return this.sortDir() === 'asc' ? '▲' : '▼';
  }

  createOrder(): void {
    void this.router.navigate(['/purchasing', 'orders', 'create']);
  }

  editOrder(row: PurchaseOrder): void {
    void this.router.navigate(['/purchasing', 'orders', row.id, 'edit']);
  }

  toggleDetails(row: PurchaseOrder): void {
    if (this.expandedId() === row.id) {
      this.expandedId.set(null);
      return;
    }
    this.expandedId.set(row.id);
    if (this.detailsById()[row.id]) {
      return;
    }
    this.detailsLoadingId.set(row.id);
    this.purchasing.getOrder(row.id).subscribe({
      next: (details) => {
        this.cacheDetails(details);
        this.detailsLoadingId.set(null);
      },
      error: (err: unknown) => {
        this.detailsLoadingId.set(null);
        this.toasts.show(
          readErrorMessage(err, 'Не вдалося завантажити позиції замовлення.'),
        );
      },
    });
  }

  isExpanded(id: number): boolean {
    return this.expandedId() === id;
  }

  detailsOf(id: number): PurchaseOrderDetails | null {
    return this.detailsById()[id] ?? null;
  }

  markOrdered(row: PurchaseOrder): void {
    this.purchasing.markOrdered(row.id).subscribe({
      next: (updated) => {
        this.cacheDetails(updated);
        this.toasts.show(`Замовлення ${updated.number} оформлено.`);
        this.load();
      },
      error: (err: unknown) => {
        this.toasts.show(
          isHttpError(err, 409)
            ? 'Неможливо змінити статус замовлення.'
            : readErrorMessage(err, 'Не вдалося оформити замовлення.'),
        );
      },
    });
  }

  openReceive(row: PurchaseOrder): void {
    this.receiveError.set(null);
    this.receiveTarget.set(row);
    this.showReceiveModal.set(true);
    const cached = this.detailsById()[row.id];
    if (cached) {
      this.receiveDetails.set(cached);
      return;
    }
    this.receiveDetails.set(null);
    this.purchasing.getOrder(row.id).subscribe({
      next: (details) => {
        this.cacheDetails(details);
        this.receiveDetails.set(details);
      },
      error: (err: unknown) => {
        this.receiveError.set(
          readErrorMessage(err, 'Не вдалося завантажити замовлення.'),
        );
      },
    });
  }

  confirmReceive(): void {
    const target = this.receiveTarget();
    if (target === null || this.isReceiving()) {
      return;
    }
    this.isReceiving.set(true);
    this.receiveError.set(null);
    this.purchasing
      .receiveOrder(target.id)
      .pipe(finalize(() => this.isReceiving.set(false)))
      .subscribe({
        next: (updated) => {
          this.showReceiveModal.set(false);
          this.cacheDetails(updated);
          this.toasts.show(
            `Замовлення ${updated.number} отримано. Залишки оновлено.`,
          );
          this.load();
        },
        // Keep the modal open: receiving is retryable, and the message is
        // the only thing the user can act on.
        error: (err: unknown) => {
          this.receiveError.set(
            readErrorMessage(err, 'Не вдалося отримати замовлення.'),
          );
        },
      });
  }

  askCancel(row: PurchaseOrder): void {
    this.cancelError.set(null);
    this.cancelTarget.set(row);
    this.showCancelModal.set(true);
  }

  confirmCancel(): void {
    const target = this.cancelTarget();
    if (target === null || this.isCancelling()) {
      return;
    }
    this.isCancelling.set(true);
    this.cancelError.set(null);
    this.purchasing
      .cancelOrder(target.id)
      .pipe(finalize(() => this.isCancelling.set(false)))
      .subscribe({
        next: (updated) => {
          this.showCancelModal.set(false);
          this.cacheDetails(updated);
          this.toasts.show(`Замовлення ${updated.number} скасовано.`);
          this.load();
        },
        error: (err: unknown) => {
          this.cancelError.set(
            readErrorMessage(err, 'Не вдалося скасувати замовлення.'),
          );
        },
      });
  }

  repost(row: PurchaseOrder): void {
    this.purchasing.repostOrder(row.id).subscribe({
      next: (updated) => {
        this.cacheDetails(updated);
        this.toasts.show(`Проведення замовлення ${updated.number} повторено.`);
        this.load();
      },
      error: (err: unknown) => {
        this.toasts.show(
          readErrorMessage(err, 'Не вдалося повторити проведення.'),
        );
      },
    });
  }

  warehouseName(id: number): string {
    return this.warehouseNames().get(id) ?? `#${id}`;
  }

  statusLabel(status: PurchaseOrderStatus): string {
    return STATUS_LABELS[status] ?? String(status);
  }

  statusBadgeClass(status: PurchaseOrderStatus): string {
    return STATUS_BADGE_CLASSES[status] ?? 'erp-badge--neutral';
  }

  isAutoReorder(row: PurchaseOrder): boolean {
    return row.source === PurchaseOrderSource.AutoReorder;
  }

  money(value: number | string, currency: string): string {
    return formatCurrency(value, currency);
  }

  quantity(value: number): string {
    return formatQuantity(value);
  }

  dateOnly(value: string | null): string {
    return formatDateOnly(value);
  }

  dateTime(value: string): string {
    const date = new Date(value);
    return isNaN(date.getTime())
      ? value
      : date.toLocaleString('uk-UA', { dateStyle: 'short', timeStyle: 'short' });
  }

  private cacheDetails(details: PurchaseOrderDetails): void {
    this.detailsById.update((all) => ({ ...all, [details.id]: details }));
  }
}
