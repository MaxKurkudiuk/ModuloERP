import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';

import { InventoryService } from '../../services/inventory';
import { StockManagement } from './stock-management';

describe('StockManagement', () => {
  let component: StockManagement;
  let fixture: ComponentFixture<StockManagement>;

  beforeEach(async () => {
    const inventoryStub = {
      getStocks: () => of([]),
      adjustStock: () =>
        of({ id: 1, warehouseName: 'Test', itemId: 1, itemName: 'Test', itemCode: 'SKU', quantity: 0 }),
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

  it('centers the quantity column', () => {
    const quantity = component.columns.find((c) => c.key === 'quantity');
    expect(quantity?.align).toBe('center');
  });
});
