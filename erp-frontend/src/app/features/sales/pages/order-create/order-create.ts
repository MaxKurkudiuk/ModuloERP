import {
  ChangeDetectionStrategy,
  Component,
  OnInit,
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
import { Router } from '@angular/router';
import { finalize } from 'rxjs';
import { StockRow, Warehouse } from '../../../inventory/models/inventory.models';
import { InventoryService } from '../../../inventory/services/inventory';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { UiInput } from '../../../../shared/components/ui-input/ui-input';
import { formatMoney, validateUkrainianPhone } from '../../../../shared/utils/format';
import {
  CatalogItem,
  CreateOrderItemRequest,
  CreateOrderRequest,
} from '../../models/sales.models';
import { SalesService } from '../../services/sales';

interface OrderItemForm {
  itemId: FormControl<number | null>;
  quantity: FormControl<number>;
}

@Component({
  selector: 'app-order-create',
  imports: [ReactiveFormsModule, UiButton, UiInput],
  templateUrl: './order-create.html',
  styleUrl: './order-create.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class OrderCreate implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly sales = inject(SalesService);
  private readonly inventory = inject(InventoryService);
  private readonly router = inject(Router);

  readonly warehouses = signal<Warehouse[]>([]);
  readonly catalog = signal<CatalogItem[]>([]);
  // Stock rows of the selected warehouse — availability hints for the dropdown.
  // (There is no other per-warehouse availability source.)
  readonly stocks = signal<StockRow[]>([]);

  readonly total = signal(0);
  readonly isLoading = signal(true);
  readonly isSaving = signal(false);
  readonly loadError = signal<string | null>(null);
  readonly saveError = signal<string | null>(null);

  // Backend mirrors: warehouseId required (Range 1+), phone required,
  // name optional, at least one item with quantity >= 1.
  readonly form = this.fb.group({
    warehouseId: this.fb.control<number | null>(null, {
      validators: [Validators.required],
    }),
    customerName: this.fb.control('', { nonNullable: true }),
    customerPhone: this.fb.control('', {
      nonNullable: true,
      // Incomplete mask ("234234", half-typed) and complete-but-foreign
      // numbers ("+38 (454)...") both block saving, with distinct messages.
      validators: [Validators.required, validateUkrainianPhone],
    }),
    items: this.fb.array<FormGroup<OrderItemForm>>([]),
  });

  get itemsFormArray(): FormArray<FormGroup<OrderItemForm>> {
    return this.form.controls.items;
  }

  // Quantity must not exceed the selected warehouse stock.
  // Runs on every row value change; re-triggered manually after stocks load.
  private readonly itemRowValidator = (
    group: AbstractControl,
  ): ValidationErrors | null => {
    const itemId = group.get('itemId')?.value as number | null;
    const quantity = group.get('quantity')?.value as number | null;
    if (itemId == null || quantity == null) {
      return null;
    }
    const available = this.availableOf(itemId);
    if (available != null && quantity > available) {
      return { exceedsStock: { max: available } };
    }
    return null;
  };

  constructor() {
    // Live total: recompute whenever any row changes (Stage 11.5).
    this.form.valueChanges.pipe(takeUntilDestroyed()).subscribe(() => this.updateTotal());
  }

  ngOnInit(): void {
    this.loadWarehouses();
    this.loadCatalog();
    this.addItemRow();
  }

  loadWarehouses(): void {
    this.isLoading.set(true);
    this.loadError.set(null);
    this.inventory
      .getWarehouses()
      .pipe(finalize(() => this.isLoading.set(false)))
      .subscribe({
        next: (warehouses) => this.warehouses.set(warehouses),
        error: () => this.loadError.set('Не вдалося завантажити склади.'),
      });
  }

  loadCatalog(): void {
    this.sales.getCatalogItems().subscribe({
      next: (items) => {
        this.catalog.set(items);
        this.updateTotal();
      },
      error: () => this.loadError.set('Не вдалося завантажити каталог товарів.'),
    });
  }

  onWarehouseChange(): void {
    const warehouseId = this.form.controls.warehouseId.value;
    this.itemsFormArray.clear();
    this.addItemRow();
    if (warehouseId == null) {
      this.stocks.set([]);
      return;
    }
    this.inventory.getStocks(warehouseId).subscribe({
      next: (stocks) => {
        this.stocks.set(stocks);
        // Stock limits changed under the rows — re-run the validator.
        this.itemsFormArray.controls.forEach((row) => row.updateValueAndValidity());
      },
      error: () => this.loadError.set('Не вдалося завантажити залишки складу.'),
    });
  }

  addItemRow(): void {
    this.itemsFormArray.push(
      this.fb.group(
        {
          itemId: this.fb.control<number | null>(null, {
            validators: [Validators.required],
          }),
          quantity: this.fb.control(1, {
            nonNullable: true,
            validators: [Validators.required, Validators.min(1)],
          }),
        },
        { validators: this.itemRowValidator },
      ),
    );
  }

  removeItemRow(index: number): void {
    this.itemsFormArray.removeAt(index);
    if (this.itemsFormArray.length === 0) {
      this.addItemRow();
    }
  }

  // Catalog for one dropdown row: items already picked in *other* rows are
  // excluded, so the same product can't be added twice (bump quantity instead).
  availableCatalog(exceptIndex: number): CatalogItem[] {
    const taken = new Set(
      this.itemsFormArray.controls
        .filter((_, index) => index !== exceptIndex)
        .map((row) => row.controls.itemId.value)
        .filter((id) => id != null),
    );
    return this.catalog().filter((c) => !taken.has(c.id));
  }

  // Stock ceiling for a row, for the "Максимум: N" hint.
  // Shown only after the user touched the row (no red on pristine rows).
  stockErrorMax(index: number): number | null {
    const row = this.itemsFormArray.at(index);
    if (!row.touched && !row.controls.quantity.touched) {
      return null;
    }
    const err = row.errors?.['exceedsStock'] as { max?: unknown } | null | undefined;
    return typeof err?.max === 'number' ? err.max : null;
  }

  priceOf(itemId: number | null): number {
    if (itemId == null) {
      return 0;
    }
    return this.catalog().find((c) => c.id === itemId)?.basePrice ?? 0;
  }

  // Available units on the selected warehouse, or null when unknown
  // (no warehouse chosen yet). Missing row means zero stock.
  availableOf(itemId: number | null): number | null {
    if (itemId == null || this.form.controls.warehouseId.value == null) {
      return null;
    }
    return this.stocks().find((s) => s.itemId === itemId)?.quantity ?? 0;
  }

  isOutOfStock(itemId: number | null): boolean {
    return this.availableOf(itemId) === 0;
  }

  money(value: number | string): string {
    return formatMoney(value);
  }

  cancel(): void {
    this.router.navigate(['/sales']);
  }

  save(): void {
    // Drop placeholder rows where no product was picked.
    for (let i = this.itemsFormArray.length - 1; i >= 0; i--) {
      if (this.itemsFormArray.at(i).controls.itemId.value == null) {
        this.itemsFormArray.removeAt(i);
      }
    }
    if (this.itemsFormArray.length === 0) {
      this.addItemRow();
    }
    if (this.form.invalid || this.isSaving()) {
      this.form.markAllAsTouched();
      return;
    }
    const value = this.form.getRawValue();
    const request: CreateOrderRequest = {
      warehouseId: value.warehouseId as number,
      customerInfo: {
        name: value.customerName,
        phone: value.customerPhone,
      },
      items: value.items.map(
        (row): CreateOrderItemRequest => ({
          itemId: row.itemId as number,
          quantity: row.quantity,
        }),
      ),
    };
    this.isSaving.set(true);
    this.saveError.set(null);
    this.sales
      .createOrder(request)
      .pipe(finalize(() => this.isSaving.set(false)))
      .subscribe({
        next: () => this.router.navigate(['/sales']),
        error: (err: { status?: number }) =>
          this.saveError.set(
            err?.status === 409
              ? 'Недостатньо товару на складі для цього замовлення.'
              : 'Не вдалося зберегти замовлення.',
          ),
      });
  }

  private updateTotal(): void {
    // Rows with errors (empty, zero, over stock) don't count toward the total.
    const sum = this.itemsFormArray.controls.reduce((acc, row) => {
      if (row.invalid) {
        return acc;
      }
      const qty = row.controls.quantity.value ?? 0;
      return acc + this.priceOf(row.controls.itemId.value) * qty;
    }, 0);
    this.total.set(sum);
  }
}
