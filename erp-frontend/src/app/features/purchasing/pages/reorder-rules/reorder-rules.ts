import {
  ChangeDetectionStrategy,
  Component,
  OnInit,
  computed,
  inject,
  signal,
} from '@angular/core';
import {
  AbstractControl,
  FormControl,
  FormGroup,
  ReactiveFormsModule,
  ValidationErrors,
  Validators,
} from '@angular/forms';
import { RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { ToastService } from '../../../../core/services/toast.service';
import { isHttpError, readErrorMessage } from '../../../../core/utils/http-error';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { UiInput } from '../../../../shared/components/ui-input/ui-input';
import { UiModal } from '../../../../shared/components/ui-modal/ui-modal';
import { formatCurrency, formatQuantity } from '../../../../shared/utils/format';
import { CatalogItem } from '../../../catalog/models/catalog.models';
import { CatalogService } from '../../../catalog/services/catalog';
import { Warehouse } from '../../../inventory/models/inventory.models';
import { InventoryService } from '../../../inventory/services/inventory';
import {
  ReorderGenerationResult,
  ReorderRule,
  ReorderSuggestion,
  SaveReorderRuleRequest,
  Supplier,
} from '../../models/purchasing.models';
import { PurchasingService } from '../../services/purchasing';

type ActiveFilter = 'all' | 'active' | 'inactive';

// Mirrors SaveReorderRuleValidator: TargetQuantity must exceed MinQuantity.
// Attached to the group (not the target control) so the message does not fall
// through to UiInput's generic "Некоректне значення" fallback.
function targetAboveMin(group: AbstractControl): ValidationErrors | null {
  const min = group.get('minQuantity')?.value;
  const target = group.get('targetQuantity')?.value;
  if (min == null || min === '' || target == null || target === '') {
    return null;
  }
  return Number(target) > Number(min) ? null : { targetTooSmall: true };
}

@Component({
  selector: 'app-reorder-rules',
  imports: [ReactiveFormsModule, RouterLink, UiButton, UiInput, UiModal],
  templateUrl: './reorder-rules.html',
  styleUrl: './reorder-rules.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReorderRules implements OnInit {
  private readonly purchasing = inject(PurchasingService);
  private readonly inventory = inject(InventoryService);
  private readonly catalogService = inject(CatalogService);
  private readonly toasts = inject(ToastService);

  // Rules are unpaged (the endpoint returns a plain array), so the text search
  // narrows the already-loaded list instead of hitting the API.
  readonly rules = signal<ReorderRule[]>([]);
  readonly isLoading = signal(true);
  readonly loadError = signal<string | null>(null);

  readonly search = signal('');
  readonly activeFilter = signal<ActiveFilter>('all');
  readonly warehouseFilter = signal<number | null>(null);
  readonly supplierFilter = signal<number | null>(null);

  // True when at least one filter deviates from its empty preset; drives the
  // reset button's muted (disabled) vs armed (enabled) styling in the template.
  // The text search narrows the already-loaded list client-side, so it counts
  // here too even though it never hits the API.
  readonly hasActiveFilters = computed(
    () =>
      this.search().trim() !== '' ||
      this.activeFilter() !== 'all' ||
      this.warehouseFilter() !== null ||
      this.supplierFilter() !== null,
  );

  readonly warehouses = signal<Warehouse[]>([]);
  readonly suppliers = signal<Supplier[]>([]);
  readonly catalog = signal<CatalogItem[]>([]);
  readonly itemSearch = signal('');

  readonly visibleRules = computed(() => {
    const needle = this.search().trim().toLowerCase();
    const rows = this.rules();
    if (needle === '') {
      return rows;
    }
    return rows.filter(
      (rule) =>
        rule.itemCode.toLowerCase().includes(needle) ||
        rule.itemName.toLowerCase().includes(needle) ||
        rule.supplierName.toLowerCase().includes(needle) ||
        rule.warehouseName.toLowerCase().includes(needle),
    );
  });

  readonly suggestions = signal<ReorderSuggestion[]>([]);
  readonly isLoadingSuggestions = signal(true);
  readonly suggestionsError = signal<string | null>(null);
  readonly generatableCount = computed(
    () => this.suggestions().filter((suggestion) => suggestion.canGenerate).length,
  );

  readonly showModal = signal(false);
  readonly editingId = signal<number | null>(null);
  readonly isSaving = signal(false);
  readonly saveError = signal<string | null>(null);

  readonly deactivateTarget = signal<ReorderRule | null>(null);
  readonly showDeactivateModal = signal(false);
  readonly isDeactivating = signal(false);
  readonly activatingId = signal<number | null>(null);

  readonly showGenerateModal = signal(false);
  readonly isGenerating = signal(false);
  readonly generateError = signal<string | null>(null);
  readonly generationResult = signal<ReorderGenerationResult | null>(null);

  readonly form = new FormGroup(
    {
      warehouseId: new FormControl<number | null>(null, {
        validators: [Validators.required],
      }),
      itemId: new FormControl<number | null>(null, {
        validators: [Validators.required],
      }),
      supplierId: new FormControl<number | null>(null, {
        validators: [Validators.required],
      }),
      minQuantity: new FormControl<number | null>(0, {
        validators: [Validators.required, Validators.min(0)],
      }),
      targetQuantity: new FormControl<number | null>(1, {
        validators: [Validators.required, Validators.min(0)],
      }),
      isActive: new FormControl(true, { nonNullable: true }),
    },
    { validators: [targetAboveMin] },
  );

  ngOnInit(): void {
    this.loadRules();
    this.loadSuggestions();
    this.loadWarehouses();
    this.loadSuppliers();
    this.loadCatalog();
  }

  loadRules(): void {
    this.isLoading.set(true);
    this.loadError.set(null);
    this.purchasing
      .getReorderRules({
        active:
          this.activeFilter() === 'all' ? null : this.activeFilter() === 'active',
        warehouseId: this.warehouseFilter(),
        supplierId: this.supplierFilter(),
      })
      .pipe(finalize(() => this.isLoading.set(false)))
      .subscribe({
        next: (rules) => this.rules.set(rules),
        error: (err: unknown) => {
          this.loadError.set(
            isHttpError(err, 403)
              ? 'Доступ лише для адміністратора або менеджера.'
              : readErrorMessage(err, 'Не вдалося завантажити правила закупівель.'),
          );
        },
      });
  }

  loadSuggestions(): void {
    this.isLoadingSuggestions.set(true);
    this.suggestionsError.set(null);
    this.purchasing
      .getReorderSuggestions()
      .pipe(finalize(() => this.isLoadingSuggestions.set(false)))
      .subscribe({
        next: (suggestions) => this.suggestions.set(suggestions),
        error: (err: unknown) => {
          this.suggestionsError.set(
            isHttpError(err, 403)
              ? 'Доступ лише для адміністратора або менеджера.'
              : readErrorMessage(err, 'Не вдалося завантажити пропозиції.'),
          );
        },
      });
  }

  private loadWarehouses(): void {
    this.inventory.getWarehouses().subscribe({
      next: (warehouses) => this.warehouses.set(warehouses),
      error: () => this.warehouses.set([]),
    });
  }

  // Inactive suppliers stay in the list: historical rules still point at them
  // and the filter must be able to find those rules.
  private loadSuppliers(): void {
    this.purchasing
      .getSuppliers({ active: null, page: 1, pageSize: 100 })
      .subscribe({
        next: (paged) => this.suppliers.set(paged.items),
        error: () => this.suppliers.set([]),
      });
  }

  private loadCatalog(): void {
    this.catalogService.getItems().subscribe({
      next: (items) => this.catalog.set(items),
      error: () => this.catalog.set([]),
    });
  }

  applyFilters(): void {
    this.loadRules();
  }

  resetFilters(): void {
    this.search.set('');
    this.activeFilter.set('all');
    this.warehouseFilter.set(null);
    this.supplierFilter.set(null);
    this.applyFilters();
  }

  onSearchInput(event: Event): void {
    this.search.set((event.target as HTMLInputElement | null)?.value ?? '');
  }

  onActiveChange(event: Event): void {
    this.activeFilter.set(
      ((event.target as HTMLSelectElement | null)?.value ?? 'all') as ActiveFilter,
    );
    this.loadRules();
  }

  onWarehouseChange(event: Event): void {
    const raw = (event.target as HTMLSelectElement | null)?.value ?? '';
    this.warehouseFilter.set(raw === '' ? null : Number(raw));
    this.loadRules();
  }

  onSupplierChange(event: Event): void {
    const raw = (event.target as HTMLSelectElement | null)?.value ?? '';
    this.supplierFilter.set(raw === '' ? null : Number(raw));
    this.loadRules();
  }

  onItemSearchInput(event: Event): void {
    this.itemSearch.set((event.target as HTMLInputElement | null)?.value ?? '');
  }

  openCreate(): void {
    this.editingId.set(null);
    this.itemSearch.set('');
    this.form.reset({
      warehouseId: null,
      itemId: null,
      supplierId: null,
      minQuantity: 0,
      targetQuantity: 1,
      isActive: true,
    });
    this.saveError.set(null);
    this.showModal.set(true);
  }

  // The list row already carries every editable field (no GET-by-id exists).
  openEdit(rule: ReorderRule): void {
    this.editingId.set(rule.id);
    this.itemSearch.set('');
    this.form.reset({
      warehouseId: rule.warehouseId,
      itemId: rule.itemId,
      supplierId: rule.supplierId,
      minQuantity: rule.minQuantity,
      targetQuantity: rule.targetQuantity,
      isActive: rule.isActive,
    });
    this.saveError.set(null);
    this.showModal.set(true);
  }

  save(): void {
    if (this.isSaving()) {
      return;
    }
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    const value = this.form.getRawValue();
    const request: SaveReorderRuleRequest = {
      warehouseId: value.warehouseId as number,
      itemId: value.itemId as number,
      supplierId: value.supplierId as number,
      minQuantity: Number(value.minQuantity ?? 0),
      targetQuantity: Number(value.targetQuantity ?? 0),
      isActive: value.isActive,
    };

    const id = this.editingId();
    this.isSaving.set(true);
    this.saveError.set(null);
    const request$ =
      id === null
        ? this.purchasing.createReorderRule(request)
        : this.purchasing.updateReorderRule(id, request);

    request$.pipe(finalize(() => this.isSaving.set(false))).subscribe({
      next: () => {
        this.showModal.set(false);
        this.toasts.show(
          id === null ? 'Правило закупівлі створено.' : 'Правило закупівлі оновлено.',
        );
        this.loadRules();
        this.loadSuggestions();
      },
      // The backend answers 400 for a duplicate (warehouse, item) pair or a
      // deactivated supplier; its message is already user-readable.
      error: (err: unknown) => {
        this.saveError.set(readErrorMessage(err, 'Не вдалося зберегти правило.'));
      },
    });
  }

  askDeactivate(rule: ReorderRule): void {
    this.deactivateTarget.set(rule);
    this.showDeactivateModal.set(true);
  }

  confirmDeactivate(): void {
    const target = this.deactivateTarget();
    if (target === null || this.isDeactivating()) {
      return;
    }
    this.isDeactivating.set(true);
    this.purchasing
      .deactivateReorderRule(target.id)
      .pipe(finalize(() => this.isDeactivating.set(false)))
      .subscribe({
        next: () => {
          this.showDeactivateModal.set(false);
          this.toasts.show('Правило деактивовано.');
          this.loadRules();
          this.loadSuggestions();
        },
        error: (err: unknown) => {
          this.showDeactivateModal.set(false);
          this.toasts.show(readErrorMessage(err, 'Не вдалося деактивувати правило.'));
        },
      });
  }

  // Soft-deleted rules are reactivated through PUT with the row's own values.
  activate(rule: ReorderRule): void {
    if (this.activatingId() !== null) {
      return;
    }
    this.activatingId.set(rule.id);
    this.purchasing
      .updateReorderRule(rule.id, {
        warehouseId: rule.warehouseId,
        itemId: rule.itemId,
        supplierId: rule.supplierId,
        minQuantity: rule.minQuantity,
        targetQuantity: rule.targetQuantity,
        isActive: true,
      })
      .pipe(finalize(() => this.activatingId.set(null)))
      .subscribe({
        next: () => {
          this.toasts.show('Правило активовано.');
          this.loadRules();
          this.loadSuggestions();
        },
        // Reactivating can fail if the supplier was deactivated in the meantime.
        error: (err: unknown) => {
          this.toasts.show(readErrorMessage(err, 'Не вдалося активувати правило.'));
        },
      });
  }

  askGenerate(): void {
    if (this.generatableCount() === 0) {
      return;
    }
    this.generateError.set(null);
    this.showGenerateModal.set(true);
  }

  confirmGenerate(): void {
    if (this.isGenerating()) {
      return;
    }
    this.isGenerating.set(true);
    this.generateError.set(null);
    this.purchasing
      .generateReorderDrafts()
      .pipe(finalize(() => this.isGenerating.set(false)))
      .subscribe({
        next: (result) => {
          this.showGenerateModal.set(false);
          this.generationResult.set(result);
          const created = result.createdOrders.length;
          this.toasts.show(
            created === 0
              ? 'Немає правил, що потребують замовлення.'
              : `Створено чернеток: ${created}.`,
          );
          // Every generated pair now has an open order, so the suggestions
          // flip to "Вже є відкрите замовлення" — refresh to show that.
          this.loadSuggestions();
        },
        error: (err: unknown) => {
          this.generateError.set(
            readErrorMessage(err, 'Не вдалося згенерувати чернетки.'),
          );
        },
      });
  }

  dismissResult(): void {
    this.generationResult.set(null);
  }

  // Catalog options for the rule form. The currently selected item survives a
  // search that would otherwise hide it, so the select never renders blank.
  formItems(): CatalogItem[] {
    const needle = this.itemSearch().trim().toLowerCase();
    const all = this.catalog();
    const matched =
      needle === ''
        ? all
        : all.filter(
            (item) =>
              item.code.toLowerCase().includes(needle) ||
              item.name.toLowerCase().includes(needle),
          );
    const current = all.find((item) => item.id === this.form.controls.itemId.value);
    if (current && !matched.some((item) => item.id === current.id)) {
      return [current, ...matched];
    }
    return matched;
  }

  warehouseError(): string {
    const control = this.form.controls.warehouseId;
    return control.touched && control.invalid ? 'Оберіть склад.' : '';
  }

  itemError(): string {
    const control = this.form.controls.itemId;
    return control.touched && control.invalid ? 'Оберіть товар.' : '';
  }

  supplierError(): string {
    const control = this.form.controls.supplierId;
    return control.touched && control.invalid ? 'Оберіть постачальника.' : '';
  }

  // Shown as soon as the cross-field rule breaks: the Save button is disabled
  // by the same error, so a touch-only message could never be reached.
  targetError(): string {
    return this.form.hasError('targetTooSmall')
      ? 'Цільовий залишок має бути більшим за мінімум.'
      : '';
  }

  supplierLabel(supplier: Supplier): string {
    return `${supplier.name}${supplier.isActive ? '' : ' (неактивний)'}`;
  }

  suggestionQuantity(suggestion: ReorderSuggestion): string {
    return suggestion.canGenerate
      ? formatQuantity(suggestion.suggestedQuantity)
      : '—';
  }

  suggestionPrice(suggestion: ReorderSuggestion): string {
    return suggestion.unitCost == null
      ? '—'
      : formatCurrency(suggestion.unitCost, suggestion.currency ?? 'UAH');
  }

  money(value: number | string, currency: string): string {
    return formatCurrency(value, currency);
  }

  quantity(value: number): string {
    return formatQuantity(value);
  }

  dateTime(value: string): string {
    const date = new Date(value);
    return isNaN(date.getTime())
      ? value
      : date.toLocaleString('uk-UA', { dateStyle: 'short', timeStyle: 'short' });
  }
}
