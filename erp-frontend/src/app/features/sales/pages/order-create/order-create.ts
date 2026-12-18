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
import { Router } from '@angular/router';
import {
  Observable,
  Subject,
  catchError,
  debounceTime,
  finalize,
  of,
  switchMap,
} from 'rxjs';
import { CustomerPicker } from '../../../crm/components/customer-picker/customer-picker';
import {
  CustomerDetails,
  CustomerQuote,
  CustomerStatus,
} from '../../../crm/models/crm.models';
import { CrmService } from '../../../crm/services/crm';
import { StockRow, Warehouse } from '../../../inventory/models/inventory.models';
import { InventoryService } from '../../../inventory/services/inventory';
import { DeliveryProvider } from '../../../delivery/models/delivery.models';
import { DeliveryService } from '../../../delivery/services/delivery';
import { isHttpError, readErrorMessage } from '../../../../core/utils/http-error';
import {
  AutocompleteOption,
  UiAutocomplete,
} from '../../../../shared/components/ui-autocomplete/ui-autocomplete';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { UiInput } from '../../../../shared/components/ui-input/ui-input';
import { formatMoney, formatQuantity } from '../../../../shared/utils/format';
import {
  CatalogItem,
  CreateOrderItemRequest,
  CreateOrderRequest,
} from '../../models/sales.models';
import { SalesService } from '../../services/sales';
import { clearDraft, loadDraft, saveDraft } from '../../services/order-draft';

interface OrderItemForm {
  itemId: FormControl<number | null>;
  quantity: FormControl<number>;
  // Stage 26: the visible autocomplete text. Not sent to the API and not part
  // of the draft — `itemId` remains the source of truth for the order line.
  search: FormControl<string>;
}

// Stage 21.9: the order is priced by CRM. The form only carries the customer
// id and the points the customer wants to spend; the live quote supplies the
// discount, the redemption cap and the amount payable, and the backend
// re-quotes authoritatively on save.
@Component({
  selector: 'app-order-create',
  imports: [ReactiveFormsModule, UiAutocomplete, UiButton, UiInput, CustomerPicker],
  templateUrl: './order-create.html',
  styleUrl: './order-create.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class OrderCreate implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly sales = inject(SalesService);
  private readonly crm = inject(CrmService);
  private readonly inventory = inject(InventoryService);
  private readonly delivery = inject(DeliveryService);
  private readonly router = inject(Router);

  readonly warehouses = signal<Warehouse[]>([]);
  readonly catalog = signal<CatalogItem[]>([]);
  // Stage 28: active carriers for the optional delivery prefill select.
  readonly deliveryProviders = signal<DeliveryProvider[]>([]);
  // A failing carrier registry must be visible: without this flag an empty
  // select is indistinguishable from «no active carriers configured».
  readonly deliveryProvidersError = signal(false);
  // Stock rows of the selected warehouse — availability hints for the dropdown.
  // (There is no other per-warehouse availability source.)
  readonly stocks = signal<StockRow[]>([]);

  // Live subtotal (catalog price × quantity). The CRM quote is authoritative
  // for the discount, the points and the amount payable.
  readonly total = signal(0);
  readonly isLoading = signal(true);
  readonly isSaving = signal(false);
  readonly loadError = signal<string | null>(null);
  readonly saveError = signal<string | null>(null);

  // Stage 26: Local Storage draft state. `restoredDraftAt` drives the
  // "draft restored" notice; `hasDraft` shows the clear action in the header.
  readonly restoredDraftAt = signal<string | null>(null);
  readonly hasDraft = signal(false);
  private draftEnabled = true;

  readonly selectedCustomer = signal<CustomerDetails | null>(null);
  readonly quote = signal<CustomerQuote | null>(null);
  readonly isQuoting = signal(false);
  readonly quoteError = signal<string | null>(null);

  // The API rejects inactive/blocked customers; blocking the submit here turns
  // that into an inline hint instead of a round-trip error.
  readonly isCustomerActive = computed(
    () => this.selectedCustomer()?.status === CustomerStatus.Active,
  );

  // Backend mirrors: warehouseId required (Range 1+), customerId required
  // (Range 1+), redeemPoints >= 0, at least one item with quantity >= 1.
  readonly form = this.fb.group({
    warehouseId: this.fb.control<number | null>(null, {
      validators: [Validators.required],
    }),
    customerId: this.fb.control<number | null>(null, {
      validators: [Validators.required],
    }),
    redeemPoints: this.fb.control(0, {
      nonNullable: true,
      validators: [Validators.min(0)],
    }),
    // Stage 28 Крок 5: optional delivery prefill. The ТТН created later
    // through ERP.Modules.Delivery may overwrite both values.
    shippingProviderId: this.fb.control<number | null>(null),
    deliveryCost: this.fb.control<number | null>(null, {
      validators: [Validators.min(0)],
    }),
    items: this.fb.array<FormGroup<OrderItemForm>>([]),
  });

  private readonly quoteTrigger$ = new Subject<void>();
  // Tracks the last customer id so switching customers resets the points input
  // without depending on the picker's asynchronous detail load.
  private lastCustomerId: number | null = null;
  // Last-seen delivery prefill values: the quote never depends on them, so a
  // change in these two fields alone must not schedule a CRM round-trip.
  private lastShippingProviderId: number | null = null;
  private lastDeliveryCost: number | null = null;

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
    // Recompute the subtotal immediately and schedule a debounced quote; a
    // keystroke in the points field or a quantity change cancels the previous
    // request through switchMap.
    this.form.valueChanges.pipe(takeUntilDestroyed()).subscribe((value) => {
      const customerId = this.form.controls.customerId.value;
      if (customerId !== this.lastCustomerId) {
        this.lastCustomerId = customerId;
        // Points from the previous customer must not leak into the new quote.
        this.form.controls.redeemPoints.setValue(0, { emitEvent: false });
        this.quote.set(null);
        this.quoteError.set(null);
      }
      this.updateTotal();
      const providerId = value.shippingProviderId ?? null;
      const cost = value.deliveryCost ?? null;
      const deliveryChanged =
        providerId !== this.lastShippingProviderId ||
        cost !== this.lastDeliveryCost;
      this.lastShippingProviderId = providerId;
      this.lastDeliveryCost = cost;
      if (!deliveryChanged) {
        this.quoteTrigger$.next();
      }
    });

    this.quoteTrigger$
      .pipe(
        debounceTime(300),
        switchMap(() => this.requestQuote()),
        takeUntilDestroyed(),
      )
      .subscribe((quote) => {
        this.quote.set(quote);
        if (quote === null) {
          return;
        }
        // CRM clamps to balance/20 %/remainder; mirror the applied count so the
        // input never shows more points than the quote actually redeemed.
        const redeem = this.form.controls.redeemPoints;
        if ((redeem.value ?? 0) > quote.maxRedeemablePoints) {
          redeem.setValue(quote.maxRedeemablePoints, { emitEvent: false });
        }
      });

    // Every form edit refreshes the Local Storage draft. The debounce keeps
    // quantity typing from writing on each keystroke; an empty form removes
    // the stored key instead of leaving a meaningless draft behind.
    this.form.valueChanges
      .pipe(debounceTime(300), takeUntilDestroyed())
      .subscribe(() => this.persistDraft());
  }

  ngOnInit(): void {
    // Restore before the first row is added so a saved draft keeps its lines.
    this.restoreDraft();
    this.loadWarehouses();
    this.loadCatalog();
    this.loadDeliveryProviders();
    if (this.itemsFormArray.length === 0) {
      this.addItemRow();
    }
  }

  loadDeliveryProviders(): void {
    this.delivery.getProviders().subscribe({
      next: (providers) => {
        this.deliveryProviders.set(providers.filter((p) => p.isActive));
        this.deliveryProvidersError.set(false);
      },
      // A failing carrier registry must not block the order form; the
      // prefill select simply stays empty with an inline explanation.
      error: () => {
        this.deliveryProviders.set([]);
        this.deliveryProvidersError.set(true);
      },
    });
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
        // Restored draft rows were created before the catalog arrived.
        this.syncItemSearchLabels();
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
    this.loadStocks(warehouseId);
  }

  private loadStocks(warehouseId: number): void {
    this.inventory.getStocks(warehouseId).subscribe({
      next: (stocks) => {
        this.stocks.set(stocks);
        // Stock limits changed under the rows — re-run the validator.
        this.itemsFormArray.controls.forEach((row) => row.updateValueAndValidity());
      },
      error: () => this.loadError.set('Не вдалося завантажити залишки складу.'),
    });
  }

  // The picker owns lookup/display; the page only needs the selected card to
  // gate submit on the customer status.
  onCustomerSelected(customer: CustomerDetails | null): void {
    this.selectedCustomer.set(customer);
    if (customer === null) {
      // The picker clears the control without emitting valueChanges, so reset
      // the quote-dependent state here.
      this.form.controls.redeemPoints.setValue(0, { emitEvent: false });
      this.quote.set(null);
      this.quoteError.set(null);
    }
  }

  addItemRow(itemId: number | null = null, quantity = 1): void {
    this.itemsFormArray.push(this.createItemRow(itemId, quantity));
  }

  private createItemRow(
    itemId: number | null,
    quantity: number,
  ): FormGroup<OrderItemForm> {
    return this.fb.group<OrderItemForm>({
      itemId: this.fb.control(itemId, {
        validators: [Validators.required],
      }),
      quantity: this.fb.control(quantity, {
        nonNullable: true,
        validators: [Validators.required, Validators.min(1)],
      }),
      search: this.fb.control(itemId === null ? '' : this.itemSearchLabel(itemId), {
        nonNullable: true,
      }),
    }, { validators: this.itemRowValidator });
  }

  removeItemRow(index: number): void {
    this.itemsFormArray.removeAt(index);
    if (this.itemsFormArray.length === 0) {
      this.addItemRow();
    }
  }

  // Catalog for one autocomplete row: items already picked in *other* rows are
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

  // Stage 26: options for the row autocomplete. Labels carry code, name, price
  // and the warehouse balance; out-of-stock items stay visible but disabled.
  itemOptions(exceptIndex: number): AutocompleteOption[] {
    return this.availableCatalog(exceptIndex).map((item) => ({
      id: item.id,
      label: this.optionLabel(item),
      disabled: this.isOutOfStock(item.id),
    }));
  }

  onItemSelect(index: number, itemId: AutocompleteOption['id']): void {
    const id = Number(itemId);
    const row = this.itemsFormArray.at(index);
    row.controls.itemId.setValue(id);
    row.controls.itemId.markAsTouched();
    row.controls.search.setValue(this.itemSearchLabel(id), { emitEvent: false });
  }

  // Typing invalidates a previous pick: keeping the old itemId would let the
  // user submit a product the visible text no longer matches.
  onItemSearch(index: number, text: string): void {
    const row = this.itemsFormArray.at(index);
    row.controls.search.setValue(text, { emitEvent: false });
    const selectedId = row.controls.itemId.value;
    if (selectedId !== null && text !== this.itemSearchLabel(selectedId)) {
      row.controls.itemId.setValue(null);
    }
  }

  itemSearchLabel(itemId: number): string {
    const item = this.catalog().find((c) => c.id === itemId);
    return item ? `${item.code} · ${item.name}` : '';
  }

  // Price/stock hint under a picked row, or null while the row is empty.
  stockHint(index: number): string | null {
    const itemId = this.itemsFormArray.at(index).controls.itemId.value;
    if (itemId === null) {
      return null;
    }
    const item = this.catalog().find((c) => c.id === itemId);
    if (!item) {
      return null;
    }
    const price = `Ціна: ${this.money(item.basePrice)}`;
    const available = this.availableOf(itemId);
    if (available === null) {
      return price;
    }
    return available === 0
      ? `${price} · Немає в наявності`
      : `${price} · В наявності: ${this.quantity(available)}`;
  }

  private optionLabel(item: CatalogItem): string {
    const base = `${item.code} · ${item.name} — ${this.money(item.basePrice)}`;
    const available = this.availableOf(item.id);
    if (available === null) {
      return base;
    }
    return available === 0
      ? `${base} (немає в наявності)`
      : `${base} (в наявності: ${this.quantity(available)})`;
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

  quantity(value: number): string {
    return formatQuantity(value);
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
    if (this.form.invalid || this.isSaving() || !this.isCustomerActive()) {
      this.form.markAllAsTouched();
      return;
    }
    const value = this.form.getRawValue();
    const request: CreateOrderRequest = {
      warehouseId: value.warehouseId as number,
      customerId: value.customerId as number,
      redeemPoints: this.redeemPointsValue(),
      items: value.items.map(
        (row): CreateOrderItemRequest => ({
          itemId: row.itemId as number,
          quantity: row.quantity,
        }),
      ),
      // Stage 28 Крок 5: optional delivery prefill - only sent when provided
      // (the backend validates the fields only when they are present).
      ...(value.shippingProviderId !== null
        ? { shippingProviderId: value.shippingProviderId }
        : {}),
      ...(value.deliveryCost !== null
        ? { deliveryCost: value.deliveryCost }
        : {}),
    };
    this.isSaving.set(true);
    this.saveError.set(null);
    this.sales
      .createOrder(request)
      .pipe(finalize(() => this.isSaving.set(false)))
      .subscribe({
        next: () => {
          // The order is persisted — the draft must not survive it.
          this.draftEnabled = false;
          clearDraft();
          this.hasDraft.set(false);
          this.restoredDraftAt.set(null);
          this.router.navigate(['/sales']);
        },
        error: (err: unknown) => {
          this.saveError.set(
            isHttpError(err, 409)
              ? 'Недостатньо товару на складі для цього замовлення.'
              : readErrorMessage(err, 'Не вдалося зберегти замовлення.'),
          );
        },
      });
  }

  // --- Draft ---------------------------------------------------------------

  // Header action: drop the stored draft and start from a clean form.
  clearDraftAndReset(): void {
    clearDraft();
    this.restoredDraftAt.set(null);
    this.hasDraft.set(false);
    this.lastCustomerId = null;
    this.lastShippingProviderId = null;
    this.lastDeliveryCost = null;
    this.itemsFormArray.clear();
    this.form.reset({
      warehouseId: null,
      customerId: null,
      redeemPoints: 0,
      shippingProviderId: null,
      deliveryCost: null,
    });
    this.selectedCustomer.set(null);
    this.quote.set(null);
    this.quoteError.set(null);
    this.stocks.set([]);
    this.addItemRow();
    this.form.markAsUntouched();
    this.updateTotal();
  }

  draftSavedAtLabel(savedAt: string): string {
    const date = new Date(savedAt);
    if (Number.isNaN(date.getTime())) {
      return savedAt;
    }
    return new Intl.DateTimeFormat('uk-UA', {
      dateStyle: 'short',
      timeStyle: 'short',
    }).format(date);
  }

  // Runs before the first row is created so the restored lines survive.
  private restoreDraft(): void {
    const draft = loadDraft();
    if (draft === null) {
      return;
    }
    if (
      draft.warehouseId === null &&
      draft.customerId === null &&
      draft.redeemPoints === 0 &&
      draft.items.length === 0 &&
      (draft.shippingProviderId ?? null) === null &&
      (draft.deliveryCost ?? null) === null
    ) {
      // A meaningless draft (e.g. written by an older build) is discarded.
      clearDraft();
      return;
    }
    this.form.patchValue(
      {
        warehouseId: draft.warehouseId,
        customerId: draft.customerId,
        redeemPoints: Math.max(0, Math.trunc(draft.redeemPoints)),
        // Older drafts predate the delivery fields: absent means unset.
        shippingProviderId: draft.shippingProviderId ?? null,
        deliveryCost: draft.deliveryCost ?? null,
      },
      { emitEvent: false },
    );
    this.lastCustomerId = draft.customerId;
    this.lastShippingProviderId = draft.shippingProviderId ?? null;
    this.lastDeliveryCost = draft.deliveryCost ?? null;

    this.itemsFormArray.clear();
    for (const line of draft.items) {
      const itemId = Math.trunc(line.itemId);
      if (itemId < 1) {
        continue;
      }
      this.addItemRow(itemId, Math.max(1, Math.trunc(line.quantity)));
    }
    if (this.itemsFormArray.length === 0) {
      this.addItemRow();
    }
    this.itemsFormArray.controls.forEach((row) => row.updateValueAndValidity());
    this.syncItemSearchLabels();
    if (draft.warehouseId !== null) {
      this.loadStocks(draft.warehouseId);
    }
    this.updateTotal();
    this.quoteTrigger$.next();
    this.restoredDraftAt.set(draft.savedAt);
    this.hasDraft.set(true);
  }

  private persistDraft(): void {
    if (!this.draftEnabled) {
      return;
    }
    const value = this.form.getRawValue();
    const items = value.items.flatMap((row) =>
      row.itemId === null
        ? []
        : [{ itemId: row.itemId, quantity: row.quantity }],
    );
    const redeemPoints = this.redeemPointsValue();
    if (
      value.warehouseId === null &&
      value.customerId === null &&
      redeemPoints === 0 &&
      items.length === 0 &&
      value.shippingProviderId === null &&
      value.deliveryCost === null
    ) {
      clearDraft();
      this.hasDraft.set(false);
      return;
    }
    saveDraft({
      warehouseId: value.warehouseId,
      customerId: value.customerId,
      redeemPoints,
      items,
      shippingProviderId: value.shippingProviderId,
      deliveryCost: value.deliveryCost,
      savedAt: new Date().toISOString(),
    });
    this.hasDraft.set(true);
  }

  // A restored row only knows itemId until the catalog arrives.
  private syncItemSearchLabels(): void {
    this.itemsFormArray.controls.forEach((row) => {
      const itemId = row.controls.itemId.value;
      if (itemId !== null) {
        row.controls.search.setValue(this.itemSearchLabel(itemId), {
          emitEvent: false,
        });
      }
    });
  }

  private requestQuote(): Observable<CustomerQuote | null> {
    const customerId = this.form.controls.customerId.value;
    const subtotal = this.total();
    if (customerId == null || subtotal <= 0) {
      this.quoteError.set(null);
      return of(null);
    }

    this.isQuoting.set(true);
    this.quoteError.set(null);
    return this.crm
      .getQuote(customerId, {
        subtotal,
        redeemPoints: this.redeemPointsValue(),
      })
      .pipe(
        catchError((err: unknown) => {
          this.quoteError.set(readErrorMessage(err, 'Не вдалося розрахувати знижку.'));
          return of(null);
        }),
        finalize(() => this.isQuoting.set(false)),
      );
  }

  // The API accepts whole points; a decimal typed into the number input is
  // truncated instead of producing a 400 on binding.
  private redeemPointsValue(): number {
    const value = Number(this.form.controls.redeemPoints.value);
    return Number.isFinite(value) ? Math.max(0, Math.trunc(value)) : 0;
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
