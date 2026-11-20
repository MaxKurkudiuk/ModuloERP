import {
  ChangeDetectionStrategy,
  Component,
  OnInit,
  computed,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  AbstractControl,
  FormArray,
  FormBuilder,
  FormControl,
  FormGroup,
  ReactiveFormsModule,
  ValidationErrors,
  Validators,
} from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { ToastService } from '../../../../core/services/toast.service';
import { readErrorMessage } from '../../../../core/utils/http-error';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { UiInput } from '../../../../shared/components/ui-input/ui-input';
import { formatCurrency, formatQuantity } from '../../../../shared/utils/format';
import { CatalogItem } from '../../../catalog/models/catalog.models';
import { CatalogService } from '../../../catalog/services/catalog';
import { Warehouse } from '../../../inventory/models/inventory.models';
import { InventoryService } from '../../../inventory/services/inventory';
import {
  CreatePurchaseOrderRequest,
  PurchaseOrderDetails,
  PurchaseOrderStatus,
  Supplier,
  SupplierItem,
} from '../../models/purchasing.models';
import { PurchasingService } from '../../services/purchasing';

interface PurchaseOrderLineForm {
  itemId: FormControl<number | null>;
  quantity: FormControl<number | null>;
  unitCost: FormControl<number | null>;
}

// Mirrors CreatePurchaseOrderItemValidator: Quantity is an int > 0.
// (0.5 would fail JSON int binding on the backend, so block it here.)
function positiveInteger(control: AbstractControl): ValidationErrors | null {
  const value = control.value;
  if (value == null || value === '') {
    return null;
  }
  return Number.isInteger(value) && value > 0 ? null : { positiveInteger: true };
}

// Mirrors the backend's ExpectedDeliveryDate rule: not before yesterday
// (it compares against UtcNow.Date.AddDays(-1), so a UTC/local date skew of
// one day is tolerated on purpose).
function notPastDate(control: AbstractControl): ValidationErrors | null {
  const raw = (control.value ?? '') as string;
  if (raw === '') {
    return null;
  }
  const value = new Date(`${raw}T00:00:00`);
  if (isNaN(value.getTime())) {
    return { invalidDate: true };
  }
  const floor = new Date();
  floor.setHours(0, 0, 0, 0);
  floor.setDate(floor.getDate() - 1);
  return value < floor ? { pastDate: true } : null;
}

const MAX_LINES = 100;

@Component({
  selector: 'app-purchase-order-create',
  imports: [ReactiveFormsModule, RouterLink, UiButton, UiInput],
  templateUrl: './purchase-order-create.html',
  styleUrl: './purchase-order-create.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PurchaseOrderCreate implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly purchasing = inject(PurchasingService);
  private readonly inventory = inject(InventoryService);
  private readonly catalogService = inject(CatalogService);
  private readonly toasts = inject(ToastService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);

  private readonly rawOrderId = this.route.snapshot.paramMap.get('id');
  private readonly orderId =
    this.rawOrderId === null ? null : Number(this.rawOrderId);

  // Set while an existing draft is being pushed into the form: patching
  // supplierId fires valueChanges, which would otherwise wipe the lines.
  private isPrefilling = false;

  readonly isEditMode = this.orderId !== null;
  readonly orderNumber = signal('');

  readonly suppliers = signal<Supplier[]>([]);
  readonly warehouses = signal<Warehouse[]>([]);
  readonly catalog = signal<CatalogItem[]>([]);
  readonly priceRows = signal<SupplierItem[]>([]);

  readonly itemSearch = signal('');
  readonly subtotal = signal(0);

  readonly isLoading = signal(true);
  readonly loadError = signal<string | null>(null);
  readonly isSaving = signal(false);
  readonly saveError = signal<string | null>(null);

  // Non-Draft orders are read-only; an inactive supplier can't be saved
  // (the backend's GetActiveSupplierAsync rejects it).
  readonly isLocked = signal(false);
  readonly inactiveSupplier = signal(false);
  readonly isBlocked = computed(() => this.isLocked() || this.inactiveSupplier());

  readonly form = this.fb.group({
    supplierId: this.fb.control<number | null>(null, {
      validators: [Validators.required],
    }),
    warehouseId: this.fb.control<number | null>(null, {
      validators: [Validators.required],
    }),
    expectedDeliveryDate: this.fb.control('', {
      nonNullable: true,
      validators: [notPastDate],
    }),
    notes: this.fb.control('', {
      nonNullable: true,
      validators: [Validators.maxLength(1000)],
    }),
    items: this.fb.array<FormGroup<PurchaseOrderLineForm>>([]),
  });

  get itemsFormArray(): FormArray<FormGroup<PurchaseOrderLineForm>> {
    return this.form.controls.items;
  }

  readonly currency = computed(() => {
    const supplierId = this.form.controls.supplierId.value;
    const supplier = this.suppliers().find((s) => s.id === supplierId);
    if (supplier) {
      return supplier.currency;
    }
    // Edit mode: the supplier row may still be loading — the price rows
    // already carry the same currency (it is inherited from the supplier).
    return this.priceRows()[0]?.currency ?? 'UAH';
  });

  // A single search box narrows the option list of every row; rows also
  // exclude products already picked in other rows.
  readonly filteredCatalog = computed(() => {
    const needle = this.itemSearch().trim().toLowerCase();
    if (needle === '') {
      return this.catalog();
    }
    return this.catalog().filter(
      (item) =>
        item.code.toLowerCase().includes(needle) ||
        item.name.toLowerCase().includes(needle),
    );
  });

  constructor() {
    // Live total: recompute whenever any line changes.
    this.form.valueChanges.pipe(takeUntilDestroyed()).subscribe(() => this.updateTotal());
  }

  ngOnInit(): void {
    this.loadWarehouses();
    this.loadCatalog();

    if (this.orderId === null) {
      this.loadSuppliers();
      this.addLine();
      return;
    }

    // Edit mode: the supplier list must be in place before the draft's
    // (possibly inactive) supplier is merged into it.
    this.loadSuppliers(() => this.loadOrder());
  }

  private loadWarehouses(): void {
    this.inventory
      .getWarehouses()
      .pipe(
        finalize(() => {
          // Edit mode owns the spinner until the order itself has loaded.
          if (this.orderId === null) {
            this.isLoading.set(false);
          }
        }),
      )
      .subscribe({
        next: (warehouses) => this.warehouses.set(warehouses),
        error: () => this.loadError.set('Не вдалося завантажити склади.'),
      });
  }

  private loadCatalog(): void {
    this.catalogService.getItems().subscribe({
      next: (items) => {
        this.catalog.set(items);
        this.updateTotal();
      },
      error: () => this.loadError.set('Не вдалося завантажити каталог товарів.'),
    });
  }

  private loadSuppliers(after?: () => void): void {
    this.purchasing
      .getSuppliers({ active: true, page: 1, pageSize: 100 })
      .subscribe({
        next: (paged) => {
          this.suppliers.set(paged.items);
          after?.();
        },
        error: () => {
          this.suppliers.set([]);
          this.loadError.set('Не вдалося завантажити постачальників.');
          after?.();
        },
      });
  }

  private loadOrder(): void {
    if (this.orderId === null) {
      return;
    }
    this.isLoading.set(true);
    this.loadError.set(null);
    this.purchasing
      .getOrder(this.orderId)
      .pipe(finalize(() => this.isLoading.set(false)))
      .subscribe({
        next: (details) => this.fillFromOrder(details),
        error: (err: unknown) => {
          this.loadError.set(
            readErrorMessage(err, 'Не вдалося завантажити замовлення.'),
          );
        },
      });
  }

  private fillFromOrder(details: PurchaseOrderDetails): void {
    this.orderNumber.set(details.number);
    this.isPrefilling = true;
    this.form.patchValue({
      supplierId: details.supplierId,
      warehouseId: details.warehouseId,
      expectedDeliveryDate: details.expectedDeliveryDate ?? '',
      notes: details.notes,
    });
    this.itemsFormArray.clear();
    for (const line of details.items) {
      this.itemsFormArray.push(
        this.buildLine({ itemId: line.itemId, quantity: line.quantity, unitCost: line.unitCost }),
      );
    }
    if (this.itemsFormArray.length === 0) {
      this.addLine();
    }
    this.isPrefilling = false;

    this.ensureSupplier(details.supplierId);
    this.loadPrices(details.supplierId);

    if (details.status !== PurchaseOrderStatus.Draft) {
      this.isLocked.set(true);
      this.form.disable();
    }
    this.updateTotal();
  }

  // A draft can point at a supplier that has since been deactivated: it is not
  // in the active-only list, so fetch it and keep it selectable (flagged).
  private ensureSupplier(supplierId: number): void {
    if (this.suppliers().some((s) => s.id === supplierId)) {
      return;
    }
    this.purchasing.getSupplier(supplierId).subscribe({
      next: (supplier) => {
        this.suppliers.update((list) => [...list, supplier]);
        if (!supplier.isActive) {
          this.inactiveSupplier.set(true);
        }
      },
      error: () => {
        // The draft still renders; saving will surface the backend message.
      },
    });
  }

  private loadPrices(supplierId: number): void {
    this.purchasing.getSupplierItems(supplierId).subscribe({
      next: (items) => {
        this.priceRows.set(items);
        this.updateTotal();
      },
      error: () => this.priceRows.set([]),
    });
  }

  onSupplierChange(): void {
    if (this.isPrefilling) {
      return;
    }
    const supplierId = this.form.controls.supplierId.value;
    this.inactiveSupplier.set(false);
    this.priceRows.set([]);
    // Prices belong to the supplier, so the old lines can't be carried over.
    this.itemsFormArray.clear();
    this.addLine();
    if (supplierId !== null) {
      this.loadPrices(supplierId);
    }
    this.updateTotal();
  }

  addLine(): void {
    if (this.itemsFormArray.length >= MAX_LINES) {
      return;
    }
    this.itemsFormArray.push(this.buildLine());
    this.updateTotal();
  }

  removeLine(index: number): void {
    this.itemsFormArray.removeAt(index);
    if (this.itemsFormArray.length === 0) {
      this.addLine();
    }
    this.updateTotal();
  }

  onItemSearchInput(event: Event): void {
    this.itemSearch.set((event.target as HTMLInputElement | null)?.value ?? '');
  }

  onItemChange(index: number): void {
    const row = this.itemsFormArray.at(index);
    const price = this.priceRowOf(row.controls.itemId.value);
    // No active price row → leave the field empty so the user must enter one
    // (the backend refuses to guess a price in that case).
    row.controls.unitCost.setValue(price?.unitCost ?? null);
  }

  availableCatalog(exceptIndex: number): CatalogItem[] {
    const taken = new Set(
      this.itemsFormArray.controls
        .filter((_, index) => index !== exceptIndex)
        .map((row) => row.controls.itemId.value)
        .filter((id): id is number => id !== null),
    );
    return this.filteredCatalog().filter((item) => !taken.has(item.id));
  }

  priceRowOf(itemId: number | null): SupplierItem | null {
    if (itemId === null) {
      return null;
    }
    return (
      this.priceRows().find((row) => row.itemId === itemId && row.isActive) ?? null
    );
  }

  hasNoPrice(index: number): boolean {
    const row = this.itemsFormArray.at(index);
    const itemId = row.controls.itemId.value;
    if (itemId === null || this.priceRowOf(itemId) !== null) {
      return false;
    }
    // The hint only asks for a manual price; drop it as soon as one is typed.
    const cost = row.controls.unitCost.value;
    return cost === null || cost === undefined;
  }

  // Informational only: the backend does not enforce the price list's
  // MinOrderQuantity, but ordering below it usually gets rejected by phone.
  minOrderHint(index: number): number | null {
    const row = this.itemsFormArray.at(index);
    const price = this.priceRowOf(row.controls.itemId.value);
    if (price === null) {
      return null;
    }
    const quantity = row.controls.quantity.value ?? 0;
    return price.minOrderQuantity > quantity ? price.minOrderQuantity : null;
  }

  lineTotal(index: number): number {
    const row = this.itemsFormArray.at(index);
    const quantity = row.controls.quantity.value ?? 0;
    const unitCost = row.controls.unitCost.value ?? 0;
    return quantity * unitCost;
  }

  money(value: number): string {
    return formatCurrency(value, this.currency());
  }

  priceLabel(itemId: number): string | null {
    const row = this.priceRowOf(itemId);
    return row === null ? null : formatCurrency(row.unitCost, row.currency);
  }

  // Option text: code · name — price (price omitted when the supplier has no
  // active price row, which also signals "enter it manually").
  itemLabel(item: CatalogItem): string {
    const price = this.priceLabel(item.id);
    return price === null
      ? `${item.code} · ${item.name}`
      : `${item.code} · ${item.name} — ${price}`;
  }

  supplierError(): string {
    const control = this.form.controls.supplierId;
    return control.touched && control.invalid ? 'Оберіть постачальника.' : '';
  }

  warehouseError(): string {
    const control = this.form.controls.warehouseId;
    return control.touched && control.invalid ? 'Оберіть склад.' : '';
  }

  dateError(): string {
    const control = this.form.controls.expectedDeliveryDate;
    if (!control.touched || control.valid) {
      return '';
    }
    return control.hasError('pastDate')
      ? 'Дата не може бути в минулому.'
      : 'Некоректна дата.';
  }

  notesError(): string {
    return this.form.controls.notes.hasError('maxlength')
      ? 'Нотатки не можуть перевищувати 1000 символів.'
      : '';
  }

  quantity(value: number): string {
    return formatQuantity(value);
  }

  supplierLabel(supplier: Supplier): string {
    return `${supplier.name}${supplier.isActive ? '' : ' (неактивний)'}`;
  }

  cancel(): void {
    void this.router.navigate(['/purchasing', 'orders']);
  }

  save(): void {
    if (this.isBlocked() || this.isSaving()) {
      return;
    }

    // Drop placeholder rows where no product was picked (sales does the same).
    for (let i = this.itemsFormArray.length - 1; i >= 0; i--) {
      if (this.itemsFormArray.at(i).controls.itemId.value === null) {
        this.itemsFormArray.removeAt(i);
      }
    }
    if (this.itemsFormArray.length === 0) {
      this.addLine();
    }
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    const value = this.form.getRawValue();
    const request: CreatePurchaseOrderRequest = {
      supplierId: value.supplierId as number,
      warehouseId: value.warehouseId as number,
      expectedDeliveryDate: value.expectedDeliveryDate || null,
      notes: value.notes.trim(),
      items: value.items.map((row) => ({
        itemId: row.itemId as number,
        quantity: Number(row.quantity),
        unitCost: Number(row.unitCost),
      })),
    };

    this.isSaving.set(true);
    this.saveError.set(null);
    const request$ =
      this.orderId === null
        ? this.purchasing.createOrder(request)
        : this.purchasing.updateOrder(this.orderId, request);

    request$.pipe(finalize(() => this.isSaving.set(false))).subscribe({
      next: () => {
        this.toasts.show(
          this.orderId === null ? 'Чернетку замовлення створено.' : 'Чернетку оновлено.',
        );
        void this.router.navigate(['/purchasing', 'orders']);
      },
      error: (err: unknown) => {
        this.saveError.set(readErrorMessage(err, 'Не вдалося зберегти замовлення.'));
      },
    });
  }

  private buildLine(
    seed?: { itemId: number | null; quantity: number | null; unitCost: number | null },
  ): FormGroup<PurchaseOrderLineForm> {
    return this.fb.group({
      itemId: this.fb.control<number | null>(seed?.itemId ?? null, {
        validators: [Validators.required],
      }),
      quantity: this.fb.control<number | null>(seed?.quantity ?? 1, {
        validators: [Validators.required, positiveInteger],
      }),
      unitCost: this.fb.control<number | null>(seed?.unitCost ?? null, {
        validators: [Validators.required, Validators.min(0)],
      }),
    });
  }

  private updateTotal(): void {
    const sum = this.itemsFormArray.controls.reduce((acc, row) => {
      const quantity = row.controls.quantity.value ?? 0;
      const unitCost = row.controls.unitCost.value ?? 0;
      return acc + quantity * unitCost;
    }, 0);
    this.subtotal.set(sum);
  }
}
