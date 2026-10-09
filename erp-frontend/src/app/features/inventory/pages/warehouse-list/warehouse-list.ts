import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { UiInput } from '../../../../shared/components/ui-input/ui-input';
import { UiModal } from '../../../../shared/components/ui-modal/ui-modal';
import { TableColumn, UiTable } from '../../../../shared/components/ui-table/ui-table';
import { CreateWarehouseRequest, Warehouse } from '../../models/inventory.models';
import { InventoryService } from '../../services/inventory';

@Component({
  selector: 'app-warehouse-list',
  imports: [ReactiveFormsModule, UiButton, UiInput, UiModal, UiTable],
  templateUrl: './warehouse-list.html',
  styleUrl: './warehouse-list.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class WarehouseList implements OnInit {
  private readonly inventory = inject(InventoryService);

  // Name/Location/Actions per Stage 7.4. NOTE: per-row actions are not rendered yet —
  // UiTable projects a single static ng-content block into every row, so it cannot
  // host per-row links (e.g. "Stocks" with the row id). Wiring the id column to
  // /inventory/:id/stocks requires a row-aware table (rowClick output or row template),
  // which is a shared-layer change outside 7.4 scope.
  readonly columns: TableColumn[] = [
    { key: 'name', label: 'Назва' },
    { key: 'location', label: 'Локація' },
  ];

  readonly warehouses = signal<Warehouse[]>([]);
  readonly tableRows = computed<Record<string, unknown>[]>(() =>
    this.warehouses().map((w) => ({ id: w.id, name: w.name, location: w.location })),
  );

  readonly isLoading = signal(true);
  readonly isSaving = signal(false);
  readonly showModal = signal(false);
  readonly loadError = signal<string | null>(null);
  readonly saveError = signal<string | null>(null);

  // Mirrors CreateWarehouseValidator: Name required, 3–100 chars. Location unconstrained.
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

  openModal(): void {
    this.form.reset();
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
    this.isSaving.set(true);
    this.saveError.set(null);
    this.inventory.createWarehouse(request).subscribe({
      next: () => {
        this.isSaving.set(false);
        this.showModal.set(false);
        this.loadWarehouses();
      },
      error: (err: unknown) => {
        this.isSaving.set(false);
        this.saveError.set(readErrorMessage(err));
      },
    });
  }
}

function readErrorMessage(err: unknown): string {
  if (typeof err === 'string' && err) {
    return err;
  }
  if (typeof err === 'object' && err !== null) {
    const error = (err as { error?: unknown }).error;
    if (typeof error === 'string' && error) {
      return error;
    }
    if (typeof error === 'object' && error !== null && 'title' in error) {
      const title = (error as { title?: unknown }).title;
      if (typeof title === 'string' && title) {
        return title;
      }
    }
  }
  return 'Не вдалося зберегти склад';
}
