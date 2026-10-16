import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { UiInput } from '../../../../shared/components/ui-input/ui-input';
import { UiModal } from '../../../../shared/components/ui-modal/ui-modal';
import { formatMoney } from '../../../../shared/utils/format';
import { SortDirection, sortRows } from '../../../../shared/utils/sort';
import { CatalogItem, CreateItemRequest } from '../../models/catalog.models';
import { CatalogService } from '../../services/catalog';

@Component({
  selector: 'app-item-list',
  imports: [ReactiveFormsModule, UiButton, UiInput, UiModal],
  templateUrl: './item-list.html',
  styleUrl: './item-list.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ItemList implements OnInit {
  private readonly catalog = inject(CatalogService);

  readonly items = signal<CatalogItem[]>([]);

  // Column sorting: null = backend order (by name), click toggles asc → desc.
  readonly sortKey = signal<'code' | 'name' | 'basePrice' | null>(null);
  readonly sortDir = signal<SortDirection>('asc');

  readonly sortedItems = computed(() => {
    const key = this.sortKey();
    if (key === null) {
      return this.items();
    }
    return sortRows(
      this.items(),
      (i) => (key === 'basePrice' ? Number(i.basePrice) : i[key]),
      this.sortDir(),
    );
  });

  toggleSort(key: 'code' | 'name' | 'basePrice'): void {
    if (this.sortKey() === key) {
      this.sortDir.update((d) => (d === 'asc' ? 'desc' : 'asc'));
    } else {
      this.sortKey.set(key);
      this.sortDir.set('asc');
    }
  }

  sortArrow(key: 'code' | 'name' | 'basePrice'): string {
    if (this.sortKey() !== key) {
      return '';
    }
    return this.sortDir() === 'asc' ? '▲' : '▼';
  }

  readonly isLoading = signal(true);
  readonly isSaving = signal(false);
  readonly showModal = signal(false);
  readonly loadError = signal<string | null>(null);
  readonly saveError = signal<string | null>(null);

  // Mirrors CreateItemValidator: Code required ≤64, Name required 3–255, Price ≥ 0.
  readonly form = new FormGroup({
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

  ngOnInit(): void {
    this.loadItems();
  }

  loadItems(): void {
    this.isLoading.set(true);
    this.loadError.set(null);
    this.catalog.getItems().subscribe({
      next: (items) => {
        this.items.set(items);
        this.isLoading.set(false);
      },
      error: () => {
        this.loadError.set('Не вдалося завантажити каталог товарів.');
        this.isLoading.set(false);
      },
    });
  }

  money(value: number | string): string {
    return formatMoney(value);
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
    const value = this.form.getRawValue();
    const request: CreateItemRequest = {
      code: value.code.trim(),
      name: value.name.trim(),
      basePrice: value.basePrice as number,
    };
    this.isSaving.set(true);
    this.saveError.set(null);
    this.catalog.createItem(request).subscribe({
      next: () => {
        this.isSaving.set(false);
        this.showModal.set(false);
        this.loadItems();
      },
      error: (err: unknown) => {
        this.isSaving.set(false);
        this.saveError.set(readErrorMessage(err));
      },
    });
  }
}

// Prefers the backend message (duplicate-SKU detail, validation messages).
function readErrorMessage(err: unknown): string {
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
