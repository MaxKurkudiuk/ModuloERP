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
});
