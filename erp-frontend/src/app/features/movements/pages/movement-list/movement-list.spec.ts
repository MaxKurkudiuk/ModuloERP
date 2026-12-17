import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import { Observable, of, throwError } from 'rxjs';

import { Warehouse } from '../../../inventory/models/inventory.models';
import { InventoryService } from '../../../inventory/services/inventory';
import {
  MovementFilters,
  MovementType,
  PagedMovements,
  StockMovement,
} from '../../models/movements.models';
import { MovementsService } from '../../services/movements';
import { MovementList } from './movement-list';

const ROW: StockMovement = {
  id: 1,
  type: MovementType.Inbound,
  quantity: 10,
  createdBy: 'test-manager',
  createdAt: '2026-10-16T10:00:00Z',
  itemId: 4,
  itemCode: 'SKU-001',
  itemName: 'Ноутбук',
  sourceWarehouseId: 1,
  sourceWarehouseName: 'Main',
  targetWarehouseId: null,
  targetWarehouseName: null,
  reference: null,
};

const WAREHOUSES: Warehouse[] = [
  { id: 1, name: 'Main', location: 'Kyiv' },
  { id: 2, name: 'East', location: 'Kharkiv' },
];

// Patches URL.createObjectURL/revokeObjectURL and HTMLAnchorElement.click so
// the download can be asserted without touching the real browser APIs.
function mockDownloads(): {
  clicked: { href: string; download: string }[];
  restore: () => void;
} {
  const clicked: { href: string; download: string }[] = [];
  const originalCreate = URL.createObjectURL;
  const originalRevoke = URL.revokeObjectURL;
  const originalClick = HTMLAnchorElement.prototype.click;
  URL.createObjectURL = () => 'blob:mock';
  URL.revokeObjectURL = () => undefined;
  HTMLAnchorElement.prototype.click = function (this: HTMLAnchorElement) {
    clicked.push({ href: this.href, download: this.download });
  };
  return {
    clicked,
    restore: () => {
      URL.createObjectURL = originalCreate;
      URL.revokeObjectURL = originalRevoke;
      HTMLAnchorElement.prototype.click = originalClick;
    },
  };
}

describe('MovementList', () => {
  let component: MovementList;
  let fixture: ComponentFixture<MovementList>;
  let loads = 0;
  let lastQuery: { page: number; pageSize: number; filters: unknown } | null;
  let lastExport: { filters: unknown; format: string } | null;
  let movementsStub: {
    getMovements: (
      page: number,
      pageSize: number,
      filters: unknown,
    ) => Observable<PagedMovements>;
    exportMovements: (filters: unknown, format: string) => Observable<Blob>;
  };

  function paged(total: number): PagedMovements {
    return { items: [{ ...ROW }], totalCount: total, page: 1, pageSize: 20 };
  }

  let presetParams: Record<string, string> = {};

  async function setup(): Promise<void> {
    loads = 0;
    lastQuery = null;
    lastExport = null;
    movementsStub = {
      getMovements: (page: number, pageSize: number, filters: unknown) => {
        loads++;
        lastQuery = { page, pageSize, filters };
        return of(paged(25));
      },
      exportMovements: (filters: unknown, format: string) => {
        lastExport = { filters, format };
        return of(new Blob(['a,b']));
      },
    };
    await TestBed.configureTestingModule({
      imports: [MovementList],
      providers: [
        { provide: MovementsService, useValue: movementsStub },
        { provide: InventoryService, useValue: { getWarehouses: () => of(WAREHOUSES) } },
        {
          provide: ActivatedRoute,
          useFactory: () => ({
            snapshot: { queryParamMap: convertToParamMap(presetParams) },
          }),
        },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(MovementList);
    component = fixture.componentInstance;
    await fixture.whenStable();
  }

  beforeEach(async () => {
    presetParams = {};
    await setup();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('loads the first page and warehouses on init', () => {
    expect(component.rows()).toHaveLength(1);
    expect(component.totalCount()).toBe(25);
    expect(component.warehouses()).toHaveLength(2);
    expect(loads).toBe(1);
  });

  it('resets to page 1 when a filter changes', () => {
    component.nextPage();
    expect(component.page()).toBe(2);

    component.onTypeChange({ target: { value: '2' } } as unknown as Event);

    expect(component.page()).toBe(1);
    expect(component.movementType()).toBe(MovementType.Transfer);
    expect(loads).toBe(3);
  });

  it('resets all filters', () => {
    component.onWarehouseChange({ target: { value: '1' } } as unknown as Event);
    component.onToDateChange({ target: { value: '2026-10-16' } } as unknown as Event);

    component.resetFilters();

    expect(component.warehouseId()).toBeNull();
    expect(component.movementType()).toBeNull();
    expect(component.fromDate()).toBe('');
    expect(component.toDate()).toBe('');
    expect(component.page()).toBe(1);
  });

  it('derives hasActiveFilters from the filter signals', () => {
    expect(component.hasActiveFilters()).toBe(false);

    component.onWarehouseChange({ target: { value: '1' } } as unknown as Event);
    expect(component.hasActiveFilters()).toBe(true);

    component.resetFilters();
    expect(component.hasActiveFilters()).toBe(false);
  });

  it('paginates within bounds', () => {
    component.nextPage();
    expect(component.page()).toBe(2);
    component.prevPage();
    expect(component.page()).toBe(1);
    component.prevPage();
    expect(component.page()).toBe(1);
  });

  it('maps types to Ukrainian labels and badge colors', () => {
    expect(component.typeLabel(MovementType.Inbound)).toBe('Оприбуткування');
    expect(component.typeBadgeClass(MovementType.Inbound)).toBe('erp-badge--success');
    expect(component.typeBadgeClass(MovementType.Outbound)).toBe('erp-badge--danger');
    expect(component.typeBadgeClass(MovementType.Transfer)).toBe('erp-badge--info');
  });

  it('signs quantities by type', () => {
    expect(component.quantityText({ ...ROW, type: MovementType.Inbound })).toBe('+10 шт.');
    expect(component.quantityText({ ...ROW, type: MovementType.Outbound })).toBe('−10 шт.');
    expect(component.quantityText({ ...ROW, type: MovementType.Transfer })).toBe('➔ 10 шт.');
  });

  it('presets the warehouse filter from ?warehouseId=', async () => {
    TestBed.resetTestingModule();
    presetParams = { warehouseId: '2' };
    await setup();

    expect(component.warehouseId()).toBe(2);
    expect((lastQuery?.filters as MovementFilters).warehouseId).toBe(2);
  });

  it('ignores a non-numeric ?warehouseId=', async () => {
    TestBed.resetTestingModule();
    presetParams = { warehouseId: 'abc' };
    await setup();

    expect(component.warehouseId()).toBeNull();
  });

  it('renders the preset warehouse as the selected dropdown option', async () => {
    TestBed.resetTestingModule();
    presetParams = { warehouseId: '2' };
    await setup();
    fixture.detectChanges();

    const select = fixture.nativeElement.querySelector(
      '#movement-warehouse',
    ) as HTMLSelectElement;

    expect(select.value).toBe('2');
    expect(select.selectedOptions[0].textContent).toContain('East');
  });

  it('shows a load error when the journal is unreachable', () => {
    movementsStub.getMovements = () => throwError(() => new Error('offline'));

    component.load();

    expect(component.loadError()).toBe('Не вдалося завантажити історію операцій.');
  });

  it('exports the journal with the current filters and format', async () => {
    component.onWarehouseChange({ target: { value: '2' } } as unknown as Event);
    const downloads = mockDownloads();
    try {
      component.onExport('csv');
      expect(lastExport?.format).toBe('csv');
      expect((lastExport?.filters as MovementFilters).warehouseId).toBe(2);

      component.onExport('xlsx');
      expect(lastExport?.format).toBe('xlsx');
      expect(downloads.clicked).toEqual([
        { href: 'blob:mock', download: 'stock-movements.csv' },
        { href: 'blob:mock', download: 'stock-movements.xlsx' },
      ]);
      expect(component.exporting()).toBeNull();
      expect(component.exportError()).toBeNull();
    } finally {
      // Let the deferred revoke timer fire before restoring the URL mocks.
      await new Promise((resolve) => setTimeout(resolve, 0));
      downloads.restore();
    }
  });

  it('surfaces a Ukrainian error when the export fails', () => {
    movementsStub.exportMovements = () => throwError(() => new Error('offline'));

    component.onExport('xlsx');

    expect(component.exportError()).toBe('Не вдалося виконати експорт.');
    expect(component.exporting()).toBeNull();
  });
});
