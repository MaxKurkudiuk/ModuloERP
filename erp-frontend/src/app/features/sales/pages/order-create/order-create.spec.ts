import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { of } from 'rxjs';

import { InventoryService } from '../../../inventory/services/inventory';
import { StockRow } from '../../../inventory/models/inventory.models';
import { SalesService } from '../../services/sales';
import { OrderCreate } from './order-create';

const STOCK_45: StockRow = {
  id: 1,
  warehouseName: 'Main',
  itemId: 4,
  itemCode: 'SKU-001',
  itemName: 'Test',
  quantity: 45,
};

describe('OrderCreate', () => {
  let component: OrderCreate;
  let fixture: ComponentFixture<OrderCreate>;
  let routerStub: { navigate: (...args: unknown[]) => Promise<boolean> };
  let navigations: unknown[][];

  beforeEach(async () => {
    const inventoryStub = {
      getWarehouses: () => of([]),
      getStocks: () => of([]),
    };
    const salesStub = {
      getCatalogItems: () => of([]),
      createOrder: () => of({ id: 1 }),
    };
    routerStub = {
      navigate: (...args: unknown[]) => {
        navigations.push(args);
        return Promise.resolve(true);
      },
    };
    await TestBed.configureTestingModule({
      imports: [OrderCreate],
      providers: [
        { provide: InventoryService, useValue: inventoryStub },
        { provide: SalesService, useValue: salesStub },
        { provide: Router, useValue: routerStub },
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

  it('flags quantity above warehouse stock and excludes the row from the total', () => {
    component.catalog.set([{ id: 4, code: 'SKU-001', name: 'Test', basePrice: 100 }]);
    component.form.controls.warehouseId.setValue(1);
    component.stocks.set([STOCK_45]);
    const row = component.itemsFormArray.at(0);
    row.controls.itemId.setValue(4);
    row.controls.quantity.setValue(100);
    row.controls.quantity.markAsTouched();

    expect(row.errors?.['exceedsStock']).toEqual({ max: 45 });
    expect(component.stockErrorMax(0)).toBe(45);
    expect(component.form.invalid).toBe(true);
    expect(component.total()).toBe(0);
  });

  it('drops unpicked rows on save and keeps the valid ones', () => {    navigations = [];
    component.catalog.set([{ id: 4, code: 'SKU-001', name: 'Test', basePrice: 100 }]);
    component.form.controls.warehouseId.setValue(1);
    component.form.controls.customerPhone.setValue('+38 (050) 123-45-67');
    component.stocks.set([STOCK_45]);
    const row = component.itemsFormArray.at(0);
    row.controls.itemId.setValue(4);
    row.controls.quantity.setValue(2);
    component.addItemRow();

    component.save();

    expect(component.itemsFormArray.length).toBe(1);
    expect(navigations).toEqual([[['/sales']]]);
  });

  it('blocks the form until the phone mask is complete', () => {
    const phone = component.form.controls.customerPhone;
    phone.setValue('+38 (084) 342-23');
    expect(phone.errors).toEqual({ phoneIncomplete: true });
    phone.setValue('+38 (084) 342-23-12');
    expect(phone.valid).toBe(true);
  });

  it('marks a complete but foreign number as invalid, not incomplete', () => {
    const phone = component.form.controls.customerPhone;
    phone.setValue('+38 (454) 343-45-43');
    expect(phone.errors).toEqual({ phoneInvalid: true });
  });
});
