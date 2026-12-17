import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { Warehouse } from '../../../inventory/models/inventory.models';
import { InventoryService } from '../../../inventory/services/inventory';
import { ExportFormat, MovementType, StockMovement } from '../../models/movements.models';
import { MovementsService } from '../../services/movements';
import { saveBlob } from '../../../../shared/utils/download';

const TYPE_LABELS: Record<MovementType, string> = {
  [MovementType.Inbound]: 'Оприбуткування',
  [MovementType.Outbound]: 'Списання',
  [MovementType.Transfer]: 'Переміщення',
};

const TYPE_BADGE_CLASSES: Record<MovementType, string> = {
  [MovementType.Inbound]: 'erp-badge--success',
  [MovementType.Outbound]: 'erp-badge--danger',
  [MovementType.Transfer]: 'erp-badge--info',
};

@Component({
  selector: 'app-movement-list',
  imports: [UiButton],
  templateUrl: './movement-list.html',
  styleUrl: './movement-list.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class MovementList implements OnInit {
  private readonly movements = inject(MovementsService);
  private readonly inventory = inject(InventoryService);
  private readonly route = inject(ActivatedRoute);

  readonly rows = signal<StockMovement[]>([]);
  readonly totalCount = signal(0);
  readonly page = signal(1);
  readonly pageSize = 20;
  readonly totalPages = computed(() =>
    Math.max(1, Math.ceil(this.totalCount() / this.pageSize)),
  );

  readonly warehouses = signal<Warehouse[]>([]);
  readonly warehouseId = signal<number | null>(null);
  readonly movementType = signal<MovementType | null>(null);
  readonly fromDate = signal('');
  readonly toDate = signal('');

  // True when at least one filter deviates from its empty preset; drives the
  // reset button's muted (disabled) vs armed (enabled) styling in the template.
  readonly hasActiveFilters = computed(
    () =>
      this.warehouseId() !== null ||
      this.movementType() !== null ||
      this.fromDate() !== '' ||
      this.toDate() !== '',
  );

  readonly isLoading = signal(true);
  readonly loadError = signal<string | null>(null);
  readonly exporting = signal<ExportFormat | null>(null);
  readonly exportError = signal<string | null>(null);

  ngOnInit(): void {
    const preset = Number(this.route.snapshot.queryParamMap.get('warehouseId'));
    if (Number.isInteger(preset) && preset > 0) {
      this.warehouseId.set(preset);
    }
    this.loadWarehouses();
    this.load();
  }

  load(): void {
    this.isLoading.set(true);
    this.loadError.set(null);
    this.movements
      .getMovements(this.page(), this.pageSize, {
        warehouseId: this.warehouseId(),
        type: this.movementType(),
        fromDate: this.fromDate(),
        toDate: this.toDate(),
      })
      .subscribe({
        next: (paged) => {
          this.rows.set(paged.items);
          this.totalCount.set(paged.totalCount);
          this.isLoading.set(false);
        },
        error: () => {
          this.loadError.set('Не вдалося завантажити історію операцій.');
          this.isLoading.set(false);
        },
      });
  }

  loadWarehouses(): void {
    this.inventory.getWarehouses().subscribe({
      next: (warehouses) => this.warehouses.set(warehouses),
      error: () => this.loadError.set('Не вдалося завантажити список складів.'),
    });
  }

  onWarehouseChange(event: Event): void {
    const value = (event.target as HTMLSelectElement | null)?.value ?? '';
    this.warehouseId.set(value === '' ? null : Number(value));
    this.applyFilters();
  }

  onTypeChange(event: Event): void {
    const value = (event.target as HTMLSelectElement | null)?.value ?? '';
    this.movementType.set(value === '' ? null : (Number(value) as MovementType));
    this.applyFilters();
  }

  onFromDateChange(event: Event): void {
    this.fromDate.set((event.target as HTMLInputElement | null)?.value ?? '');
    this.applyFilters();
  }

  onToDateChange(event: Event): void {
    this.toDate.set((event.target as HTMLInputElement | null)?.value ?? '');
    this.applyFilters();
  }

  applyFilters(): void {
    this.page.set(1);
    this.load();
  }

  resetFilters(): void {
    this.warehouseId.set(null);
    this.movementType.set(null);
    this.fromDate.set('');
    this.toDate.set('');
    this.page.set(1);
    this.load();
  }

  onExport(format: ExportFormat): void {
    if (this.exporting()) return;
    this.exporting.set(format);
    this.exportError.set(null);
    this.movements
      .exportMovements(
        {
          warehouseId: this.warehouseId(),
          type: this.movementType(),
          fromDate: this.fromDate(),
          toDate: this.toDate(),
        },
        format,
      )
      .subscribe({
        next: (blob) => {
          saveBlob(blob, `stock-movements.${format}`);
          this.exporting.set(null);
        },
        error: () => {
          this.exporting.set(null);
          this.exportError.set('Не вдалося виконати експорт.');
        },
      });
  }

  nextPage(): void {
    if (this.page() < this.totalPages()) {
      this.page.update((p) => p + 1);
      this.load();
    }
  }

  prevPage(): void {
    if (this.page() > 1) {
      this.page.update((p) => p - 1);
      this.load();
    }
  }

  typeLabel(type: MovementType): string {
    return TYPE_LABELS[type] ?? String(type);
  }

  typeBadgeClass(type: MovementType): string {
    return TYPE_BADGE_CLASSES[type] ?? 'erp-badge--neutral';
  }

  // Inbound renders "+10 шт." green, Outbound "−10 шт." red,
  // Transfer "➔ 10 шт." blue (direction marker, quantity stays neutral).
  quantityText(row: StockMovement): string {
    if (row.type === MovementType.Inbound) {
      return `+${row.quantity} шт.`;
    }
    if (row.type === MovementType.Outbound) {
      return `−${row.quantity} шт.`;
    }
    return `➔ ${row.quantity} шт.`;
  }

  quantityClass(type: MovementType): string {
    if (type === MovementType.Inbound) {
      return 'text-green-700';
    }
    if (type === MovementType.Outbound) {
      return 'text-red-700';
    }
    return 'text-blue-700';
  }

  formatDateTime(value: string): string {
    const date = new Date(value);
    return isNaN(date.getTime()) ? value : date.toLocaleString('uk-UA');
  }
}
