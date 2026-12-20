import {
  ChangeDetectionStrategy,
  Component,
  OnInit,
  computed,
  inject,
  signal,
} from '@angular/core';
import { DatePipe } from '@angular/common';
import {
  AbstractControl,
  FormBuilder,
  ReactiveFormsModule,
  ValidationErrors,
  Validators,
} from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { finalize } from 'rxjs';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { UiModal } from '../../../../shared/components/ui-modal/ui-modal';
import { UiToasts } from '../../../../shared/components/ui-toasts/ui-toasts';
import { ToastService } from '../../../../core/services/toast.service';
import { readErrorMessage } from '../../../../core/utils/http-error';
import { formatMoney } from '../../../../shared/utils/format';
import { OrderStatus } from '../../../sales/models/sales.models';
import { SalesService } from '../../../sales/services/sales';
import {
  CreateShipmentRequest,
  DeliveryProvider,
  SHIPMENT_STATUS_BADGE_CLASSES,
  SHIPMENT_STATUS_LABELS,
  Shipment,
  ShipmentQuery,
  ShipmentStatus,
} from '../../models/delivery.models';
import { DeliveryService } from '../../services/delivery';

// Mirrors the backend RuleFor(WeightKg).GreaterThan(0): the carrier rejects a
// non-positive weight, so the form blocks it before the round-trip.
function positiveWeight(control: AbstractControl): ValidationErrors | null {
  const value = control.value;
  if (typeof value !== 'number' || Number.isNaN(value)) {
    return null;
  }
  return value > 0 ? null : { positiveWeight: { value } };
}

// Mirrors GET /api/delivery/shipments (PagedResult<Shipment>) plus the
// «Створити ТТН» modal: a Paid order is picked here, the carrier creates the
// document, and the backend mirrors the tracking number back onto the order.
@Component({
  selector: 'app-shipment-list',
  imports: [DatePipe, ReactiveFormsModule, UiButton, UiModal, UiToasts],
  templateUrl: './shipment-list.html',
  styleUrl: './shipment-list.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ShipmentList implements OnInit {
  private readonly delivery = inject(DeliveryService);
  private readonly sales = inject(SalesService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly toasts = inject(ToastService);
  private readonly fb = inject(FormBuilder);

  readonly shipments = signal<Shipment[]>([]);
  readonly totalCount = signal(0);
  readonly page = signal(1);
  readonly pageSize = signal(20);
  readonly isLoading = signal(true);
  readonly loadError = signal<string | null>(null);

  // Carrier registry: feeds both the filter select and the create modal.
  readonly providers = signal<DeliveryProvider[]>([]);
  readonly activeProviders = computed(() =>
    this.providers().filter((p) => p.isActive),
  );

  // Server-side filters (ShipmentQuery): empty string means "no filter".
  readonly providerFilter = signal('');
  readonly statusFilter = signal('');
  readonly hasActiveFilters = computed(
    () => this.providerFilter() !== '' || this.statusFilter() !== '',
  );

  readonly STATUS_OPTIONS: { value: number; label: string }[] = [
    { value: ShipmentStatus.Created, label: SHIPMENT_STATUS_LABELS[ShipmentStatus.Created] },
    { value: ShipmentStatus.InTransit, label: SHIPMENT_STATUS_LABELS[ShipmentStatus.InTransit] },
    { value: ShipmentStatus.Delivered, label: SHIPMENT_STATUS_LABELS[ShipmentStatus.Delivered] },
    { value: ShipmentStatus.Exception, label: SHIPMENT_STATUS_LABELS[ShipmentStatus.Exception] },
    { value: ShipmentStatus.Cancelled, label: SHIPMENT_STATUS_LABELS[ShipmentStatus.Cancelled] },
  ];

  // Orders eligible for a ТТН: Paid ones without a tracking number yet.
  // Orders that already carry a shipment are filtered out here; the backend
  // still refuses a duplicate with 409 («ТТН уже створено») as a safety net.
  readonly paidOrders = signal<
    {
      id: number;
      customerName: string;
      customerPhone: string | null;
      shippingProviderId: number | null;
      deliveryCost: number | null;
    }[]
  >([]);
  // Deep-link state: the ?orderId= target waits for the order list before
  // the create modal opens, so the prefill and the Paid-only eligibility
  // check happen together (the order request is asynchronous).
  private pendingOrderId: number | null = null;
  readonly ordersLoaded = signal(false);
  readonly ordersError = signal<string | null>(null);

  readonly createModalOpen = signal(false);
  readonly createError = signal<string | null>(null);
  readonly isCreating = signal(false);
  readonly syncingAll = signal(false);

  // Backend mirrors (CreateShipmentValidator): order/provider required,
  // cities required <= 100, address required <= 200, name optional <= 200,
  // phone required <= 32, weight > 0, cost >= 0, comment <= 500.
  readonly createForm = this.fb.group({
    orderId: this.fb.control<number | null>(null, {
      validators: [Validators.required],
    }),
    providerId: this.fb.control<number | null>(null, {
      validators: [Validators.required],
    }),
    senderCity: this.fb.nonNullable.control('', {
      validators: [Validators.required, Validators.maxLength(100)],
    }),
    recipientCity: this.fb.nonNullable.control('', {
      validators: [Validators.required, Validators.maxLength(100)],
    }),
    recipientAddress: this.fb.nonNullable.control('', {
      validators: [Validators.required, Validators.maxLength(200)],
    }),
    recipientName: this.fb.nonNullable.control('', {
      validators: [Validators.maxLength(200)],
    }),
    recipientPhone: this.fb.nonNullable.control('', {
      validators: [Validators.required, Validators.maxLength(32)],
    }),
    weightKg: this.fb.control<number | null>(null, {
      validators: [Validators.required, positiveWeight],
    }),
    cost: this.fb.control<number | null>(null, {
      validators: [Validators.required, Validators.min(0)],
    }),
    comment: this.fb.nonNullable.control('', {
      validators: [Validators.maxLength(500)],
    }),
  });

  ngOnInit(): void {
    // «Створити ТТН» from the order list arrives as /delivery?orderId=X.
    // Read the deep link BEFORE the orders load: loadPaidOrders consumes the
    // pending id, so a synchronous order response must still find it.
    const orderId = Number(this.route.snapshot.queryParamMap.get('orderId'));
    if (Number.isInteger(orderId) && orderId > 0) {
      this.pendingOrderId = orderId;
    }

    this.loadShipments();
    this.loadProviders();
    this.loadPaidOrders();
  }

  loadShipments(): void {
    this.isLoading.set(true);
    this.loadError.set(null);
    const query: ShipmentQuery = {
      page: this.page(),
      pageSize: this.pageSize(),
      providerId:
        this.providerFilter() !== '' ? Number(this.providerFilter()) : undefined,
      status:
        this.statusFilter() !== ''
          ? (Number(this.statusFilter()) as ShipmentStatus)
          : undefined,
    };
    this.delivery.getShipments(query).subscribe({
      next: (result) => {
        this.shipments.set(result.items);
        this.totalCount.set(result.totalCount);
        this.page.set(result.page);
        this.pageSize.set(result.pageSize);
        this.isLoading.set(false);
      },
      error: () => {
        this.loadError.set('Не вдалося завантажити ТТН.');
        this.isLoading.set(false);
      },
    });
  }

  private loadProviders(): void {
    this.delivery.getProviders().subscribe({
      next: (providers) => {
        this.providers.set(providers);
        // The carrier prefill is validated against the registry. When the
        // registry arrives after the order snapshot, a deep-linked modal
        // may already be open with an empty carrier — adopt the memo now.
        // Only the carrier is re-applied: the manager may have already
        // edited the seeded cost or recipient while the registry was in flight.
        if (this.createModalOpen()) {
          const orderId = this.createForm.controls.orderId.value;
          if (orderId !== null) {
            this.adoptProviderFromOrder(orderId);
          }
        }
      },
      // A failed carrier registry must be visible: without it the create
      // modal cannot offer a provider at all.
      error: () => {
        this.providers.set([]);
        this.toasts.show('Не вдалося завантажити список перевізників.');
      },
    });
  }

  private loadPaidOrders(): void {
    this.sales.getOrders().subscribe({
      next: (orders) => {
        const eligible = orders
          .filter((o) => o.status === OrderStatus.Paid && !o.trackingNumber)
          .map((o) => ({
            id: o.id,
            customerName: o.customerName,
            customerPhone: o.customerPhone,
            shippingProviderId: o.shippingProviderId ?? null,
            deliveryCost: o.deliveryCost ?? null,
          }));
        this.paidOrders.set(eligible);
        this.ordersLoaded.set(true);
        this.ordersError.set(null);

        const pending = this.pendingOrderId;
        if (pending === null) {
          return;
        }
        this.pendingOrderId = null;
        if (eligible.some((o) => o.id === pending)) {
          this.openCreateModal(pending);
        } else if (orders.some((o) => o.id === pending && o.trackingNumber)) {
          // The order is Paid but already carries a ТТН: say the real reason.
          this.toasts.show(`ТТН для замовлення #${pending} уже створено.`);
        } else {
          // Deep-link to a non-Paid/unknown order: the form must not open
          // for it (the API would accept it, the UI rule says Paid only).
          this.toasts.show(
            `Замовлення #${pending} не оплачене або недоступне — ТТН не створено.`,
          );
        }
      },
      error: () => {
        this.paidOrders.set([]);
        this.ordersLoaded.set(true);
        this.ordersError.set('Не вдалося завантажити список замовлень.');
        this.pendingOrderId = null;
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
    this.loadShipments();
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
    this.loadShipments();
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

  statusLabel(status: ShipmentStatus): string {
    return SHIPMENT_STATUS_LABELS[status] ?? String(status);
  }

  statusBadgeClass(status: ShipmentStatus): string {
    return SHIPMENT_STATUS_BADGE_CLASSES[status] ?? 'erp-badge--neutral';
  }

  goToDetails(id: number): void {
    this.router.navigate(['/delivery', id]);
  }

  money(value: number | string): string {
    return formatMoney(value);
  }

  // --- Create modal ---------------------------------------------------------

  openCreateModal(orderId?: number): void {
    this.createError.set(null);
    this.createForm.reset();
    if (orderId !== undefined) {
      this.createForm.controls.orderId.setValue(orderId);
      this.prefillFromOrder(orderId);
    }
    this.createModalOpen.set(true);
  }

  closeCreateModal(): void {
    // Closing mid-request would let the stale response close the next
    // modal and leak its error/toast into the new attempt.
    if (this.isCreating()) {
      return;
    }
    this.createModalOpen.set(false);
    this.createError.set(null);
  }

  // The order snapshot prefills the recipient and the checkout delivery
  // intent (carrier + cost estimate); cities/address/weight stay manual
  // because no source exists for them on the order.
  onOrderChange(): void {
    const orderId = this.createForm.controls.orderId.value;
    if (orderId !== null) {
      this.prefillFromOrder(orderId);
    }
  }

  private prefillFromOrder(orderId: number): void {
    const order = this.paidOrders().find((o) => o.id === orderId);
    if (!order) {
      return;
    }
    this.createForm.controls.recipientName.setValue(order.customerName ?? '');
    this.createForm.controls.recipientPhone.setValue(order.customerPhone ?? '');
    this.adoptProviderFromOrder(orderId);
    // The checkout cost is an estimate: it seeds the field and the manager
    // corrects it to the carrier's real tariff — the created ТТН overwrites
    // the order mirror either way.
    this.createForm.controls.cost.setValue(order.deliveryCost);
  }

  // The carrier memo is an unvalidated plain id (no cross-schema FK):
  // adopt it only while it exists in the active registry, otherwise the
  // select would hold a value no option renders.
  private adoptProviderFromOrder(orderId: number): void {
    const order = this.paidOrders().find((o) => o.id === orderId);
    if (!order) {
      return;
    }
    this.createForm.controls.providerId.setValue(
      order.shippingProviderId !== null &&
        this.activeProviders().some((p) => p.id === order.shippingProviderId)
        ? order.shippingProviderId
        : null,
    );
  }

  submitCreate(): void {
    if (this.createForm.invalid || this.isCreating()) {
      this.createForm.markAllAsTouched();
      return;
    }
    const value = this.createForm.getRawValue();
    const request: CreateShipmentRequest = {
      orderId: value.orderId as number,
      providerId: value.providerId as number,
      senderCity: value.senderCity,
      recipientCity: value.recipientCity,
      recipientAddress: value.recipientAddress,
      recipientName: value.recipientName || null,
      recipientPhone: value.recipientPhone,
      weightKg: value.weightKg as number,
      cost: value.cost as number,
      comment: value.comment || null,
    };
    this.isCreating.set(true);
    this.createError.set(null);
    this.delivery
      .createShipment(request)
      .pipe(finalize(() => this.isCreating.set(false)))
      .subscribe({
        next: (created) => {
          this.createModalOpen.set(false);
          this.toasts.show(
            `ТТН ${created.trackingNumber ? `№${created.trackingNumber}` : `#${created.id}`} створено.`,
          );
          this.loadShipments();
        },
        // 409 (ТТН already exists) and 502 (carrier failure) carry the
        // backend message; show it inside the modal, keep the form filled.
        error: (err: unknown) => {
          this.createError.set(
            readErrorMessage(err, 'Не вдалося створити ТТН.'),
          );
        },
      });
  }

  // --- Sync all ---------------------------------------------------------------

  syncAll(): void {
    if (this.syncingAll()) {
      return;
    }
    this.syncingAll.set(true);
    this.delivery
      .syncAll()
      .pipe(finalize(() => this.syncingAll.set(false)))
      .subscribe({
        next: (result) => {
          this.toasts.show(`Синхронізовано ТТН: ${result.syncedCount}.`);
          this.loadShipments();
        },
        error: (err: unknown) => {
          this.toasts.show(
            readErrorMessage(err, 'Не вдалося синхронізувати ТТН.'),
          );
        },
      });
  }
}
