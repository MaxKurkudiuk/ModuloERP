import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Observable, of, throwError } from 'rxjs';

import { CatalogService } from '../../../catalog/services/catalog';
import { CatalogItem } from '../../../sales/models/sales.models';
import {
  StockRow,
  TransferStockRequest,
  Warehouse,
} from '../../models/inventory.models';
import { InventoryService } from '../../services/inventory';
import { StockManagement } from './stock-management';

const CATALOG: CatalogItem[] = [
  { id: 4, code: 'SKU-001', name: 'Ноутбук', basePrice: 100 },
  { id: 5, code: 'SKU-002', name: 'Миша', basePrice: 50 },
];
const STOCKS: StockRow[] = [
  {
    id: 11,
    warehouseName: 'Main',
    itemId: 4,
    itemCode: 'SKU-001',
    itemName: 'Ноутбук',
    quantity: 47,
  },
];
const WAREHOUSES: Warehouse[] = [
  { id: 1, name: 'Main', location: 'Kyiv' },
  { id: 2, name: 'East', location: 'Kharkiv' },
];

describe('StockManagement', () => {
  let component: StockManagement;
  let fixture: ComponentFixture<StockManagement>;
  let transfers: TransferStockRequest[];
  let created: unknown[];
  let getStocksCalls: number;
  let adjustResponse: StockRow;
  let transferResponse: StockRow;
  let adjustError: unknown;
  let catalogStub: {
    getItems: () => Observable<unknown>;
    createItem: (item: unknown) => Observable<CatalogItem>;
  };

  beforeEach(async () => {
    transfers = [];
    created = [];
    getStocksCalls = 0;
    adjustResponse = { ...STOCKS[0], quantity: 52 };
    transferResponse = { ...STOCKS[0], quantity: 42 };
    adjustError = null;
    catalogStub = {
      getItems: () => of([]),
      createItem: (item: unknown) => {
        created.push(item);
        return of({ id: 99, code: 'SKU-099', name: 'Новий', basePrice: 10 });
      },
    };
    const inventoryStub = {
      getStocks: () => {
        getStocksCalls++;
        return of(STOCKS.map((s) => ({ ...s })));
      },
      getCatalogItems: () => of(CATALOG.map((c) => ({ ...c }))),
      getWarehouses: () => of(WAREHOUSES.map((w) => ({ ...w }))),
      adjustStock: () =>
        adjustError === null
          ? of({ ...adjustResponse })
          : throwError(() => adjustError),
      transferStock: (dto: TransferStockRequest) => {
        transfers.push(dto);
        return of({ ...transferResponse });
      },
    };
    await TestBed.configureTestingModule({
      imports: [StockManagement],
      providers: [
        provideRouter([]),
        { provide: InventoryService, useValue: inventoryStub },
        { provide: CatalogService, useValue: catalogStub },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(StockManagement);
    fixture.componentRef.setInput('id', '1');
    fixture.detectChanges();
    component = fixture.componentInstance;
    await fixture.whenStable();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('loads catalog, warehouses, and stocks on init', () => {
    expect(component.catalog()).toHaveLength(2);
    expect(component.otherWarehouses().map((w) => w.id)).toEqual([2]);
    expect(component.stocks()).toHaveLength(1);
  });

  it('filters the catalog by code or name as the user types', () => {
    component.searchControl.setValue('SKU-001');
    expect(component.filteredCatalog().map((c) => c.id)).toEqual([4]);
    component.searchControl.setValue('миш');
    expect(component.filteredCatalog().map((c) => c.id)).toEqual([5]);
  });

  it('selects an item and shows the availability hint', () => {
    component.selectItem({ ...CATALOG[0] });

    expect(component.selectedItem()?.id).toBe(4);
    expect(component.availableHint()).toBe(47);
  });

  it('clears the selection when the query no longer matches', () => {
    component.selectItem({ ...CATALOG[0] });
    component.searchControl.setValue('zzz');

    expect(component.selectedItem()).toBeNull();
  });

  it('blocks write-off above stock with an error ceiling', () => {
    component.selectItem({ ...CATALOG[0] });
    component.setOperation('writeoff');
    component.form.controls.quantity.setValue('50');
    component.form.controls.quantity.markAsTouched();

    expect(component.form.invalid).toBe(true);
    expect(component.stockErrorMax()).toBe(47);
  });

  it('lets receive ignore the ceiling', () => {
    component.selectItem({ ...CATALOG[0] });
    component.setOperation('receive');
    component.form.controls.quantity.setValue('500');

    expect(component.form.valid).toBe(true);
    expect(component.stockErrorMax()).toBeNull();
  });

  it('requires a target warehouse for transfer', () => {
    component.selectItem({ ...CATALOG[0] });
    component.setOperation('transfer');
    component.form.controls.quantity.setValue('5');

    component.save();

    expect(component.targetError()).toBe('Оберіть склад-отримувач.');
    expect(transfers).toEqual([]);
  });

  it('transfers with the picked item, target, and quantity', () => {
    component.selectItem({ ...CATALOG[0] });
    component.setOperation('transfer');
    component.targetWarehouseId.setValue(2);
    component.form.controls.quantity.setValue('5');

    component.save();

    expect(transfers).toEqual([
      { fromWarehouseId: 1, toWarehouseId: 2, itemId: 4, quantity: 5 },
    ]);
  });

  it('requires picking an item before saving', () => {
    component.form.controls.quantity.setValue('5');

    component.save();

    expect(component.itemError()).toBe('Оберіть товар зі списку.');
  });

  it('links to the journal preset with the current warehouse', () => {
    fixture.detectChanges();
    const link = fixture.nativeElement.querySelector(
      'a[href*="/movements"]',
    ) as HTMLAnchorElement;

    expect(link).toBeTruthy();
    expect(link.getAttribute('href')).toContain('warehouseId=1');
  });

  it('quick-creates an item and auto-selects it in the picker', () => {
    component.startQuickCreate();
    component.quickForm.controls.code.setValue('SKU-099');
    component.quickForm.controls.name.setValue('Новий товар');
    component.quickForm.controls.basePrice.setValue(10);

    component.saveQuickItem();

    expect(created).toEqual([{ code: 'SKU-099', name: 'Новий товар', basePrice: 10 }]);
    expect(component.isCreatingItem()).toBe(false);
    expect(component.selectedItem()?.id).toBe(99);
    expect(component.catalog().some((c) => c.id === 99)).toBe(true);
  });

  it('shows the backend message when the quick-created code is taken', () => {
    catalogStub.createItem = () => throwError(() => ({ error: { detail: 'Taken.' } }));
    component.startQuickCreate();
    component.quickForm.controls.code.setValue('SKU-001');
    component.quickForm.controls.name.setValue('Дублікат');
    component.quickForm.controls.basePrice.setValue(10);

    component.saveQuickItem();

    expect(component.quickError()).toBe('Taken.');
    expect(component.isCreatingItem()).toBe(true);
    expect(component.selectedItem()).toBeNull();
  });

  it('does not quick-create an invalid form', () => {
    component.startQuickCreate();

    component.saveQuickItem();

    expect(created).toEqual([]);
    expect(component.quickForm.invalid).toBe(true);
  });

  it('updates the local row from the adjust response without reloading', () => {
    component.selectItem({ ...CATALOG[0] });
    component.setOperation('receive');
    component.form.controls.quantity.setValue('5');

    component.save();

    expect(component.stocks()[0].quantity).toBe(52);
    expect(component.availableHint()).toBe(52);
    expect(component.showModal()).toBe(false);
    // Only the initial load: no reload that could outrun the projection.
    expect(getStocksCalls).toBe(1);
  });

  it('appends the row when the operation creates a new stock record', () => {
    adjustResponse = {
      id: 1,
      warehouseName: 'Main',
      itemId: 5,
      itemCode: 'SKU-002',
      itemName: 'Миша',
      quantity: 3,
    };
    component.selectItem({ ...CATALOG[1] });
    component.setOperation('receive');
    component.form.controls.quantity.setValue('3');

    component.save();

    expect(component.stocks().map((s) => s.itemId)).toEqual([4, 5]);
    expect(component.availableHint()).toBe(3);
    expect(getStocksCalls).toBe(1);
  });

  it('updates the source row from the transfer response without reloading', () => {
    transferResponse = { ...STOCKS[0], quantity: 37 };
    component.selectItem({ ...CATALOG[0] });
    component.setOperation('transfer');
    component.targetWarehouseId.setValue(2);
    component.form.controls.quantity.setValue('10');

    component.save();

    expect(transfers).toEqual([
      { fromWarehouseId: 1, toWarehouseId: 2, itemId: 4, quantity: 10 },
    ]);
    expect(component.stocks()[0].quantity).toBe(37);
    expect(getStocksCalls).toBe(1);
  });

  it('keeps the local row unchanged when the operation fails', () => {
    adjustError = { error: 'boom' };
    component.selectItem({ ...CATALOG[0] });
    component.setOperation('receive');
    component.form.controls.quantity.setValue('5');

    component.save();

    expect(component.stocks()[0].quantity).toBe(47);
    expect(component.saveError()).toBe('Не вдалося провести операцію');
    expect(component.isSaving()).toBe(false);
    expect(getStocksCalls).toBe(1);
  });
});
