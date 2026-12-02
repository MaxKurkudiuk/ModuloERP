import {
  ChangeDetectionStrategy,
  Component,
  OnInit,
  Signal,
  computed,
  inject,
  input,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  AbstractControl,
  FormControl,
  FormGroup,
  ReactiveFormsModule,
  ValidationErrors,
  Validators,
} from '@angular/forms';
import { RouterLink } from '@angular/router';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { UiInput } from '../../../../shared/components/ui-input/ui-input';
import { UiModal } from '../../../../shared/components/ui-modal/ui-modal';
import { TableColumn, UiTable } from '../../../../shared/components/ui-table/ui-table';
import { CreateItemRequest } from '../../../catalog/models/catalog.models';
import { CatalogService } from '../../../catalog/services/catalog';
import { CatalogItem } from '../../../sales/models/sales.models';
import {
  AdjustStockRequest,
  StockRow,
  TransferStockRequest,
  Warehouse,
} from '../../models/inventory.models';
import { InventoryService } from '../../services/inventory';

const POSITIVE_INTEGER = '^[1-9][0-9]*$';

type StockOperation = 'receive' | 'writeoff' | 'transfer';

@Component({
  selector: 'app-stock-management',
  imports: [ReactiveFormsModule, RouterLink, UiButton, UiInput, UiModal, UiTable],
  templateUrl: './stock-management.html',
  styleUrl: './stock-management.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class StockManagement implements OnInit {
  // Bound from the :id route param via withComponentInputBinding (app.config.ts).
  readonly id = input.required<string>();

  private readonly inventory = inject(InventoryService);
  private readonly catalogService = inject(CatalogService);

  readonly columns: TableColumn[] = [
    { key: 'itemCode', label: 'Код товару' },
    { key: 'itemName', label: 'Назва' },
    { key: 'quantity', label: 'Кількість', type: 'number', align: 'center' },
  ];

  readonly stocks = signal<StockRow[]>([]);
  readonly tableRows = computed<Record<string, unknown>[]>(() =>
    this.stocks().map((s) => ({ itemCode: s.itemCode, itemName: s.itemName, quantity: s.quantity })),
  );
  readonly warehouseName: Signal<string | null> = computed(
    () => this.stocks()[0]?.warehouseName ?? null,
  );

  readonly catalog = signal<CatalogItem[]>([]);
  readonly warehouses = signal<Warehouse[]>([]);
  readonly otherWarehouses = computed(() =>
    this.warehouses().filter((w) => w.id !== this.warehouseId),
  );

  // Searchable item picker: free text filters the catalog, a pick is required.
  readonly searchControl = new FormControl('', { nonNullable: true });
  readonly query = signal('');
  readonly selectedItem = signal<CatalogItem | null>(null);
  readonly showDropdown = signal(false);
  readonly filteredCatalog = computed(() => {
    const q = this.query().trim().toLowerCase();
    const items = this.catalog();
    if (q === '') {
      return items.slice(0, 20);
    }
    return items
      .filter(
        (c) => c.code.toLowerCase().includes(q) || c.name.toLowerCase().includes(q),
      )
      .slice(0, 20);
  });

  // Live availability of the picked item on this warehouse.
  readonly availableHint = computed<number | null>(() => {
    const item = this.selectedItem();
    if (item === null) {
      return null;
    }
    return this.stocks().find((s) => s.itemId === item.id)?.quantity ?? 0;
  });

  readonly isLoading = signal(true);
  readonly isSaving = signal(false);
  readonly showModal = signal(false);
  readonly loadError = signal<string | null>(null);
  readonly saveError = signal<string | null>(null);
  readonly itemError = signal<string | null>(null);
  readonly targetError = signal<string | null>(null);

  readonly operation = signal<StockOperation>('receive');
  readonly targetWarehouseId = new FormControl<number | null>(null);

  // Quick-create: inline mini-form that replaces the item picker.
  readonly isCreatingItem = signal(false);
  readonly isQuickSaving = signal(false);
  readonly quickError = signal<string | null>(null);

  // Mirrors CreateItemValidator: Code required ≤64, Name required 3–255, Price ≥ 0.
  readonly quickForm = new FormGroup({
    code: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, Validators.maxLength(64)],
    }),
    name: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, Validators.minLength(3), Validators.maxLength(255)],
    }),
    basePrice: new FormControl<number | null>(null, {
      validators: [Validators.required, Validators.min(0)],
    }),
  });

  // Write-off and transfer must not exceed the available stock.
  private readonly stockCeilingValidator = (
    group: AbstractControl,
  ): ValidationErrors | null => {
    const op = this.operation();
    if (op !== 'writeoff' && op !== 'transfer') {
      return null;
    }
    const qty = Number(group.get('quantity')?.value);
    const available = this.availableHint();
    if (!Number.isFinite(qty) || available === null) {
      return null;
    }
    return qty > available ? { exceedsStock: { max: available } } : null;
  };

  readonly form = new FormGroup(
    {
      quantity: new FormControl('', {
        nonNullable: true,
        validators: [Validators.required, Validators.pattern(POSITIVE_INTEGER)],
      }),
    },
    { validators: this.stockCeilingValidator },
  );

  private warehouseId = 0;

  constructor() {
    this.searchControl.valueChanges.pipe(takeUntilDestroyed()).subscribe((value) => {
      this.query.set(value ?? '');
      const selected = this.selectedItem();
      if (selected !== null && value !== this.itemLabel(selected)) {
        this.selectedItem.set(null);
      }
      this.itemError.set(null);
      this.form.updateValueAndValidity();
    });
  }

  ngOnInit(): void {
    const id = Number(this.id());
    if (!Number.isInteger(id) || id <= 0) {
      this.loadError.set('Невірний ідентифікатор складу в адресі');
      this.isLoading.set(false);
      return;
    }
    this.warehouseId = id;
    this.loadStocks();
    this.loadCatalog();
    this.loadWarehouses();
  }

  loadStocks(): void {
    this.isLoading.set(true);
    this.loadError.set(null);
    this.inventory.getStocks(this.warehouseId).subscribe({
      next: (stocks) => {
        this.stocks.set(stocks);
        this.isLoading.set(false);
        this.form.updateValueAndValidity();
      },
      error: () => {
        this.loadError.set('Не вдалося завантажити залишки товарів');
        this.isLoading.set(false);
      },
    });
  }

  loadCatalog(): void {
    this.inventory.getCatalogItems().subscribe({
      next: (items) => this.catalog.set(items),
      error: () => this.loadError.set('Не вдалося завантажити каталог товарів.'),
    });
  }

  loadWarehouses(): void {
    this.inventory.getWarehouses().subscribe({
      next: (warehouses) => this.warehouses.set(warehouses),
      error: () => this.loadError.set('Не вдалося завантажити список складів.'),
    });
  }

  itemLabel(item: CatalogItem): string {
    return `${item.code} · ${item.name}`;
  }

  selectItem(item: CatalogItem): void {
    this.selectedItem.set(item);
    this.searchControl.setValue(this.itemLabel(item), { emitEvent: false });
    this.query.set('');
    this.showDropdown.set(false);
    this.itemError.set(null);
    this.form.updateValueAndValidity();
  }

  setOperation(operation: StockOperation): void {
    this.operation.set(operation);
    this.targetError.set(null);
    this.form.updateValueAndValidity();
  }

  // Displayed under the quantity input once the row was touched.
  stockErrorMax(): number | null {
    const err = this.form.errors?.['exceedsStock'] as { max?: unknown } | undefined;
    if (typeof err?.max !== 'number') {
      return null;
    }
    if (!this.form.touched && !this.form.controls.quantity.touched) {
      return null;
    }
    return err.max;
  }

  openModal(): void {
    this.form.reset();
    this.searchControl.reset();
    this.selectedItem.set(null);
    this.targetWarehouseId.reset();
    this.operation.set('receive');
    this.saveError.set(null);
    this.itemError.set(null);
    this.targetError.set(null);
    this.quickForm.reset();
    this.quickError.set(null);
    this.isCreatingItem.set(false);
    this.showModal.set(true);
  }

  startQuickCreate(): void {
    this.quickForm.reset();
    this.quickError.set(null);
    this.isCreatingItem.set(true);
  }

  cancelQuickCreate(): void {
    this.isCreatingItem.set(false);
    this.quickError.set(null);
  }

  saveQuickItem(): void {
    if (this.quickForm.invalid) {
      this.quickForm.markAllAsTouched();
      return;
    }
    const value = this.quickForm.getRawValue();
    const request: CreateItemRequest = {
      code: value.code.trim(),
      name: value.name.trim(),
      basePrice: value.basePrice as number,
    };
    this.isQuickSaving.set(true);
    this.quickError.set(null);
    this.catalogService.createItem(request).subscribe({
      next: (created) => {
        this.isQuickSaving.set(false);
        this.isCreatingItem.set(false);
        this.catalog.update((list) => [...list, created]);
        this.selectItem(created);
      },
      error: (err: unknown) => {
        this.isQuickSaving.set(false);
        this.quickError.set(readItemError(err));
      },
    });
  }

  save(): void {
    const item = this.selectedItem();
    if (item === null) {
      this.itemError.set('Оберіть товар зі списку.');
      this.searchControl.markAsTouched();
      return;
    }
    if (this.operation() === 'transfer' && this.targetWarehouseId.value == null) {
      this.targetError.set('Оберіть склад-отримувач.');
      return;
    }
    if (this.form.invalid || this.isSaving()) {
      this.form.markAllAsTouched();
      return;
    }
    const amount = parseInt(this.form.controls.quantity.value, 10);
    this.isSaving.set(true);
    this.saveError.set(null);

    if (this.operation() === 'transfer') {
      const request: TransferStockRequest = {
        fromWarehouseId: this.warehouseId,
        toWarehouseId: this.targetWarehouseId.value as number,
        itemId: item.id,
        quantity: amount,
      };
      this.inventory.transferStock(request).subscribe({
        next: (row) => this.onSaved(row),
        error: () => this.onSaveFailed(),
      });
      return;
    }

    const request: AdjustStockRequest = {
      warehouseId: this.warehouseId,
      itemId: item.id,
      // Signed delta: positive = receive, negative = write-off (backend floors at 0).
      quantity: this.operation() === 'receive' ? amount : -amount,
    };
    this.inventory.adjustStock(request).subscribe({
      next: (row) => this.onSaved(row),
      error: () => this.onSaveFailed(),
    });
  }

  // The POST already returns the committed row, so the table updates from it.
  // Do not reload here: a reload can outrun the read-model projection and show
  // the pre-operation quantity again. The next full load happens on reopening
  // the page (or a manual navigation), by which time the projection has caught up.
  private onSaved(row: StockRow): void {
    this.isSaving.set(false);
    this.showModal.set(false);
    this.upsertStock(row);
  }

  private upsertStock(row: StockRow): void {
    this.stocks.update((stocks) => {
      const index = stocks.findIndex((s) => s.itemId === row.itemId);
      if (index === -1) {
        return [...stocks, row];
      }
      const next = stocks.slice();
      // Keep the local read-model id: it is an opaque key and must not switch
      // to the write-side stock id carried by the POST response.
      next[index] = { ...row, id: stocks[index].id };
      return next;
    });
    this.form.updateValueAndValidity();
  }

  private onSaveFailed(): void {
    this.isSaving.set(false);
    this.saveError.set('Не вдалося провести операцію');
  }
}

// Prefers the backend message (duplicate-SKU detail, validation messages).
function readItemError(err: unknown): string {
  const error = (err as { error?: unknown } | null)?.error;
  if (typeof error === 'string' && error) {
    return error;
  }
  if (typeof error === 'object' && error !== null) {
    const problem = error as { title?: unknown; detail?: unknown; errors?: unknown };
    if (problem.errors && typeof problem.errors === 'object') {
      const first = Object.values(problem.errors as Record<string, unknown>).flat()[0];
      if (typeof first === 'string' && first) {
        return first;
      }
    }
    if (typeof problem.detail === 'string' && problem.detail) {
      return problem.detail;
    }
    if (typeof problem.title === 'string' && problem.title) {
      return problem.title;
    }
  }
  return 'Не вдалося зберегти товар.';
}
