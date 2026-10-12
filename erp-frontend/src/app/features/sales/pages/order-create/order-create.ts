import {
  ChangeDetectionStrategy,
  Component,
  OnInit,
  inject,
  signal,
} from '@angular/core';
import {
  FormArray,
  FormBuilder,
  FormControl,
  FormGroup,
  ReactiveFormsModule,
  Validators,
} from '@angular/forms';
import { Router } from '@angular/router';
import { finalize } from 'rxjs';
import { StockRow, Warehouse } from '../../../inventory/models/inventory.models';
import { InventoryService } from '../../../inventory/services/inventory';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { UiInput } from '../../../../shared/components/ui-input/ui-input';
import {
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
  // Stock rows of the selected warehouse — the item dropdown source.
  // (There is no catalog endpoint, so only stocked items can be sold.)
  readonly stocks = signal<StockRow[]>([]);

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
      validators: [Validators.required],
    }),
    items: this.fb.array<FormGroup<OrderItemForm>>([]),
  });

  get itemsFormArray(): FormArray<FormGroup<OrderItemForm>> {
    return this.form.controls.items;
  }

  ngOnInit(): void {
    this.loadWarehouses();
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

  onWarehouseChange(): void {
    const warehouseId = this.form.controls.warehouseId.value;
    this.itemsFormArray.clear();
    this.addItemRow();
    if (warehouseId == null) {
      this.stocks.set([]);
      return;
    }
    this.inventory.getStocks(warehouseId).subscribe({
      next: (stocks) => this.stocks.set(stocks),
      error: () => this.loadError.set('Не вдалося завантажити залишки складу.'),
    });
  }

  addItemRow(): void {
    this.itemsFormArray.push(
      this.fb.group({
        itemId: this.fb.control<number | null>(null, {
          validators: [Validators.required],
        }),
        quantity: this.fb.control(1, {
          nonNullable: true,
          validators: [Validators.required, Validators.min(1)],
        }),
      }),
    );
  }

  removeItemRow(index: number): void {
    this.itemsFormArray.removeAt(index);
    if (this.itemsFormArray.length === 0) {
      this.addItemRow();
    }
  }

  save(): void {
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
}
