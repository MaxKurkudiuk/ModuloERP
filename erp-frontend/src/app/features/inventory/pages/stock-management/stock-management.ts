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
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { UiInput } from '../../../../shared/components/ui-input/ui-input';
import { UiModal } from '../../../../shared/components/ui-modal/ui-modal';
import { TableColumn, UiTable } from '../../../../shared/components/ui-table/ui-table';
import { AdjustStockRequest, StockRow } from '../../models/inventory.models';
import { InventoryService } from '../../services/inventory';

const POSITIVE_INTEGER = '^[1-9][0-9]*$';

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

  readonly isLoading = signal(true);
  readonly isSaving = signal(false);
  readonly showModal = signal(false);
  readonly loadError = signal<string | null>(null);
  readonly saveError = signal<string | null>(null);

  readonly operation = signal<'receive' | 'writeoff'>('receive');

  // NOTE: the plan calls for an item dropdown, but the backend exposes no catalog
  // endpoint (controllers: auth, warehouses, stocks only), so there is nothing to
  // populate it from. ItemId is entered manually — see the placeholder hint.
  readonly form = new FormGroup({
    itemId: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, Validators.pattern(POSITIVE_INTEGER)],
    }),
    quantity: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, Validators.pattern(POSITIVE_INTEGER)],
    }),
  });

  private warehouseId = 0;

  ngOnInit(): void {
    const id = Number(this.id());
    if (!Number.isInteger(id) || id <= 0) {
      this.loadError.set('Невірний ідентифікатор складу в адресі');
      this.isLoading.set(false);
      return;
    }
    this.warehouseId = id;
    this.loadStocks();
  }

  loadStocks(): void {
    this.isLoading.set(true);
    this.loadError.set(null);
    this.inventory.getStocks(this.warehouseId).subscribe({
      next: (stocks) => {
        this.stocks.set(stocks);
        this.isLoading.set(false);
      },
      error: () => {
        this.loadError.set('Не вдалося завантажити залишки товарів');
        this.isLoading.set(false);
      },
    });
  }

  openModal(): void {
    this.form.reset();
    this.operation.set('receive');
    this.saveError.set(null);
    this.showModal.set(true);
  }

  save(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    const amount = parseInt(this.form.controls.quantity.value, 10);
    const request: AdjustStockRequest = {
      warehouseId: this.warehouseId,
      itemId: parseInt(this.form.controls.itemId.value, 10),
      // Signed delta: positive = receive, negative = write-off (backend floors at 0).
      quantity: this.operation() === 'receive' ? amount : -amount,
    };
    this.isSaving.set(true);
    this.saveError.set(null);
    this.inventory.adjustStock(request).subscribe({
      next: () => {
        this.isSaving.set(false);
        this.showModal.set(false);
        this.loadStocks();
      },
      error: () => {
        this.isSaving.set(false);
        this.saveError.set('Не вдалося провести операцію');
      },
    });
  }
}
