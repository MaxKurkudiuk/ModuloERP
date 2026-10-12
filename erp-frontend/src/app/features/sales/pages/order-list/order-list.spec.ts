import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { of } from 'rxjs';

import { OrderStatus } from '../../models/sales.models';
import { SalesService } from '../../services/sales';
import { OrderList } from './order-list';

describe('OrderList', () => {
  let component: OrderList;
  let fixture: ComponentFixture<OrderList>;

  beforeEach(async () => {
    const salesStub = {
      getOrders: () => of([]),
    };
    const routerStub = {
      navigate: () => Promise.resolve(true),
    };
    await TestBed.configureTestingModule({
      imports: [OrderList],
      providers: [
        { provide: SalesService, useValue: salesStub },
        { provide: Router, useValue: routerStub },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(OrderList);
    component = fixture.componentInstance;
    await fixture.whenStable();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('maps orders to rows with extracted phone and status label', () => {
    component.orders.set([
      {
        id: 7,
        userId: 2,
        status: OrderStatus.Pending,
        totalAmount: 4500,
        createdAt: '2026-10-12T10:00:00Z',
        customerInfo: '{"name":"E2E","phone":"+38050123"}',
        items: [],
      },
    ]);
    const rows = component.tableRows();
    expect(rows).toHaveLength(1);
    expect(rows[0]['customerPhone']).toBe('+38050123');
    expect(rows[0]['status']).toBe('Очікує');
  });
});
