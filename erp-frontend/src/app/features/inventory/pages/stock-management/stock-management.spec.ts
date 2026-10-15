import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Observable, of } from 'rxjs';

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

  beforeEach(async () => {
    transfers = [];
    const inventoryStub = {
      getStocks: () => of(STOCKS.map((s) => ({ ...s }))),
      getCatalogItems: () => of(CATALOG.map((c) => ({ ...c }))),
      getWarehouses: () => of(WAREHOUSES.map((w) => ({ ...w }))),
      adjustStock: () =>
        of({ id: 1, warehouseName: 'Test', itemId: 1, itemName: 'Test', itemCode: 'SKU', quantity: 0 }),
      transferStock: (dto: TransferStockRequest) => {
        transfers.push(dto);
        return of({ ...STOCKS[0] });
      },
    };
    await TestBed.configureTestingModule({
      imports: [StockManagement],
      providers: [provideRouter([]), { provide: InventoryService, useValue: inventoryStub }],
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
});
