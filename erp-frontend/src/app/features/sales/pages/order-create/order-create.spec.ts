import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of } from 'rxjs';

import { InventoryService } from '../../../inventory/services/inventory';
import { SalesService } from '../../services/sales';
import { OrderCreate } from './order-create';

describe('OrderCreate', () => {
  let component: OrderCreate;
  let fixture: ComponentFixture<OrderCreate>;

  beforeEach(async () => {
    const inventoryStub = {
      getWarehouses: () => of([]),
      getStocks: () => of([]),
    };
    const salesStub = {
      getCatalogItems: () => of([]),
      createOrder: () => of({ id: 1 }),
    };
    await TestBed.configureTestingModule({
      imports: [OrderCreate],
      providers: [
        { provide: InventoryService, useValue: inventoryStub },
        { provide: SalesService, useValue: salesStub },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(OrderCreate);
    component = fixture.componentInstance;
    await fixture.whenStable();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('starts with one empty item row', () => {
    expect(component.itemsFormArray.length).toBe(1);
  });

  it('adds and removes item rows', () => {
    component.addItemRow();
    component.addItemRow();
    expect(component.itemsFormArray.length).toBe(3);
    component.removeItemRow(0);
    expect(component.itemsFormArray.length).toBe(2);
  });

  it('keeps at least one row when the last one is removed', () => {
    component.removeItemRow(0);
    expect(component.itemsFormArray.length).toBe(1);
  });

  it('computes the live total from catalog prices', () => {
    component.catalog.set([{ id: 4, code: 'SKU-001', name: 'Test', basePrice: 100 }]);
    const row = component.itemsFormArray.at(0);
    row.controls.itemId.setValue(4);
    row.controls.quantity.setValue(2);
    expect(component.total()).toBe(200);
  });

  it('excludes items picked in other rows from a row catalog', () => {
    component.catalog.set([
      { id: 4, code: 'SKU-001', name: 'Ноутбук', basePrice: 100 },
      { id: 5, code: 'SKU-002', name: 'Миша', basePrice: 50 },
    ]);
    component.addItemRow();
    component.itemsFormArray.at(0).controls.itemId.setValue(4);
    expect(component.availableCatalog(0).map((c) => c.id)).toEqual([4, 5]);
    expect(component.availableCatalog(1).map((c) => c.id)).toEqual([5]);
  });

  it('formats money with hryvnia sign', () => {
    expect(component.money(51998).replace(/ /g, ' ')).toBe('51 998 ₴');
  });
});
