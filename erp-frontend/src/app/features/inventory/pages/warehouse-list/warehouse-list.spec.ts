import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of } from 'rxjs';

import { InventoryService } from '../../services/inventory';
import { WarehouseList } from './warehouse-list';

describe('WarehouseList', () => {
  let component: WarehouseList;
  let fixture: ComponentFixture<WarehouseList>;

  beforeEach(async () => {
    const inventoryStub = {
      getWarehouses: () => of([]),
      createWarehouse: () => of({ id: 1, name: 'Test', location: '' }),
    };
    await TestBed.configureTestingModule({
      imports: [WarehouseList],
      providers: [{ provide: InventoryService, useValue: inventoryStub }],
    }).compileComponents();

    fixture = TestBed.createComponent(WarehouseList);
    component = fixture.componentInstance;
    await fixture.whenStable();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });
});
