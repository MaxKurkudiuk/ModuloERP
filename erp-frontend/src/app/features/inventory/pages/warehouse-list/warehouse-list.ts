import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router } from '@angular/router';
import { ToastService } from '../../../../core/services/toast.service';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { UiInput } from '../../../../shared/components/ui-input/ui-input';
import { UiModal } from '../../../../shared/components/ui-modal/ui-modal';
import { CreateWarehouseRequest, StockRow, Warehouse } from '../../models/inventory.models';
import { InventoryService } from '../../services/inventory';
import { SortDirection, sortRows } from '../../../../shared/utils/sort';

// Accordion preview cap (Stage 13.3): 5 rows keeps the expansion compact —
// an ERP warehouse can hold hundreds of SKUs; the full list lives on the page.

const ACCORDION_PREVIEW_LIMIT = 5;

@Component({
  selector: 'app-warehouse-list',
  imports: [ReactiveFormsModule, UiButton, UiInput, UiModal],
  templateUrl: './warehouse-list.html',
  styleUrl: './warehouse-list.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class WarehouseList implements OnInit {
  private readonly inventory = inject(InventoryService);
  private readonly router = inject(Router);
  private readonly toasts = inject(ToastService);

  // Custom table (Stage 13.2): UiTable cannot host per-row actions or the
  // stocks chevron, so rows render here — same pattern as order-list.
  readonly warehouses = signal<Warehouse[]>([]);
  readonly search = signal('');

  // Column sorting: null = backend order, click toggles asc → desc.
  readonly sortKey = signal<'name' | 'location' | null>(null);
  readonly sortDir = signal<SortDirection>('asc');

  readonly filteredWarehouses = computed(() => {
    const q = this.search().trim().toLowerCase();
    const filtered =
      q === ''
        ? this.warehouses()
        : this.warehouses().filter(
            (w) => w.name.toLowerCase().includes(q) || w.location.toLowerCase().includes(q),
          );
    const key = this.sortKey();
    if (key === null) {
      return filtered;
    }
    return sortRows(filtered, (w) => w[key], this.sortDir());
  });

  toggleSort(key: 'name' | 'location'): void {
    if (this.sortKey() === key) {
      this.sortDir.update((d) => (d === 'asc' ? 'desc' : 'asc'));
    } else {
      this.sortKey.set(key);
      this.sortDir.set('asc');
    }
  }

  sortArrow(key: 'name' | 'location'): string {
    if (this.sortKey() !== key) {
      return '';
    }
    return this.sortDir() === 'asc' ? '▲' : '▼';
  }

  readonly isLoading = signal(true);
  readonly isSaving = signal(false);
  readonly isDeleting = signal(false);
  readonly showModal = signal(false);
  readonly showDeleteModal = signal(false);
  readonly editingId = signal<number | null>(null);
  readonly deleteTarget = signal<Warehouse | null>(null);
  readonly loadError = signal<string | null>(null);
  readonly saveError = signal<string | null>(null);

  // Accordion stocks (Stage 13.3): one expanded row at a time, lazy load
  // with per-warehouse cache — reopening never refetches.
  readonly expandedId = signal<number | null>(null);
  readonly stocksCache = signal<Record<number, StockRow[]>>({});
  readonly stocksLoadingId = signal<number | null>(null);
  readonly stocksLoadError = signal<Record<number, string>>({});

  // Mirrors the backend validators: Name required, 3–100 chars. Location unconstrained.
  readonly form = new FormGroup({
    name: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, Validators.minLength(3), Validators.maxLength(100)],
    }),
    location: new FormControl('', { nonNullable: true }),
  });

  ngOnInit(): void {
    this.loadWarehouses();
  }

  loadWarehouses(): void {
    this.isLoading.set(true);
    this.loadError.set(null);
    this.inventory.getWarehouses().subscribe({
      next: (warehouses) => {
        this.warehouses.set(warehouses);
        this.isLoading.set(false);
      },
      error: () => {
        this.loadError.set('Не вдалося завантажити список складів');
        this.isLoading.set(false);
      },
    });
  }

  onSearch(event: Event): void {
    this.search.set((event.target as HTMLInputElement | null)?.value ?? '');
  }

  openCreate(): void {    this.editingId.set(null);
    this.form.reset();
    this.saveError.set(null);
    this.showModal.set(true);
  }

  openEdit(warehouse: Warehouse): void {
    this.editingId.set(warehouse.id);
    this.form.controls.name.setValue(warehouse.name);
    this.form.controls.location.setValue(warehouse.location);
    this.saveError.set(null);
    this.showModal.set(true);
  }

  save(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    const request: CreateWarehouseRequest = {
      name: this.form.controls.name.value.trim(),
      location: this.form.controls.location.value.trim(),
    };
    const id = this.editingId();
    this.isSaving.set(true);
    this.saveError.set(null);
    const call =
      id === null
        ? this.inventory.createWarehouse(request)
        : this.inventory.updateWarehouse(id, request);
    call.subscribe({
      next: () => {
        this.isSaving.set(false);
        this.showModal.set(false);
        this.loadWarehouses();
      },
      error: (err: unknown) => {
        this.isSaving.set(false);
        this.saveError.set(readErrorMessage(err, 'Не вдалося зберегти склад'));
      },
    });
  }

  askDelete(warehouse: Warehouse): void {
    this.deleteTarget.set(warehouse);
    this.showDeleteModal.set(true);
  }

  confirmDelete(): void {
    const target = this.deleteTarget();
    if (target === null || this.isDeleting()) {
      return;
    }
    this.isDeleting.set(true);
    this.inventory.deleteWarehouse(target.id).subscribe({
      next: () => {
        this.isDeleting.set(false);
        this.showDeleteModal.set(false);
        this.loadWarehouses();
      },
      error: (err: unknown) => {
        this.isDeleting.set(false);
        this.showDeleteModal.set(false);
        // Expected failure (e.g. stock on the warehouse): toast notification.
        this.toasts.show(readErrorMessage(err, 'Не вдалося видалити склад'));
      },
    });
  }

  openStocks(warehouse: Warehouse): void {
    this.router.navigate(['/inventory', warehouse.id, 'stocks']);
  }

  isExpanded(id: number): boolean {
    return this.expandedId() === id;
  }

  toggleStocks(warehouse: Warehouse): void {
    if (this.isExpanded(warehouse.id)) {
      this.expandedId.set(null);
      return;
    }
    this.expandedId.set(warehouse.id);
    if (
      warehouse.id in this.stocksCache() ||
      this.stocksLoadingId() === warehouse.id
    ) {
      return;
    }
    this.stocksLoadingId.set(warehouse.id);
    this.inventory.getStocks(warehouse.id).subscribe({
      next: (stocks) => {
        this.stocksCache.update((cache) => ({ ...cache, [warehouse.id]: stocks }));
        this.stocksLoadingId.set(null);
      },
      error: () => {
        this.stocksLoadingId.set(null);
        this.stocksLoadError.update((errors) => ({
          ...errors,
          [warehouse.id]: 'Не вдалося завантажити залишки.',
        }));
      },
    });
  }

  stocksFor(id: number): StockRow[] {
    return this.stocksCache()[id] ?? [];
  }

  previewStocksFor(id: number): StockRow[] {
    return this.stocksFor(id).slice(0, ACCORDION_PREVIEW_LIMIT);
  }

  isLoadingStocks(id: number): boolean {
    return this.stocksLoadingId() === id;
  }

  stocksErrorFor(id: number): string | null {
    return this.stocksLoadError()[id] ?? null;
  }
}

// Prefers the backend message: validation problem details, then problem title.
function readErrorMessage(err: unknown, fallback: string): string {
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
  return fallback;
}
