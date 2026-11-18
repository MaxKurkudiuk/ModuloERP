import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { ToastService } from '../../../../core/services/toast.service';
import { isHttpError, readErrorMessage } from '../../../../core/utils/http-error';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { UiInput } from '../../../../shared/components/ui-input/ui-input';
import { UiModal } from '../../../../shared/components/ui-modal/ui-modal';
import { formatCurrency } from '../../../../shared/utils/format';
import { CatalogItem } from '../../../catalog/models/catalog.models';
import { CatalogService } from '../../../catalog/services/catalog';
import { SupplierDetails as SupplierDetailsModel, SupplierItem } from '../../models/purchasing.models';
import { PurchasingService } from '../../services/purchasing';

// Cap the item picker: the catalog can hold hundreds of SKUs and the search
// input narrows it, so a short list stays readable.
const ITEM_PICKER_LIMIT = 25;

@Component({
  selector: 'app-supplier-details',
  imports: [ReactiveFormsModule, RouterLink, UiButton, UiInput, UiModal],
  templateUrl: './supplier-details.html',
  styleUrl: './supplier-details.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SupplierDetails implements OnInit {
  private readonly purchasing = inject(PurchasingService);
  private readonly catalog = inject(CatalogService);
  private readonly route = inject(ActivatedRoute);
  private readonly toasts = inject(ToastService);

  private readonly supplierId = Number(this.route.snapshot.paramMap.get('id'));

  readonly supplier = signal<SupplierDetailsModel | null>(null);
  readonly isLoading = signal(true);
  readonly loadError = signal<string | null>(null);

  readonly prices = computed(() => this.supplier()?.items ?? []);

  // The row being re-priced (the picker is replaced by a fixed item label).
  readonly editingItem = computed(
    () => this.prices().find((row) => row.itemId === this.selectedItemId()) ?? null,
  );

  // --- Price-row modal -----------------------------------------------------

  readonly showItemModal = signal(false);
  readonly editingItemId = signal<number | null>(null);
  readonly selectedItemId = signal<number | null>(null);
  readonly itemSearch = signal('');
  readonly catalogItems = signal<CatalogItem[]>([]);
  readonly isSavingItem = signal(false);
  readonly itemError = signal<string | null>(null);

  readonly itemForm = new FormGroup({
    unitCost: new FormControl<number | null>(null, {
      validators: [Validators.required, Validators.min(0.01)],
    }),
    minOrderQuantity: new FormControl<number | null>(1, {
      validators: [Validators.required, Validators.min(1)],
    }),
    leadTimeDays: new FormControl<number | null>(null, {
      validators: [Validators.min(0)],
    }),
  });

  // Items that already have a price row are excluded: re-pricing them is the
  // edit action, and the API's PUT is an upsert.
  readonly availableItems = computed(() => {
    const taken = new Set(this.prices().map((row) => row.itemId));
    const needle = this.itemSearch().trim().toLowerCase();
    return this.catalogItems()
      .filter((item) => !taken.has(item.id))
      .filter(
        (item) =>
          needle === '' ||
          item.code.toLowerCase().includes(needle) ||
          item.name.toLowerCase().includes(needle),
      )
      .slice(0, ITEM_PICKER_LIMIT);
  });

  // --- Deactivation confirm ------------------------------------------------

  readonly deleteTarget = signal<SupplierItem | null>(null);
  readonly showDeleteModal = signal(false);
  readonly isDeleting = signal(false);

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.isLoading.set(true);
    this.loadError.set(null);
    this.purchasing.getSupplier(this.supplierId).subscribe({
      next: (details) => {
        this.supplier.set(details);
        this.isLoading.set(false);
      },
      error: (err: unknown) => {
        this.loadError.set(
          isHttpError(err, 404)
            ? 'Постачальника не знайдено.'
            : 'Не вдалося завантажити постачальника.',
        );
        this.isLoading.set(false);
      },
    });
  }

  money(value: number, currency: string): string {
    return formatCurrency(value, currency);
  }

  openAddItem(): void {
    this.editingItemId.set(null);
    this.selectedItemId.set(null);
    this.itemSearch.set('');
    this.itemError.set(null);
    this.itemForm.reset({ unitCost: null, minOrderQuantity: 1, leadTimeDays: null });
    this.showItemModal.set(true);
    if (this.catalogItems().length === 0) {
      this.loadCatalog();
    }
  }

  openEditItem(row: SupplierItem): void {
    this.editingItemId.set(row.itemId);
    this.selectedItemId.set(row.itemId);
    this.itemSearch.set('');
    this.itemError.set(null);
    this.itemForm.reset({
      unitCost: row.unitCost,
      minOrderQuantity: row.minOrderQuantity,
      leadTimeDays: row.leadTimeDays,
    });
    this.showItemModal.set(true);
  }

  onItemSearchInput(event: Event): void {
    this.itemSearch.set((event.target as HTMLInputElement | null)?.value ?? '');
    // A new search invalidates the previous pick.
    this.selectedItemId.set(null);
  }

  onItemSelect(event: Event): void {
    const value = (event.target as HTMLSelectElement | null)?.value ?? '';
    this.selectedItemId.set(value === '' ? null : Number(value));
  }

  saveItem(): void {
    const itemId = this.selectedItemId();
    if (itemId === null) {
      this.itemError.set('Оберіть товар зі списку.');
      return;
    }
    if (this.itemForm.invalid) {
      this.itemForm.markAllAsTouched();
      return;
    }
    const value = this.itemForm.getRawValue();
    this.isSavingItem.set(true);
    this.itemError.set(null);
    this.purchasing
      .upsertSupplierItem(this.supplierId, itemId, {
        unitCost: Number(value.unitCost),
        minOrderQuantity: Number(value.minOrderQuantity),
        leadTimeDays: value.leadTimeDays === null ? null : Number(value.leadTimeDays),
      })
      .subscribe({
        next: () => {
          this.isSavingItem.set(false);
          this.showItemModal.set(false);
          this.toasts.show('Ціну оновлено.');
          this.load();
        },
        error: (err: unknown) => {
          this.isSavingItem.set(false);
          this.itemError.set(readErrorMessage(err, 'Не вдалося зберегти ціну.'));
        },
      });
  }

  askDeleteItem(row: SupplierItem): void {
    this.deleteTarget.set(row);
    this.showDeleteModal.set(true);
  }

  confirmDeleteItem(): void {
    const target = this.deleteTarget();
    if (target === null || this.isDeleting()) {
      return;
    }
    this.isDeleting.set(true);
    this.purchasing.deleteSupplierItem(this.supplierId, target.itemId).subscribe({
      next: () => {
        this.isDeleting.set(false);
        this.showDeleteModal.set(false);
        this.toasts.show('Позицію прайс-листа знято.');
        this.load();
      },
      error: (err: unknown) => {
        this.isDeleting.set(false);
        this.showDeleteModal.set(false);
        this.toasts.show(readErrorMessage(err, 'Не вдалося зняти позицію прайс-листа.'));
      },
    });
  }

  private loadCatalog(): void {
    this.catalog.getItems().subscribe({
      next: (items) => this.catalogItems.set(items),
      error: () => this.itemError.set('Не вдалося завантажити каталог товарів.'),
    });
  }
}
