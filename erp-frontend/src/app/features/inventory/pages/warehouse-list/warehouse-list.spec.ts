import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { Observable, of, throwError } from 'rxjs';

import { ToastService } from '../../../../core/services/toast.service';
import { StockRow, Warehouse } from '../../models/inventory.models';
import { InventoryService } from '../../services/inventory';
import { WarehouseList } from './warehouse-list';

const WAREHOUSE: Warehouse = { id: 3, name: 'Main', location: 'Kyiv' };
const STOCKS: StockRow[] = [
  { id: 11, warehouseName: 'Main', itemId: 4, itemCode: 'SKU-001', itemName: 'Test', quantity: 5 },
];

describe('WarehouseList', () => {
  let component: WarehouseList;
  let fixture: ComponentFixture<WarehouseList>;
  let navigations: unknown[][];
  let loads = 0;
  let inventoryStub: {
    getWarehouses: () => Observable<Warehouse[]>;
    createWarehouse: () => Observable<Warehouse>;
    updateWarehouse: (id: number, w: unknown) => Observable<Warehouse>;
    deleteWarehouse: (id: number) => Observable<void>;
    getStocks: (id: number) => Observable<StockRow[]>;
  };
  let toasts: ToastService;

  beforeEach(async () => {
    navigations = [];
    loads = 0;
    inventoryStub = {
      getWarehouses: () => {
        loads++;
        return of([{ ...WAREHOUSE }]);
      },
      createWarehouse: () => of({ ...WAREHOUSE }),
      updateWarehouse: (id: number) => of({ ...WAREHOUSE, id }),
      deleteWarehouse: () => of(undefined),
      getStocks: () => of(STOCKS.map((s) => ({ ...s }))),
    };
    await TestBed.configureTestingModule({
      imports: [WarehouseList],
      providers: [
        { provide: InventoryService, useValue: inventoryStub },
        {
          provide: Router,
          useValue: {
            navigate: (...args: unknown[]) => {
              navigations.push(args);
              return Promise.resolve(true);
            },
          },
        },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(WarehouseList);
    component = fixture.componentInstance;
    toasts = TestBed.inject(ToastService);
    await fixture.whenStable();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('loads warehouses on init', () => {
    expect(component.warehouses()).toHaveLength(1);
  });

  it('filters warehouses by name or location', () => {
    component.warehouses.set([
      { id: 1, name: 'Central', location: 'Kyiv' },
      { id: 2, name: 'East', location: 'Kharkiv' },
    ]);
    expect(component.filteredWarehouses()).toHaveLength(2);
    component.onSearch({ target: { value: 'khar' } } as unknown as Event);
    expect(component.filteredWarehouses().map((w) => w.id)).toEqual([2]);
    component.onSearch({ target: { value: 'CENT' } } as unknown as Event);
    expect(component.filteredWarehouses().map((w) => w.id)).toEqual([1]);
  });

  it('opens the edit modal prefilled', () => {
    component.openEdit({ ...WAREHOUSE });
    expect(component.editingId()).toBe(3);
    expect(component.showModal()).toBe(true);
    expect(component.form.controls.name.value).toBe('Main');
    expect(component.form.controls.location.value).toBe('Kyiv');
  });

  it('saves via update in edit mode and reloads', () => {
    let updated: { id: number; w: unknown } | null = null;
    inventoryStub.updateWarehouse = (id: number, w: unknown) => {
      updated = { id, w };
      return of({ ...WAREHOUSE, id });
    };
    component.openEdit({ ...WAREHOUSE });
    component.form.controls.name.setValue('Renamed');

    component.save();

    expect(updated).toEqual({ id: 3, w: { name: 'Renamed', location: 'Kyiv' } });
    expect(component.showModal()).toBe(false);
    expect(loads).toBe(2);
  });

  it('deletes after confirm and reloads', () => {
    let deleted: number | null = null;
    inventoryStub.deleteWarehouse = (id: number) => {
      deleted = id;
      return of(undefined);
    };
    component.askDelete({ ...WAREHOUSE });
    expect(component.showDeleteModal()).toBe(true);

    component.confirmDelete();

    expect(deleted).toBe(3);
    expect(component.showDeleteModal()).toBe(false);
    expect(loads).toBe(2);
  });

  it('toasts the backend message when delete is blocked by stock', () => {
    inventoryStub.deleteWarehouse = () =>
      throwError(() => ({ error: { detail: 'Blocked by stock.' } }));
    component.askDelete({ ...WAREHOUSE });

    component.confirmDelete();

    expect(component.showDeleteModal()).toBe(false);
    expect(toasts.toasts().map((t) => t.message)).toContain('Blocked by stock.');
  });

  it('navigates to the warehouse stocks', () => {
    component.openStocks({ ...WAREHOUSE });
    expect(navigations).toEqual([[['/inventory', 3, 'stocks']]]);
  });

  it('expands the row on click instead of navigating', () => {
    fixture.detectChanges();
    const row = fixture.nativeElement.querySelector('tbody tr') as HTMLElement;
    row.click();
    expect(component.isExpanded(3)).toBe(true);
    expect(navigations).toEqual([]);
  });

  it('lazy-loads stocks only once across collapse cycles', () => {
    let fetches = 0;
    inventoryStub.getStocks = () => {
      fetches++;
      return of([]);
    };

    component.toggleStocks({ ...WAREHOUSE });
    expect(component.isExpanded(3)).toBe(true);
    expect(fetches).toBe(1);

    component.toggleStocks({ ...WAREHOUSE });
    expect(component.isExpanded(3)).toBe(false);
    component.toggleStocks({ ...WAREHOUSE });
    expect(component.isExpanded(3)).toBe(true);
    expect(fetches).toBe(1);
    expect(component.stocksFor(3)).toEqual([]);
  });

  it('stores the stocks load error per warehouse', () => {
    inventoryStub.getStocks = () => throwError(() => new Error('offline'));

    component.toggleStocks({ ...WAREHOUSE });

    expect(component.isExpanded(3)).toBe(true);
    expect(component.stocksErrorFor(3)).toBe('Не вдалося завантажити залишки.');
  });

  it('caps the accordion preview at 5 rows, keeping the full list cached', () => {
    const many: StockRow[] = Array.from({ length: 7 }, (_, k) => ({
      ...STOCKS[0],
      id: 100 + k,
    }));
    component.stocksCache.set({ 3: many });

    expect(component.previewStocksFor(3)).toHaveLength(5);
    expect(component.stocksFor(3)).toHaveLength(7);
  });

  it('navigates to stocks from the name button without expanding', () => {
    fixture.detectChanges();
    const nameBtn = fixture.nativeElement.querySelector(
      'tbody tr button',
    ) as HTMLElement;
    nameBtn.click();
    expect(navigations).toEqual([[['/inventory', 3, 'stocks']]]);
    expect(component.isExpanded(3)).toBe(false);
  });

  it('sorts warehouses by name ascending, then descending on second click', () => {
    component.warehouses.set([
      { id: 2, name: 'Схід', location: 'Харків' },
      { id: 1, name: 'Центральний', location: 'Київ' },
    ]);

    expect(component.filteredWarehouses().map((w) => w.id)).toEqual([2, 1]);
    component.toggleSort('name');
    expect(component.filteredWarehouses().map((w) => w.id)).toEqual([2, 1]);
    component.toggleSort('name');
    expect(component.filteredWarehouses().map((w) => w.id)).toEqual([1, 2]);
    expect(component.sortArrow('name')).toBe('▼');
  });
});
